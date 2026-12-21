// Shows the real gaps among the new mutators' survivors in FSharpLint.Core (new-mutators-audit.md), through its public
// API. Run by acceptance/run-probe.sh on an instrumented build of FSharpLint.Core.Tests.
#r "FSharp.Compiler.Service.dll"
#r "FSharpLint.Core.dll"
#nowarn "44" // lintSource is marked obsolete for callers that could block.

open System.IO
open FSharpLint.Application
open FSharpLint.Framework.Configuration
open FSharpLint.Rules

let scenario name (f: unit -> string list) =
    printfn "== %s" name

    try
        f () |> List.iter (printfn "%s")
    with e ->
        printfn "%s: %s" (e.GetType().Name) e.Message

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
                    | Some fix ->
                        match fix.Force() with
                        | None -> "an empty fix"
                        | Some fix -> $"fix '{fix.FromText}' -> '{fix.ToText}'"

                $"{w.RuleIdentifier} {w.RuleName} at {w.Details.Range.StartLine}:{w.Details.Range.StartColumn}: {w.Details.Message}; {fix}"
        ]
    | Lint.LintResult.Failure failure -> [ $"failure: {failure.Description}" ]

let lint rule config source =
    Lint.lintSource (only rule config) source |> shown

let partials = """{ "allowedPartials": [], "additionalPartials": [] }"""

// #1768: a partial member call in a function declared before one whose body is a match. The rule looks for the call's
// receiver among the file's typed declarations, latest first.
scenario "noPartialFunctions: before a function that is a match" (fun () ->
    lint
        "noPartialFunctions"
        partials
        "module M\n\nlet f (xs: int list) = (List.tryHead xs).Value\n\nlet g x =\n    match x with\n    | 1 -> \"a\"\n    | _ -> \"b\"\n")

// #1776: partial member calls on the parts of union values taken apart by patterns.
scenario "noPartialFunctions: in union patterns" (fun () ->
    lint
        "noPartialFunctions"
        partials
        "module M\n\ntype W = W of int option\n\nlet f (W o) = o.Value\n\nlet g (x: W option) =\n    match x with\n    | Some(W o) -> (o).Value\n    | None -> 0\n\nlet h (xs: int option list) =\n    match xs with\n    | o :: _ -> (o).Value\n    | [] -> 0\n")

// #2126: classes with a primary constructor, with and without blank lines between their members.
scenario "classMemberSpacing: classes with a primary constructor" (fun () ->
    lint
        "classMemberSpacing"
        ""
        "module M\n\ntype A() =\n    member _.X = 1\n    member _.Y = 2\n\ntype B() =\n\n    member _.X = 1\n\n    member _.Y = 2\n\ntype C(x: int) =\n    let y = x\n    member _.X = y\n\ntype D() = class end\n\ntype E() =\n    inherit System.Object()\n    interface System.IDisposable with\n        member _.Dispose() = ()\n    member _.X = 1\n")

// #2126: members after `with`, which FCS gives the type definition beside its primary constructor, not its body.
scenario "classMemberSpacing: members after with" (fun () ->
    lint
        "classMemberSpacing"
        ""
        "module M\n\ntype A() =\n    class\n    end\n    with\n        member _.X = 1\n\n        member _.Y = 2\n")

// #2540, #2553, #2586, #2594 and #2605: the rules' identifiers, as public values and on the warnings two of them give.
scenario "rule identifiers" (fun () ->
    [
        $"MaxLinesInConstructor {Identifiers.MaxLinesInConstructor}"
        $"EnumCasesNames {Identifiers.EnumCasesNames}"
        $"FavourConsistentThis {Identifiers.FavourConsistentThis}"
        $"UsedUnderscorePrefixedElements {Identifiers.UsedUnderscorePrefixedElements}"
        $"DiscourageStringInterpolationWithStringFormat {Identifiers.DiscourageStringInterpolationWithStringFormat}"
    ])

