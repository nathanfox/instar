/// Type-checks a small F# source as the only file of a .NET project and analyses it.
module Instar.FSharp.Generator.Tests.Check

open System.IO
open FSharp.Compiler.CodeAnalysis
open FSharp.Compiler.Diagnostics
open FSharp.Compiler.Text
open Instar.FSharp.Generator

let private checker = lazy (Projects.createChecker ())

/// The project options: a script's (the SDK's reference assemblies), with the source as an ordinary `.fs` file.
let private projectOptions =
    lazy
        (let path = Path.Combine(Path.GetTempPath(), "instar-tests", "Sample.fsx")

         let options, _ =
             checker.Value.GetProjectOptionsFromScript(
                 path,
                 SourceText.ofString "",
                 assumeDotNetFramework = false,
                 useSdkRefs = true
             )
             |> Async.RunSynchronously

         options)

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

/// Analyses `source` with every mutator on.
let analyze source = analyzeWith Sites.defaultOptions source

/// Each mutant as `mutator: original -> replacement`, in site order.
let mutants (analysis: Sites.FileAnalysis) =
    [
        for site in analysis.Sites do
            for m in site.Mutants do
                $"{m.Mutator}: {m.Original} -> {m.Replacement}"
    ]

/// Each refusal's reason.
let refusals (analysis: Sites.FileAnalysis) = analysis.Refusals |> List.map _.Reason
