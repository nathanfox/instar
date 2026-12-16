/// Runs Instar's pipeline on a copy of a benchmark suite, as `instar run` will (M1 T9), and scores the result.
module Instar.Benchmark.Tests.Pipeline

open System
open System.Diagnostics
open System.IO
open System.Text.RegularExpressions
open Instar.Build
open Instar.FSharp.Generator
open Instar.Host
open Instar.Report

/// The repository's folder, found from the test assembly's.
let repository =
    let rec up (dir: DirectoryInfo) =
        if File.Exists(Path.Combine(dir.FullName, "Instar.slnx")) then
            dir.FullName
        elif isNull dir.Parent then
            failwith "repository not found"
        else
            up dir.Parent

    up (DirectoryInfo AppContext.BaseDirectory)

let private ignoreCase = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()

/// Copies a suite to a new folder, leaving out build output and earlier results. The copy, and anything a test puts
/// beside it, is deleted when the test process exits.
let copySuite (name: string) =
    let source = Path.Combine(repository, "bench", name)

    let folder =
        Path.Combine(Path.GetTempPath(), "instar-benchmark", Guid.NewGuid().ToString("N"))

    let root = Path.Combine(folder, name)

    AppDomain.CurrentDomain.ProcessExit.Add(fun _ ->
        try
            Directory.Delete(folder, true)
        with _ ->
            ())

    let skip = set [ "bin"; "obj"; ".instar"; "TestResults" ]

    for file in Directory.GetFiles(source, "*", SearchOption.AllDirectories) do
        let relative = Path.GetRelativePath(source, file)

        if not (relative.Split(Path.DirectorySeparatorChar) |> Array.exists skip.Contains) then
            let target = Path.Combine(root, relative)
            Directory.CreateDirectory(Path.GetDirectoryName target) |> ignore
            File.Copy(file, target)

    // The repository's SDK, not whichever is newest on the machine: project loading brings MSBuild into this process,
    // which runs on .NET 10, and SDK 11's MSBuild needs .NET 11. (Its global.json also selects Microsoft.Testing.Platform
    // for `dotnet test`, as the suites' own do.)
    File.Copy(Path.Combine(repository, "global.json"), Path.Combine(root, "global.json"), true)
    root

/// The projects of a suite folder (`src/*/*.fsproj` or `tests/*/*.fsproj`).
let projects (root: string) (folder: string) =
    Directory.GetDirectories(Path.Combine(root, folder))
    |> Array.collect (fun d -> Directory.GetFiles(d, "*.fsproj"))
    |> Array.sort
    |> List.ofArray

/// Each count in a compare.fsx scorecard's summary table, by its label.
let scorecard (text: string) =
    // compare.fsx writes the system's line endings: `$` alone wouldn't match before Windows' `\r`.
    Regex.Matches(text.Replace("\r\n", "\n"), @"^\| (?<label>[^|]+?) \| (?<count>\d+) \|$", RegexOptions.Multiline)
    |> Seq.map (fun m -> m.Groups["label"].Value, int m.Groups["count"].Value)
    |> Map.ofSeq

/// Runs `dotnet` in a folder and returns its exit code and output.
let dotnet (folder: string) (arguments: string list) =
    let info = ProcessStartInfo("dotnet", arguments)
    info.WorkingDirectory <- folder
    info.RedirectStandardOutput <- true
    info.RedirectStandardError <- true
    use proc = Process.Start info
    let output = proc.StandardOutput.ReadToEndAsync()
    let error = proc.StandardError.ReadToEndAsync()
    proc.WaitForExit()
    proc.ExitCode, output.Result + error.Result

/// Restores the suite's local tools, as a developer has before running anything (the Paket suite's restore runs
/// `dotnet paket restore`).
let restoreTools (root: string) =
    if
        File.Exists(Path.Combine(root, "dotnet-tools.json"))
        || File.Exists(Path.Combine(root, ".config", "dotnet-tools.json"))
    then
        let code, output = dotnet root [ "tool"; "restore" ]

        if code <> 0 then
            failwithf "dotnet tool restore failed:\n%s" output

