// FSharpLint survivor probes. Run through ../run-probe.sh: once with no mutant, once per INSTAR_ACTIVE=<id>.
// References the instrumented build copied to out/audit-bin/fsharplint, including the test assembly, whose
// TestAstNodeRuleBase lints a snippet with one rule.
#r "../../out/audit-bin/fsharplint/Instar.MutantControl.dll"
#r "../../out/audit-bin/fsharplint/FSharp.Compiler.Service.dll"
#r "../../out/audit-bin/fsharplint/FSharpLint.Core.dll"
#r "../../out/audit-bin/fsharplint/nunit.framework.dll"
#r "../../out/audit-bin/fsharplint/nunit.framework.legacy.dll"
#r "../../out/audit-bin/fsharplint/FSharpLint.Core.Tests.dll"

open FSharpLint.Rules
open FSharpLint.Application
open FSharpLint.Framework

let show name (f: unit -> obj) =
    let v = try f () with e -> box $"threw {e.GetType().Name}: {e.Message}"
    printfn "== %s" name
    printfn "%A" v

type Probe(rule) =
    inherit FSharpLint.Core.Tests.TestAstNodeRuleBase.TestAstNodeRuleBase(rule)

let lintWith rule (code: string) =
    let p = Probe(rule)
    p.Parse code
    p.ErrorMsg

/// Lints source with the full default configuration (or the given one) and lists rule name and message per warning.
let lint (config: Configuration.Configuration option) (code: string) =
    let parameters =
        match config with
        | Some c -> { Lint.OptionalLintParameters.Default with Configuration = Lint.ConfigurationParam.Configuration c }
        | None -> Lint.OptionalLintParameters.Default
    match Lint.asyncLintSource parameters code |> Async.RunSynchronously with
    | Lint.LintResult.Success ws -> ws |> List.map (fun w -> $"{w.RuleName}: {w.Details.Message}") |> box
    | Lint.LintResult.Failure f -> box $"failure {f}"

// #72 Configuration.fs:49: BindingFlags for the DU converter's constructor (`|||` -> `&&&`)
show "parse config with DU value" (fun () -> box (Configuration.parseConfig """{ "typedItemSpacing": { "enabled": true, "config": { "typedItemStyle": "SpaceAfter" } } }""" |> fun c -> sprintf "%A" c.TypedItemSpacing))
// #359, #415 AstInfo.isOperator
for id in [ "op_LessThan"; "op_Addition"; "op_"; "abcLess"; "xyzPlus"; "foo"; "test" ] do
    show $"isOperator {id}" (fun () -> box (AstInfo.isOperator id))
// #678, #685 rule names: in warnings, and in suppression comments
show "FavourAsKeyword warning" (fun () -> box (lint None "module Program\n\nmatch \"\" with\n| bar when bar = \"baz\" -> ()\n"))
show "FavourIgnoreOverLetWild warning" (fun () -> box (lint None "module Program\n\nlet _ = ()\n"))
show "FavourIgnoreOverLetWild suppressed" (fun () -> box (lint None "module Program\n\n// fsharplint:disable-next-line FavourIgnoreOverLetWild\nlet _ = ()\n"))
show "FavourAsKeyword suppressed" (fun () -> box (lint None "module Program\n\n// fsharplint:disable-next-line FavourAsKeyword\nmatch \"\" with\n| bar when bar = \"baz\" -> ()\n"))
// #1213, #1215, #1223, #1231 NoMutatorFunctions table entries
let mutators = NoMutatorFunctions.rule { AdditionalMutatorFunctions = []; AllowedMutatorFunctions = [] }
show "Array.sortInPlaceBy" (fun () -> box (lintWith mutators "let x = Array.sortInPlaceBy id [|2; 1|]"))
show "Array.sortInPlaceWith" (fun () -> box (lintWith mutators "let x = Array.sortInPlaceWith compare [|2; 1|]"))
show "Array.blit" (fun () -> box (lintWith mutators "let x = Array.blit [|1|] 0 [|0|] 0 1"))
show "Dictionary" (fun () -> box (lintWith mutators "let d = System.Collections.Generic.Dictionary<int, int>()\nd.Add(1, 1)"))
// #1955 HintsHelper: a hint whose variable occurs twice
let hintConfig = Configuration.parseConfig """{ "hints": { "add": [ "a + a ===> 2 * a" ] } }"""
for code in [ "let y = x + x"; "let y = f x + f x"; "let y = (g 1 2) + (g 1 2)"; "let y = (g 1 2) + (g 1 3)" ] do
    show $"hint a + a: {code}" (fun () -> box (lint (Some hintConfig) code |> sprintf "%A"))
// #2112 NoAsyncRunSynchronouslyInLibrary: a [<TestMethod>] (MSTest) marks test code
show "RunSynchronously in [<TestMethod>]" (fun () ->
    box (lintWith NoAsyncRunSynchronouslyInLibrary.rule "module Tests\n\ntype FooTest () =\n    [<TestMethod>]\n    member this.Foo() =\n        async { return () } |> Async.RunSynchronously\n"))
show "RunSynchronously in [<Test>]" (fun () ->
    box (lintWith NoAsyncRunSynchronouslyInLibrary.rule "module Tests\n\ntype FooTest () =\n    [<Test>]\n    member this.Foo() =\n        async { return () } |> Async.RunSynchronously\n"))
// #1955 again: the repeated variable followed by more of the hint, so the index after it matters
for hint in [ "a + a + b ===> 2 * a + b"; "max a a + b ===> a + b"; "List.map a (List.map a b) ===> List.map (a >> a) b" ] do
    let config = Configuration.parseConfig (sprintf "{ \"hints\": { \"add\": [ \"%s\" ] } }" hint)
    for code in [ "let y = x + x + 1"; "let y = (g 1) + (g 1) + (h 2)"; "let y = max x x + 1"; "let y = max (k 1) (k 1) + (k 2)"; "let y = List.map f (List.map f xs)"; "let y = List.map (g 1) (List.map (g 1) (k 2))" ] do
        show $"hint [{hint}]: {code}" (fun () -> box (lint (Some config) code |> sprintf "%A"))