scenario "enumCasesNames: a lower-case case" (fun () ->
    lint
        "enumCasesNames"
        """{ "naming": "PascalCase", "underscores": "None" }"""
        "module M\n\ntype E =\n    | lower = 1\n")

scenario "usedUnderscorePrefixedElements: a used value" (fun () ->
    lint "usedUnderscorePrefixedElements" "" "module M\n\nlet f () =\n    let _x = 1\n    _x + 1\n")

// #2733: a one-letter module name, which the rule must check.
scenario "moduleNames: a one-letter name" (fun () ->
    lint "moduleNames" """{ "naming": "PascalCase", "underscores": "None" }""" "module a\n\nlet x = 1\n")

// ---------- The top-up for M6 D3: survivors of the thinly sampled mutators ----------

// #322: a configuration file that can't be loaded.
scenario "a configuration that can't be loaded" (fun () ->
    let path = Path.GetTempFileName()
    File.WriteAllText(path, "{ not json")

    let parameters =
        { Lint.OptionalLintParameters.Default with
            Configuration = Lint.ConfigurationParam.FromFile path
        }

    match Lint.lintSource parameters "module M\n\nlet x = 1\n" with
    | Lint.LintResult.Failure failure ->
        [
            $"failure, {failure.Description.Length > 40}: {failure.Description.Split('\n').[0]}"
        ]
    | result -> shown result)

// #1085: a recursive function without [<TailCall>], not nested.
scenario "ensureTailCallDiagnosticsInRecursiveFunctions: a top-level function" (fun () ->
    lint
        "ensureTailCallDiagnosticsInRecursiveFunctions"
        ""
        "module M\n\nlet rec f x = if x = 0 then 0 else f (x - 1)\n")

// #2251: a tab in a string literal, followed by other code.
scenario "noTabCharacters: in a string literal" (fun () ->
    lint "noTabCharacters" "" "module M\n\nlet a = \"x\ty\"\nlet b = 1\n")

// #362: a hint binding one variable twice, on copies of a record that set different fields to the same value.
scenario "hints: one variable over two record expressions" (fun () ->
    let path = Path.GetTempFileName()
    File.WriteAllText(path, """{ "hints": { "add": [ "a = a ===> true" ] } }""")

    Lint.lintSource
        { Lint.OptionalLintParameters.Default with
            Configuration = Lint.ConfigurationParam.FromFile path
        }
        "module M\n\ntype R = { A: int; B: int }\n\nlet f r = ({ r with A = 1 } = { r with B = 1 })\n\nlet g r = ({ r with A = 1 } = { r with A = 1 })\n"
    |> shown)

// #2271: one trailing space after something that isn't an operator, and after one that is.
scenario "trailingWhitespaceOnLine: one space allowed after an operator" (fun () ->
    lint
        "trailingWhitespaceOnLine"
        """{ "numberOfSpacesAllowed": 0, "oneSpaceAllowedAfterOperator": true, "ignoreBlankLines": true }"""
        "module M\n\nlet x = 1 \nlet y = 1 + \n        2\n")

// #121 and #127: ignore paths with a trailing or doubled separator, and an escaped `!`.
scenario "ignore paths" (fun () ->
    let sep = string Path.DirectorySeparatorChar

    [
        for pattern in [ "src/"; "src//a.fs"; "/src/a.fs"; "src/a.fs"; @"\!a.fs" ] do
            for file in [ $"src{sep}a.fs"; $"src{sep}b{sep}a.fs"; "a.fs"; "!a.fs" ] do
                let ignored =
                    IgnoreFiles.shouldFileBeIgnored [ IgnoreFiles.parseIgnorePath pattern ] file

                $"{pattern} {file}: {ignored}"
    ])

// #862: a record's members separated by a blank line and an indented comment. The rule checks the members FCS gives
// the type definition: a record's, not those in a class's body.
scenario "classMemberSpacing: an indented comment between members" (fun () ->
    lint
        "classMemberSpacing"
        ""
        "module M\n\ntype R =\n    { A: int }\n\n    member _.X = 1\n\n    // about Y\n    member _.Y = 2\n")