/// A suite built instrumented: its folder, build settings, generation, test applications and live mutants.
type Prepared =
    {
        Root: string
        Settings: InstrumentedBuild.Settings
        Generation: Generation.Generation
        Assemblies: string list
        Live: int list
        Log: Text.StringBuilder
    }

/// Adds a line to a suite's log, from any thread.
let private appendLine (log: Text.StringBuilder) (line: string) =
    lock log (fun () -> log.AppendLine line |> ignore)

/// Copies the suite and builds it instrumented, as `instar run` will: restore, the plain build, analysis of the
/// `src` projects, generation, and the instrumented build with rollback. The copy is removed when the process exits.
let prepare (suite: string) =
    let root = copySuite suite

    let log = Text.StringBuilder()

    let say = appendLine log

    let settings: InstrumentedBuild.Settings =
        {
            Root = root
            Output = Path.Combine(root, ".instar")
            Projects = projects root "tests"
            Configuration = "Debug"
            Timeout = TimeSpan.FromMinutes 10.0
        }

    let check name (step: InstrumentedBuild.Step) =
        say $"{name}: {step.Duration.TotalSeconds:F1} s"

        if not (InstrumentedBuild.succeeded step) then
            failwithf "%s failed:\n%s" name (String.concat "\n" (InstrumentedBuild.output step))

    restoreTools root

    check "restore" (InstrumentedBuild.restore settings)
    check "plain build" (InstrumentedBuild.plainBuild settings)

    let analyses =
        Projects.loadAndAnalyze
            ignoreCase
            root
            (InstrumentedBuild.globalProperties settings)
            Sites.defaultOptions
            (Projects.isUserSource ignoreCase root [ settings.Output ])
            [ for p in projects root "src" -> { Path = p; TargetFramework = None } ]
        |> List.map (function
            | Ok a -> a
            | Error e -> failwith e)

    let generate dropped =
        Generation.generate root (InstrumentedBuild.generatedPath settings) 1 dropped analyses

    let generation =
        match (InstrumentedBuild.build settings ignoreCase 3 generate).Outcome with
        | InstrumentedBuild.Built(g, step) ->
            say $"instrumented build: {step.Duration.TotalSeconds:F1} s"
            g
        | InstrumentedBuild.Failed mapping -> failwithf "the instrumented build failed: %A" mapping.Unmapped

    let assemblies =
        [
            for project in settings.Projects do
                match Msbuild.targetPaths root (InstrumentedBuild.globalProperties settings) project with
                | Ok paths -> yield! paths
                | Error e -> failwith e
        ]

    {
        Root = root
        Settings = settings
        Generation = generation
        Assemblies = assemblies
        Live =
            [
                for s in generation.Sites do
                    if not s.Dropped then
                        yield! Generation.mutants s |> List.map fst
            ]
        Log = log
    }

/// Runs one test application's live mutants through the host, choosing the tests of fresh-process runs, in a work
/// folder of its own.
let hostWith (freshTests: FreshTests) (processes: int) (prepared: Prepared) (hitCapacity: int) (assembly: string) =
    let options =
        HostOptions(Log = Action<string>(appendLine prepared.Log), FreshTests = freshTests, Parallel = processes)

    let work =
        Path.Combine(
            Path.GetDirectoryName prepared.Root,
            $"work-{freshTests}-{processes}",
            Path.GetFileNameWithoutExtension assembly
        )

    ProjectRunner.RunAsync(assembly, prepared.Live, hitCapacity, work, options)
    |> Async.AwaitTask
    |> Async.RunSynchronously

