/// Type-checks a small F# source as the only file of a .NET project and analyses it.
module Instar.FSharp.Generator.Tests.Check

open System.IO
open System.Runtime.Loader
open FSharp.Compiler.CodeAnalysis
open FSharp.Compiler.Diagnostics
open FSharp.Compiler.Text
open Instar.FSharp.Generator

let private checker = lazy (Projects.createChecker ())

/// The repository's folder, found from the test assembly's.
let private repository =
    let rec up (dir: DirectoryInfo) =
        if File.Exists(Path.Combine(dir.FullName, "Instar.slnx")) then
            dir.FullName
        elif isNull dir.Parent then
            failwith "repository not found"
        else
            up dir.Parent

    up (DirectoryInfo System.AppContext.BaseDirectory)

/// The project options: a script's (the SDK's reference assemblies), with the source as an ordinary `.fs` file. The
/// script sits beside a copy of the repository's global.json, as the compiler picks the SDK, and so the reference
/// assemblies, from the script's folder: elsewhere it would take the newest SDK on the machine, whose assemblies this
/// test process, on .NET 10, can't load code compiled against (SDK 11's need System.Runtime 11). The folder is this
/// process's own, and is deleted once the options are read.
let private projectOptions =
    lazy
        (let folder = Directory.CreateTempSubdirectory("instar-tests-sdk-").FullName

         try
             File.Copy(Path.Combine(repository, "global.json"), Path.Combine(folder, "global.json"))

             let options, _ =
                 checker.Value.GetProjectOptionsFromScript(
                     Path.Combine(folder, "Sample.fsx"),
                     SourceText.ofString "",
                     assumeDotNetFramework = false,
                     useSdkRefs = true
                 )
                 |> Async.RunSynchronously

             options
         finally
             try
                 Directory.Delete(folder, true)
             with _ ->
                 ())

/// The path the source is checked under.
let path = Path.Combine(Path.GetTempPath(), "instar-tests", "Sample.fs")

/// Analyses `source` with `options`. Fails on a type-checking error: a test's source must compile.
let analyzeWith (options: Sites.Options) (source: string) =
    let text = SourceText.ofString source

    let projectOptions =
        { projectOptions.Value with
            SourceFiles = [| path |]
        }

    let parsed, answer =
        checker.Value.ParseAndCheckFileInProject(path, 0, text, projectOptions)
        |> Async.RunSynchronously

    match answer with
    | FSharpCheckFileAnswer.Succeeded results ->
        let errors =
            results.Diagnostics
            |> Array.filter (fun d -> d.Severity = FSharpDiagnosticSeverity.Error)

        if errors.Length > 0 then
            failwithf "the test source doesn't compile:\n%s" (errors |> Array.map string |> String.concat "\n")

        let declarations =
            match results.ImplementationFile with
            | Some file -> file.Declarations
            | None -> failwith "no typed tree"

        Sites.analyze options (Source.ofText path source) parsed.ParseTree declarations
    | FSharpCheckFileAnswer.Aborted -> failwith "type-checking aborted"

/// PoC 2's eleven mutators, without operators as values, which PoC 2 never placed: what most tests are about. M6's
/// mutators and operators as values each have their own tests, which turn on every mutator (`analyzeAll`,
/// `withProjectUsing Sites.defaultOptions`).
let classic =
    { Sites.defaultOptions with
        Mutators = Mutators.classic
        OperatorValues = false
    }

/// Analyses `source` with PoC 2's mutators on.
let analyze source = analyzeWith classic source

/// Analyses `source` with every mutator on.
let analyzeAll source = analyzeWith Sites.defaultOptions source

/// Each mutant as `mutator: original -> replacement`, in site order.
let mutants (analysis: Sites.FileAnalysis) =
    [
        for site in analysis.Sites do
            for m in site.Mutants do
                $"{m.Mutator}: {m.Original} -> {m.Replacement}"
    ]

/// Each refusal's reason.
let refusals (analysis: Sites.FileAnalysis) = analysis.Refusals |> List.map _.Reason

