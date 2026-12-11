/// Runs Instar's pipeline on a copy of a benchmark suite, as `instar run` will (M1 T9), and scores the result.
module Instar.Benchmark.Tests.Pipeline

open System
open System.Diagnostics
open System.IO
open System.Text.Json.Nodes
open System.Text.RegularExpressions
open Instar.Build
open Instar.FSharp.Generator
open Instar.Host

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

/// Copies a suite to a new folder, leaving out build output and earlier results.
let copySuite (name: string) =
    let source = Path.Combine(repository, "bench", name)

    let root =
        Path.Combine(Path.GetTempPath(), "instar-benchmark", Guid.NewGuid().ToString("N"), name)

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

/// One test project's report in the mutation-testing report schema, with the fields compare.fsx reads. Dropped
/// sites' mutants are CompileError; mutants the host didn't report (none expected) are Pending.
let report (root: string) (generation: Generation.Generation) (result: ProjectResult) =
    let statuses =
        result.Outcomes |> Seq.map (fun o -> o.Id, string o.Status) |> Map.ofSeq

    let files = JsonObject()

    for file, sites in generation.Sites |> List.groupBy _.File do
        let mutants = JsonArray()

        for site in sites do
            for id, m in Generation.mutants site do
                let status =
                    if site.Dropped then
                        "CompileError"
                    else
                        statuses |> Map.tryFind id |> Option.defaultValue "Pending"

                let position (p: Sites.Position) =
                    JsonObject(
                        dict
                            [
                                "line", JsonValue.Create p.Line :> JsonNode
                                "column", JsonValue.Create p.Column
                            ]
                    )

                mutants.Add(
                    JsonObject(
                        dict
                            [
                                "id", JsonValue.Create(string id) :> JsonNode
                                "mutatorName", JsonValue.Create m.Mutator
                                "replacement", JsonValue.Create m.Replacement
                                "status", JsonValue.Create status
                                "location",
                                JsonObject(dict [ "start", position m.Start :> JsonNode; "end", position m.End ])
                            ]
                    )
                )

        files[Path.GetRelativePath(root, file).Replace('\\', '/')] <-
            JsonObject(
                dict
                    [
                        "language", JsonValue.Create "fsharp" :> JsonNode
                        "source", JsonValue.Create(File.ReadAllText file)
                        "mutants", mutants
                    ]
            )

    JsonObject(dict [ "schemaVersion", JsonValue.Create "2" :> JsonNode; "files", files ]).ToJsonString()

/// Each count in a compare.fsx scorecard's summary table, by its label.
let scorecard (text: string) =
    Regex.Matches(text, @"^\| (?<label>[^|]+?) \| (?<count>\d+) \|$", RegexOptions.Multiline)
    |> Seq.map (fun m -> m.Groups["label"].Value, int m.Groups["count"].Value)
    |> Map.ofSeq

/// Runs `dotnet` in a folder and returns its exit code and output.
let private dotnet (folder: string) (arguments: string list) =
    let info = ProcessStartInfo("dotnet", arguments)
    info.WorkingDirectory <- folder
    info.RedirectStandardOutput <- true
    info.RedirectStandardError <- true
    use proc = Process.Start info
    let output = proc.StandardOutput.ReadToEndAsync()
    let error = proc.StandardError.ReadToEndAsync()
    proc.WaitForExit()
    proc.ExitCode, output.Result + error.Result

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

    member this.Say(line: string) =
        lock this.Log (fun () -> this.Log.AppendLine line |> ignore)

/// Copies the suite and builds it instrumented, as `instar run` will: restore, the plain build, analysis of the
/// `src` projects, generation, and the instrumented build with rollback. The copy is removed when the process exits.
let prepare (suite: string) =
    let root = copySuite suite

    AppDomain.CurrentDomain.ProcessExit.Add(fun _ ->
        try
            Directory.Delete(Path.GetDirectoryName root, true)
        with _ ->
            ())

    let log = Text.StringBuilder()

    let say (line: string) =
        lock log (fun () -> log.AppendLine line |> ignore)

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

        if not step.Succeeded then
            failwithf "%s failed:\n%s" name (String.concat "\n" step.Output)

    // Local tools first, as in a fresh checkout: the Paket suite's restore runs `dotnet paket restore`.
    if
        File.Exists(Path.Combine(root, "dotnet-tools.json"))
        || File.Exists(Path.Combine(root, ".config", "dotnet-tools.json"))
    then
        let code, output = dotnet root [ "tool"; "restore" ]

        if code <> 0 then
            failwithf "dotnet tool restore failed:\n%s" output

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

/// Runs one test application's live mutants through the host.
let host (prepared: Prepared) (hitCapacity: int) (assembly: string) =
    let options = HostOptions(Log = Action<string> prepared.Say)

    let work =
        Path.Combine(Path.GetDirectoryName prepared.Root, "work", Path.GetFileNameWithoutExtension assembly)

    ProjectRunner.RunAsync(assembly, prepared.Live, hitCapacity, work, options)
    |> Async.AwaitTask
    |> Async.RunSynchronously

/// The outcome of a scored run: the scorecard's counts and text, the per-project results, and the log.
type Run =
    {
        Scores: Map<string, int>
        Scorecard: string
        Results: ProjectResult list
        Log: string
    }

/// Runs every test application's mutants, writes their reports outside the suite, and scores them with compare.fsx.
let run (prepared: Prepared) =
    let results =
        prepared.Assemblies |> List.map (host prepared prepared.Generation.NextId)

    let work = Path.Combine(Path.GetDirectoryName prepared.Root, "work")
    Directory.CreateDirectory work |> ignore

    let reports =
        [
            for r in results do
                let path =
                    Path.Combine(work, Path.GetFileNameWithoutExtension r.TestAssembly + ".json")

                File.WriteAllText(path, report prepared.Root prepared.Generation r)
                path
        ]

    let scorecardFile = Path.Combine(work, "scorecard.md")

    let code, output =
        dotnet
            repository
            [
                "fsi"
                Path.Combine(repository, "tools", "compare", "compare.fsx")
                "--source"
                prepared.Root
                // The instrumented copies would be scored as sources too.
                "--exclude"
                ".instar"
                for r in reports do
                    "--stryker"
                    r
                "--out"
                scorecardFile
            ]

    if code <> 0 then
        failwithf "compare.fsx failed:\n%s" output

    let text = File.ReadAllText scorecardFile

    {
        Scores = scorecard text
        Scorecard = text
        Results = results
        Log = prepared.Log.ToString()
    }