/// Runs some of one test application's mutants through the host with up to `processes` test processes, building the
/// per-test map as asked, in a work folder of its own.
let hostMapping
    (testMap: TestMap)
    (processes: int)
    (prepared: Prepared)
    (hitCapacity: int)
    (mutants: int list)
    (assembly: string)
    =
    let options =
        HostOptions(Log = Action<string>(appendLine prepared.Log), TestMap = testMap, Parallel = processes)

    let work =
        Path.Combine(
            Path.GetDirectoryName prepared.Root,
            $"work-map-{testMap}-{processes}",
            Path.GetFileNameWithoutExtension assembly
        )

    ProjectRunner.RunAsync(assembly, mutants, hitCapacity, work, options)
    |> Async.AwaitTask
    |> Async.RunSynchronously

/// Runs one test application's live mutants through the host, every selected test to its end.
let hostToTheEnd (prepared: Prepared) (hitCapacity: int) (assembly: string) =
    let options =
        HostOptions(Log = Action<string>(appendLine prepared.Log), StopAtFirstFailure = false)

    let work =
        Path.Combine(Path.GetDirectoryName prepared.Root, "work-to-the-end", Path.GetFileNameWithoutExtension assembly)

    ProjectRunner.RunAsync(assembly, prepared.Live, hitCapacity, work, options)
    |> Async.AwaitTask
    |> Async.RunSynchronously

/// Runs one test application's live mutants through the host with `processes` slots and a memory budget in bytes.
let hostWithin (memory: int64) (processes: int) (prepared: Prepared) (hitCapacity: int) (assembly: string) =
    let options =
        HostOptions(
            Log = Action<string>(appendLine prepared.Log),
            Parallel = processes,
            Slots = RunSlots(processes, memory)
        )

    let work =
        Path.Combine(
            Path.GetDirectoryName prepared.Root,
            $"work-within-{memory}",
            Path.GetFileNameWithoutExtension assembly
        )

    ProjectRunner.RunAsync(assembly, prepared.Live, hitCapacity, work, options)
    |> Async.AwaitTask
    |> Async.RunSynchronously

/// Runs one test application's live mutants through the host.
let host (prepared: Prepared) (hitCapacity: int) (assembly: string) =
    hostWith FreshTests.Auto 1 prepared hitCapacity assembly

/// Scores a report on a suite's copy with compare.fsx, and returns the scorecard's text.
let score (root: string) (json: string) =
    let scorecardFile = Path.Combine(Path.GetDirectoryName json, "scorecard.md")

    let code, output =
        dotnet
            repository
            [
                "fsi"
                Path.Combine(repository, "tools", "compare", "compare.fsx")
                "--source"
                root
                // The instrumented copies would be scored as sources too.
                "--exclude"
                ".instar"
                "--stryker"
                json
                "--out"
                scorecardFile
            ]

    if code <> 0 then
        failwithf "compare.fsx failed:\n%s" output

    File.ReadAllText scorecardFile

/// The outcome of a scored run: the scorecard's counts and text, the per-project results, the report and its files,
/// and the log.
type Run =
    {
        Scores: Map<string, int>
        Scorecard: string
        Results: ProjectResult list
        Report: Model.Report
        Written: Reports.Written
        Log: string
    }

/// Runs every test application's mutants, writes the run's report outside the suite, as `instar run` will, and scores
/// it with compare.fsx.
let run (prepared: Prepared) =
    let results =
        prepared.Assemblies |> List.map (host prepared prepared.Generation.NextId)

    let work = Path.Combine(Path.GetDirectoryName prepared.Root, "work")

    let report =
        Results.build
            prepared.Root
            Instar.Config.Settings.defaultThresholds
            prepared.Generation
            Map.empty
            [
                for r in results ->
                    {
                        Name = Path.GetFileNameWithoutExtension r.TestAssembly
                        Result = r
                    }
            ]
            Map.empty

    let written = Reports.write work (Path.GetFileName prepared.Root) report

    let text = score prepared.Root written.Json

    {
        Scores = scorecard text
        Scorecard = text
        Results = results
        Report = report
        Written = written
        Log = prepared.Log.ToString()
    }