/// A one-file project's generation, numbered from 1, without writing anything.
let generate (analysis: Sites.FileAnalysis) =
    let project: Projects.ProjectAnalysis =
        {
            Path = Path.Combine(Path.GetDirectoryName path, "Sample.fsproj")
            TargetFramework = "net10.0"
            Errors = []
            Files = [ analysis ]
        }

    Generation.generate
        (Path.GetDirectoryName path)
        (Path.Combine(Path.GetDirectoryName path, "out"))
        1
        Set.empty
        [ project ]

/// A sample project on disk: its folder, its files in compile order, and its analysis.
type Sample =
    {
        Root: string
        Files: string list
        Analysis: Projects.ProjectAnalysis
    }

let private optionsFor (root: string) (files: string list) (extra: string list) =
    { projectOptions.Value with
        ProjectFileName = Path.Combine(root, "Sample.fsproj")
        ProjectId = Some root
        SourceFiles = Array.ofList files
        OtherOptions = Array.append projectOptions.Value.OtherOptions (Array.ofList extra)
    }

let private errorsOf (results: FSharpCheckProjectResults) =
    results.Diagnostics
    |> Array.filter (fun d -> d.Severity = FSharpDiagnosticSeverity.Error)
    |> Array.map (fun d ->
        // As MSBuild prints the compiler's errors, on one line.
        $"{d.FileName}({d.StartLine},{d.StartColumn + 1}): error {d.ErrorNumberText}: {d.Message.Replace('\n', ' ')}")
    |> List.ofArray

