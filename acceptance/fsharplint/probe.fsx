// Shows the real gaps among the survivor audit's mutants in FSharpLint.Core (survivor-audit.md), through its public API.
// Run by acceptance/run-probe.sh on the first reference's instrumented build of FSharpLint.Core.Tests.
#r "FSharp.Compiler.Service.dll"
#r "FSharpLint.Core.dll"
#nowarn "44" // lintSource is marked obsolete for callers that could block.

open System.IO
open FSharp.Compiler.CodeAnalysis
open FSharp.Compiler.Text
open FSharpLint.Application
open FSharpLint.Framework

let scenario name (f: unit -> string list) =
    printfn "== %s" name

    try
        f () |> List.iter (printfn "%s")
    with e ->
        printfn "%s" (e.GetType().Name)

/// The rule only, with the configuration given as JSON.
let only (rule: string) (config: string) =
    let path = Path.GetTempFileName()
    let more = if config = "" then "" else $""", "config": {config}"""
    File.WriteAllText(path, $"""{{ "{rule}": {{ "enabled": true{more} }} }}""")

    { Lint.OptionalLintParameters.Default with
        Configuration = Lint.ConfigurationParam.FromFile path
    }

let shown (result: Lint.LintResult) =
    match result with
    | Lint.LintResult.Success warnings ->
        [
            $"{warnings.Length} warning(s)"

            for w in warnings do
                let fix =
                    match w.Details.SuggestedFix with
                    | None -> "no fix"
                    | Some fix when isNull (box fix) -> "a null fix"
                    | Some fix ->
                        match fix.Force() with
                        | None -> "an empty fix"
                        | Some fix -> $"fix '{fix.FromText}' -> '{fix.ToText}'"

                $"{w.RuleName} at {w.Details.Range.StartLine}:{w.Details.Range.StartColumn}: {w.Details.Message}; {fix}"
        ]
    | Lint.LintResult.Failure failure -> [ $"failure: {failure.Description}" ]

let lint rule config source =
    Lint.lintSource (only rule config) source |> shown

scenario "Configuration.Zero: no rule is configured" (fun () ->
    let zero = Configuration.Configuration.Zero

    [
        $"TupleIndentation {zero.TupleIndentation.IsSome}"
        $"FavourTypedIgnore {zero.FavourTypedIgnore.IsSome}"
        $"TrailingNewLineInFile {zero.TrailingNewLineInFile.IsSome}"
        $"FavourNestedFunctions {zero.FavourNestedFunctions.IsSome}"
    ])

let camelCase = """{ "naming": "CamelCase", "underscores": "None" }"""

scenario "publicValuesNames: an operator's definition" (fun () ->
    lint "publicValuesNames" camelCase "module M\n\nlet (>) a b = a + b\n")

scenario "hints: matched at several depths" (fun () ->
    let path = Path.GetTempFileName()

    File.WriteAllText(
        path,
        """{ "hints": { "add": [ "not (a = b) ===> a <> b", "not (a <> b) ===> a = b", "x = true ===> x" ] } }"""
    )

    Lint.lintSource
        { Lint.OptionalLintParameters.Default with
            Configuration = Lint.ConfigurationParam.FromFile path
        }
        "module M\n\nlet f a b = not (a = b)\n\nlet g a b = not (a <> b)\n\nlet h x = (x = true)\n"
    |> shown)

scenario "tupleOfWildcards: one wildcard beside a variable" (fun () ->
    lint
        "tupleOfWildcards"
        ""
        "module M\n\ntype T = A of int * int\n\nlet f x =\n    match x with\n    | A(_, n) -> n\n")

scenario "uselessBinding: in a module, and its fix" (fun () ->
    lint "uselessBinding" "" "module M\n\nlet a = 10\n\nmodule N =\n    let a = a\n")

scenario "uselessBinding: in a function" (fun () ->
    lint "uselessBinding" "" "module M\n\nlet f () =\n    let a = 10\n    let a = a\n    a\n")

/// Parsed under the given file name, without types.
let parsed (name: string) (source: string) : Lint.ParsedFileInformation =
    let checker = FSharpChecker.Create()

    let options =
        { FSharpParsingOptions.Default with
            SourceFiles = [| name |]
        }

    let result =
        checker.ParseFile(name, SourceText.ofString source, options)
        |> Async.RunSynchronously

    {
        Ast = result.ParseTree
        Source = source
        TypeCheckResults = None
        ProjectCheckResults = None
    }

scenario "internalValuesNames: source without type information" (fun () ->
    Lint.lintParsedSource
        (only "internalValuesNames" camelCase)
        (parsed "M.fs" "module M\n\nlet internal Main () = 1\n")
    |> shown)

scenario "moduleNames: a script whose name isn't a module's" (fun () ->
    Lint.lintParsedFile
        (only "moduleNames" """{ "naming": "PascalCase", "underscores": "None" }""")
        (parsed "3i-3.fsx" "let x = 1\n")
        "3i-3.fsx"
    |> shown)

scenario "synchronousFunctionNames: the rule's name" (fun () ->
    lint "synchronousFunctionNames" "" "module M\n\nlet AsyncFoo (): int = 1\n")

scenario "noPartialFunctions: Array.find and Seq.reduce" (fun () ->
    lint
        "noPartialFunctions"
        """{ "allowedPartials": [], "additionalPartials": [] }"""
        "module M\n\nlet a = Array.find\n\nlet b = Seq.reduce\n")

scenario "noPartialFunctions: Option.Value has no fix" (fun () ->
    lint
        "noPartialFunctions"
        """{ "allowedPartials": [], "additionalPartials": [] }"""
        "module M\n\nlet f (xs: int list) = (List.tryHead xs).Value\n")

scenario "maxLinesInFunction: a function in a function in a function" (fun () ->
    lint
        "maxLinesInFunction"
        """{ "maxLines": 3 }"""
        "module M\n\nlet f x =\n    let g y =\n        let h z =\n            z + 1\n        h y\n    let a = g x\n    let b = a\n    let c = b\n    c\n")

scenario "indentation: a pipeline that starts at an odd column" (fun () ->
    lint
        "indentation"
        ""
        "module M\n\nlet r =\n   [ 1 ]\n   |> List.map (fun x ->\n       x)\n   |> List.map (fun x ->\n           x)\n\nlet s = [ 1\n          2 ]\n\nlet t =\n    { new System.Object() with\n          member this.ToString() =\n              \"\" }\n\nlet u = 1 +\n         2 +\n            3\n")

scenario "maxCharactersOnLine: the rule's name" (fun () ->
    lint "maxCharactersOnLine" """{ "maxCharactersOnLine": 20 }""" "module M\n\nlet aRatherLongName = 12345\n")

scenario "nullArgWithSingleArgument: the message" (fun () ->
    lint "nullArgWithSingleArgument" "" "module M\n\nlet f () = nullArg \"x\" \"y\"\n")