// #1410: a public function whose quoted name ends with `|` (a function's name is a long-ident pattern; a value's isn't
// checked there).
scenario "publicValuesNames: a quoted name that ends with |" (fun () ->
    lint
        "publicValuesNames"
        """{ "naming": "CamelCase", "underscores": "None" }"""
        "module M\n\nlet ``Lower|`` x = x\n")

// #1928: the fix for a redundant `new`.
scenario "redundantNewKeyword: the fix" (fun () ->
    lint
        "redundantNewKeyword"
        ""
        "module M\n\nlet sb = new System.Text.StringBuilder()\n\nlet sb2 =  new   System.Text.StringBuilder()   \n")

// #2698: an active pattern written with spaces.
scenario "activePatternNames: written with spaces" (fun () ->
    lint
        "activePatternNames"
        """{ "naming": "PascalCase", "underscores": "None" }"""
        "module M\n\nlet (| Even | _ |) x = if x % 2 = 0 then Some x else None\n\nlet (|odd|_|) x = if x % 2 = 1 then Some x else None\n")

// #2698: a quoted name that looks like an active pattern's, with a space before its `_`. FCS writes an active pattern's
// own name without spaces.
scenario "activePatternNames: a quoted name with spaces" (fun () ->
    lint
        "activePatternNames"
        """{ "naming": "PascalCase", "underscores": "None" }"""
        "module M\n\nlet ``|Odd| _ |`` x = Some x\n")

// #1027: a value shadowed in an `as` pattern, in a match clause and in a `let`.
scenario "disallowShadowing: in an as pattern" (fun () ->
    lint "disallowShadowing" "" "module M\n\nlet f x =\n    match 1 with\n    | _ as x -> x\n")

// The rule looks at a match clause's pattern when the value shadowed is bound there, in the clause the shadowing is in.
scenario "disallowShadowing: shadowing what an as pattern binds" (fun () ->
    lint
        "disallowShadowing"
        ""
        "module M\n\nlet f () =\n    match 1 with\n    | _ as x ->\n        let x = 2\n        x\n")

scenario "disallowShadowing: in a let's as pattern" (fun () ->
    lint
        "disallowShadowing"
        ""
        "module M\n\nlet f x =\n    let (_ as x) = 1\n    x\n\nlet g y =\n    let (a, _) as y = (1, 2)\n    a\n")

// #1722, #1733, #1732 and #1744: partial member calls in a coercion, in an if's branch, before a function that is an
// if, and in a constructor's argument.
scenario "noPartialFunctions: in a coercion" (fun () ->
    lint
        "noPartialFunctions"
        partials
        "module M\n\nlet f (xs: int list) = ((List.tryHead xs).Value :> System.IComparable)\n")

scenario "noPartialFunctions: in an if's branch" (fun () ->
    lint
        "noPartialFunctions"
        partials
        "module M\n\nlet f (xs: int list) b = if b then (List.tryHead xs).Value else 0\n")

scenario "noPartialFunctions: before a function that is an if" (fun () ->
    lint
        "noPartialFunctions"
        partials
        "module M\n\nlet f (xs: int list) = (List.tryHead xs).Value\n\nlet g b = if b then 1 else 2\n")

scenario "noPartialFunctions: in a constructor's argument" (fun () ->
    lint
        "noPartialFunctions"
        partials
        "module M\n\nlet f (xs: string list) = System.Text.StringBuilder((List.tryHead xs).Value)\n")

// #263: the assembly's resources, of which the default configuration is the one whose name ends with fsharplint.json.
scenario "resources" (fun () ->
    typeof<FSharpLint.Framework.Rules.Rule>.Assembly.GetManifestResourceNames()
    |> Array.sort
    |> List.ofArray)
