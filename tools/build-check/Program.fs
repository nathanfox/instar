/// Usage: BuildCheck --root <dir> --build <test project>... --project <project to mutate>... [--tfm <framework>]
///
/// Runs Instar's build pipeline on a repository, with its output in <root>/.instar: restore, the plain build, analysis
/// of the projects to mutate (--tfm applies to those whose own file lists it, as in PoC 2), and the instrumented build
/// with rollback rounds. Prints each step's time, each round's errors and dropped sites, and the test assemblies.
/// Paths are relative to the root. Exit code 0 when the instrumented build succeeds.
module Instar.Tools.BuildCheck

open System
open System.IO
open System.Text.RegularExpressions
open Instar.Build
open Instar.FSharp.Generator

let private usage =
    "usage: BuildCheck --root <dir> --build <test project>... --project <project to mutate>... [--tfm <framework>]"

[<EntryPoint>]
let main argv =
    let flags = set [ "--root"; "--build"; "--project"; "--tfm" ]
    let pairs = argv |> Array.chunkBySize 2

    let valid =
        argv.Length % 2 = 0
        && pairs
           |> Array.forall (fun p -> flags.Contains p[0] && not (p[1].StartsWith "--"))

    let all name =
        pairs
        |> Array.filter (fun p -> p[0] = name)
        |> Array.map (fun p -> p[1])
        |> List.ofArray

    if
        not valid
        || (all "--root").Length <> 1
        || (all "--build").IsEmpty
        || (all "--project").IsEmpty
    then
        eprintfn "%s" usage
        exit 2

    let root = Path.GetFullPath(List.head (all "--root"))
    let under (p: string) = Path.GetFullPath(Path.Combine(root, p))
    let tfm = all "--tfm" |> List.tryHead
    let ignoreCase = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()

    let settings: InstrumentedBuild.Settings =
        {
            Root = root
            Output = Path.Combine(root, ".instar")
            Projects = all "--build" |> List.map under
            Configuration = "Debug"
            Timeout = TimeSpan.FromMinutes 30.0
        }

    let seconds (t: TimeSpan) = $"{t.TotalSeconds:F1} s"

    let check (name: string) (step: InstrumentedBuild.Step) =
        printfn "%s: %s" name (seconds step.Duration)

        if not (InstrumentedBuild.succeeded step) then
            InstrumentedBuild.output step
            |> List.filter (fun l -> l.Contains " error ")
            |> List.distinct
            |> List.truncate 10
            |> List.iter (printfn "  %s")

            failwithf "%s failed" name

    check "restore" (InstrumentedBuild.restore settings)
    check "plain build" (InstrumentedBuild.plainBuild settings)

    let listsTfm (path: string) =
        match tfm with
        | None -> false
        | Some t ->
            let m =
                Regex.Match(File.ReadAllText path, "<TargetFrameworks>([^<]*)</TargetFrameworks>")

            m.Success
            && m.Groups[1].Value.Split(';') |> Array.exists (fun x -> x.Trim() = t)

    let watch = Diagnostics.Stopwatch.StartNew()

    let analyses =
        Projects.loadAndAnalyze
            ignoreCase
            root
            (InstrumentedBuild.globalProperties settings)
            Sites.defaultOptions
            (Projects.isUserSource ignoreCase root [ settings.Output ])
            [
                for p in all "--project" |> List.map under do
                    {
                        Projects.Path = p
                        Projects.TargetFramework = if listsTfm p then tfm else None
                    }
            ]
        |> List.map (function
            | Ok a -> a
            | Error e -> failwith e)

    for a in analyses do
        printfn "  %s (%s): %d type-checking errors" (Path.GetFileName a.Path) a.TargetFramework a.Errors.Length

    let generate dropped =
        Generation.generate root (InstrumentedBuild.generatedPath settings) 1 dropped analyses

    let first = generate Set.empty
    printfn "analysis: %s, %d sites, %d mutants" (seconds watch.Elapsed) first.Sites.Length (first.NextId - 1)

    let result = InstrumentedBuild.build settings ignoreCase 8 generate

    for i, r in List.indexed result.Rounds do
        printfn "round %d: %s, %d errors -> drop %A" i (seconds r.Step.Duration) r.Errors.Length r.Mapping.Sites

        for e in r.Errors |> List.truncate 5 do
            printfn "  %s(%d,%d): %s %s" (Path.GetRelativePath(root, e.File)) e.Line e.Column e.Code e.Message

        for e in r.Mapping.Unmapped |> List.truncate 5 do
            printfn "  unmapped: %s %s" e.Code e.Message

    match result.Outcome with
    | InstrumentedBuild.Built(generation, step) ->
        let dropped = generation.Sites |> List.filter _.Dropped |> List.length

        printfn
            "instrumented build: %s, after %d rollback rounds; %d sites dropped"
            (seconds step.Duration)
            result.Rounds.Length
            dropped

        // F# warnings in the instrumented code (FS3569 among them, if a repository leaves it a warning).
        for w in
            InstrumentedBuild.output step
            |> List.filter (fun l -> l.Contains "warning FS")
            |> List.distinct do
            printfn "  %s" w

        for p in settings.Projects do
            match Msbuild.targetPaths root (InstrumentedBuild.globalProperties settings) p with
            | Ok paths ->
                for t in paths do
                    let switch =
                        File.Exists(Path.Combine(Path.GetDirectoryName t, "Instar.MutantControl.dll"))

                    printfn
                        "test assembly: %s (exists: %b, switch beside it: %b)"
                        (Path.GetRelativePath(root, t))
                        (File.Exists t)
                        switch
            | Error e -> printfn "target path of %s: %s" p e

        0
    | InstrumentedBuild.Failed mapping ->
        printfn
            "instrumented build: FAILED; unmapped: %A"
            (mapping.Unmapped |> List.map (fun e -> e.Code + " " + e.Message))

        1