/// Writes the files to a new folder, analyses them as one project with `mutators` and runs `f` on the sample; the folder
/// is deleted afterwards, though cleaning up never fails a test. Fails if the files don't compile.
let withProjectUsing (mutators: Sites.Options) (files: (string * string) list) (f: Sample -> 'a) =
    let root = Directory.CreateTempSubdirectory("instar-tests-").FullName

    try
        let paths =
            [
                for name, text in files do
                    let p = Path.Combine(root, name)
                    File.WriteAllText(p, text)
                    p
            ]

        let options = optionsFor root paths []

        let analysis =
            Projects.analyze
                checker.Value
                mutators
                (fun p -> p.EndsWith ".fs")
                options.ProjectFileName
                "net10.0"
                options

        if not analysis.Errors.IsEmpty then
            failwithf "the sample doesn't compile:\n%s" (String.concat "\n" analysis.Errors)

        f
            {
                Root = root
                Files = paths
                Analysis = analysis
            }
    finally
        try
            Directory.Delete(root, true)
        with _ ->
            ()

/// As `withProjectUsing`, with PoC 2's mutators.
let withProject files f = withProjectUsing classic files f

/// The output folder of a sample's generations.
let outDir (sample: Sample) = Path.Combine(sample.Root, ".instar")

/// Generates and writes the sample's instrumented code with the `dropped` sites rolled back, compiles it (with a stub
/// switch and `extra` compiler options), and returns the generation and the compile errors as MSBuild prints them.
let compile (sample: Sample) (dropped: Set<int>) (extra: string list) =
    let generation =
        Generation.generate sample.Root (outDir sample) 1 dropped [ sample.Analysis ]

    Generation.write (outDir sample) generation
    let stub = Path.Combine(outDir sample, "MutantControl.fs")

    File.WriteAllText(
        stub,
        "namespace Instar\n\n[<AbstractClass; Sealed>]\ntype MutantControl =\n    static member On(id: int) = id = 0\n"
    )

    let instrumented = generation.Files |> List.map (fun f -> f.Source, f.Path) |> dict

    let sources =
        [
            stub
            yield! generation.OperatorModules |> List.map _.Path
            for f in sample.Files do
                match instrumented.TryGetValue f with
                | true, p -> p
                | _ -> f
        ]

    let results =
        checker.Value.ParseAndCheckProject(optionsFor (outDir sample) sources extra)
        |> Async.RunSynchronously

    generation, errorsOf results

/// A switch whose one active mutant a test sets (0: none), for `runInstrumented`.
let private settableSwitch =
    String.concat
        "\n"
        [
            "namespace Instar"
            ""
            "type MutantControl() ="
            "    static let mutable active = 0"
            "    static member Active with get () = active and set (v: int) = active <- v"
            "    static member On(id: int) = id = active"
            ""
        ]

let private compileAssembly (output: string) (optimize: bool) (extra: string list) (sources: string list) =
    let diagnostics, _ =
        checker.Value.Compile(
            [|
                "fsc.exe"
                $"-o:{output}"
                "--target:library"
                if optimize then "--optimize+" else "--optimize-"
                "--warnaserror+"
                yield! projectOptions.Value.OtherOptions
                yield! extra
                yield! sources
            |]
        )
        |> Async.RunSynchronously

    let errors =
        diagnostics
        |> Array.filter (fun d -> d.Severity = FSharpDiagnosticSeverity.Error)

    if errors.Length > 0 then
        failwithf "%s doesn't compile:\n%s" (Path.GetFileName output) (errors |> Array.map string |> String.concat "\n")

/// Runs the sample's instrumented code. Compiles it, with a switch the test sets, into a library (optimized or not,
/// warnings as errors), and `caller`, the source of a second assembly that references it and defines
/// `Caller.run : unit -> string array`; loads both in a collectible context; and returns the generation and what
/// `run` returns with each mutant `actives` picks from the generation on (0 for none). Code of the sample that's
/// `inline` runs inlined into the caller's assembly, as in a test project.
let runInstrumented (sample: Sample) (optimize: bool) (caller: string) (actives: Generation.Generation -> int list) =
    let out = outDir sample
    let generation = Generation.generate sample.Root out 1 Set.empty [ sample.Analysis ]
    Generation.write out generation
    let stub = Path.Combine(out, "MutantControl.fs")
    File.WriteAllText(stub, settableSwitch)
    let instrumented = generation.Files |> List.map (fun f -> f.Source, f.Path) |> dict

    let sources =
        [
            stub
            yield! generation.OperatorModules |> List.map _.Path
            for f in sample.Files do
                match instrumented.TryGetValue f with
                | true, p -> p
                | _ -> f
        ]

    let bin = Directory.CreateDirectory(Path.Combine(out, "bin")).FullName
    let library = Path.Combine(bin, "Sample.dll")
    compileAssembly library optimize [] sources
    let callerSource = Path.Combine(out, "Caller.fs")
    File.WriteAllText(callerSource, caller)
    let callerLibrary = Path.Combine(bin, "Caller.dll")
    compileAssembly callerLibrary optimize [ $"-r:{library}" ] [ callerSource ]

    // From bytes, so no file stays locked; the caller's reference to the library resolves to the one loaded here.
    let context = AssemblyLoadContext("instar-run", isCollectible = true)

    try
        let load (path: string) =
            use stream = new MemoryStream(File.ReadAllBytes path)
            context.LoadFromStream stream

        let sampleAssembly = load library

        context.add_Resolving (fun _ name -> if name.Name = "Sample" then sampleAssembly else null)

        let callerAssembly = load callerLibrary

        let switch =
            sampleAssembly.GetType("Instar.MutantControl", true).GetProperty "Active"

        let run = callerAssembly.GetType("Caller", true).GetMethod "run"

        let results =
            [
                for id in actives generation do
                    switch.SetValue(null, id)
                    id, (run.Invoke(null, [||]) :?> string array |> List.ofArray)
            ]

        generation, results
    finally
        context.Unload()

/// Builds with rollback rounds, as the instrumented build does: each round drops the sites the errors map to. Returns
/// the rounds' dropped sites and the errors left (none when it succeeded).
let buildWithRollback (sample: Sample) (extra: string list) =
    let rec round (dropped: Set<int>) (rounds: int list list) =
        let generation, errors = compile sample dropped extra

        if errors.IsEmpty then
            List.rev rounds, []
        else
            let mapping = Rollback.map false generation (Rollback.parse errors)

            if mapping.Sites.IsEmpty || rounds.Length >= 5 then
                List.rev rounds, errors
            else
                round (dropped + set mapping.Sites) (mapping.Sites :: rounds)

    round Set.empty []
