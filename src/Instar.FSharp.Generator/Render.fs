/// Rendering sites into the instrumented source: mutant schemata by text splicing. Splicing never moves operand text:
///   - operators:  a + b      ->  a +.!% b          (+.!% is a generated inline operator; the leading character keeps
///                                                    F#'s precedence and associativity)
///   - wraps:      "zero"     ->  (if instarOn 12 then "" else "zero"); 0  ->  (if instarOn 13 then 1 else 0);
///                 h :: t     ->  (if instarOn 14 then (t) else h :: t)
///   - `@`:        a @ b      ->  a @.! b       (@.! returns a, b or a @ b)
///   - conditions: if c then  ->  if (instarOn 12 <> (c)) then
/// A site's mutants are numbered from the site's id, which is its first mutant's id.
module Instar.FSharp.Generator.Render

open System.Text
open Instar.FSharp.Generator.Sites

/// The characters of the generated operator suffixes: operator characters, so `+.!` is still an operator that starts
/// with `+` and keeps its precedence.
let private suffixChars = "!%?&"

/// The suffix that makes an operator unique to a site: `.` then the id in base 4 over `suffixChars`.
let operatorSuffix (id: int) =
    // Least significant digit first; 0 is one digit.
    let rec digits n =
        let rest = n / 4
        suffixChars[n % 4] :: (if rest > 0 then digits rest else [])

    "." + System.String(Array.ofList (digits id))

/// The name of the generated operator for a site: `+.!`.
let operatorName (operator: string) (id: int) = operator + operatorSuffix id

/// Text that appears in the instrumented source exactly where the site is, so rollback can find which site a compile
/// error points at.
let marker (site: Site) (id: int) =
    match site.Kind with
    | Operator(op, _) -> operatorName op id
    | Append -> operatorName "@" id
    | SeqFunction helper -> $"{helper} {id} "
    | _ -> $"instarOn {id} "

/// The operator, qualified as FSharp.Core's checked one when the site is checked and Checked defines it.
let private qualify (isChecked: bool) (op: string) =
    if isChecked && (op = "+" || op = "-" || op = "*") then
        $"Microsoft.FSharp.Core.Operators.Checked.( {op} )"
    else
        $"( {op} )"

/// The generated operator's definition, for the operator module: one switch per mutant, then the original operator.
/// `None` for a site that isn't an operator.
let operatorDefinition (site: Site) (id: int) =
    match site.Kind with
    | Operator(op, isChecked) ->
        let chain =
            site.Mutants
            |> List.mapi (fun i m ->
                let keyword = if i = 0 then "if" else "elif"
                $"{keyword} instarOn {id + i} then {qualify isChecked m.Replacement} a b")
            |> String.concat " "

        Some $"    let inline ( {operatorName op id} ) a b = {chain} else {qualify isChecked op} a b"
    | Append ->
        let name = operatorName "@" id
        Some $"    let inline ( {name} ) a b = if instarOn {id} then a elif instarOn {id + 1} then b else a @ b"
    | _ -> None

/// `(if instarOn a then r1 elif instarOn b then r2 else original)`
let private switchChain (id: int) (replacements: string list) (original: string) =
    let sb = StringBuilder("(")

    replacements
    |> List.iteri (fun i r ->
        sb.Append(if i = 0 then "if" else " elif").Append($" instarOn {id + i} then {r}")
        |> ignore)

    sb.Append($" else {original})").ToString()

/// One site's instrumented text. `render (a, b)` renders a sub-range of the source with the sites nested in it.
let private build (text: string) (site: Site) (id: int) (render: int * int -> string) =
    match site.Kind with
    | Operator _
    | Append ->
        let op =
            match site.Kind with
            | Operator(op, _) -> op
            | _ -> "@"

        let before = site.Start > 0 && not (System.Char.IsWhiteSpace text[site.Start - 1])

        let after = site.End < text.Length && not (System.Char.IsWhiteSpace text[site.End])

        (if before then " " else "") + operatorName op id + (if after then " " else "")
    | Logical(op, os, oe) ->
        // Short-circuiting operators can't become functions, so the whole expression is switched.
        let a = (render (site.Start, os)).TrimEnd()
        let b = (render (oe, site.End)).TrimStart()
        let replacement = site.Mutants.Head.Replacement
        $"(if instarOn {id} then ({a} {replacement} {b}) else ({a} {op} {b}))"
    | SeqFunction helper -> $"({helper} {id} {site.Mutants.Head.Replacement} {render (site.Start, site.End)})"
    | Condition -> $"(instarOn {id} <> ({render (site.Start, site.End)}))"
    // The tail in parentheses: a tail that's a `match` or a `let` would take the `else` in.
    | Cons -> switchChain id (site.Mutants |> List.map (fun m -> $"({m.Replacement})")) (render (site.Start, site.End))
    | UnionCase
    | ModuleFunction
    | StringLiteral
    | BooleanLiteral
    | NumericLiteral
    | EmptyValue
    | FormatText
    | StringMethod -> switchChain id (site.Mutants |> List.map _.Replacement) (render (site.Start, site.End))

/// Renders a file's text with its sites, each with its id. Sites nest by span; the analysis has already removed
/// partial overlaps.
let file (text: string) (sites: (Site * int) list) =
    let sorted = sites |> List.sortBy (fun (s, _) -> s.Start, -s.End) |> Array.ofList

    // `inside` is the index of the site being built (-1 for the file), so that site doesn't render itself again, nor
    // does an earlier site with the same span.
    let rec renderRange (s: int) (e: int) (inside: int) =
        let sb = StringBuilder()
        let mutable pos = s

        for i in 0 .. sorted.Length - 1 do
            let site, id = sorted[i]

            if
                i <> inside
                && site.Start >= pos
                && site.End <= e
                && site.Start >= s
                && not (i < inside && site.Start = s && site.End = e)
            then
                sb.Append(text, pos, site.Start - pos) |> ignore
                sb.Append(build text site id (fun (a, b) -> renderRange a b i)) |> ignore
                pos <- site.End

        sb.Append(text, pos, e - pos) |> ignore
        sb.ToString()

    renderRange 0 text.Length -1

/// The name of a project's operator module.
let moduleName (project: string) =
    "InstarOps_" + project.Replace('.', '_').Replace('-', '_')

/// The module of switch operators and helpers for one project, compiled before its sources. `definitions` are the
/// operator definitions of its sites.
let operatorModule (project: string) (definitions: string list) =
    let moduleName = moduleName project

    [
        "// Generated by Instar. Switch operators for the mutants in this project."
        "namespace global"
        ""
        "[<AutoOpen>]"
        $"module {moduleName} ="
        "    let inline instarOn (id: int) = Instar.MutantControl.On id"
        // Seq swaps go through these: `(if c then Seq.max else Seq.min) xs` would lose the coercion of `xs` to seq<_>
        // that F# inserts only when a named function is applied directly, so the input is a flexible #seq<'T>.
        "    let inline instarSeq1 (id: int) (f: seq<'T> -> 'R) (g: seq<'T> -> 'R) (xs: #seq<'T>) : 'R ="
        "        if instarOn id then f (xs :> seq<'T>) else g (xs :> seq<'T>)"
        "    let inline instarSeq2 (id: int) (f: 'A -> seq<'T> -> 'R) (g: 'A -> seq<'T> -> 'R) (a: 'A) (xs: #seq<'T>) : 'R ="
        "        if instarOn id then f a (xs :> seq<'T>) else g a (xs :> seq<'T>)"
        yield! definitions
    ]
    |> List.map (fun l -> l + "\n")
    |> String.concat ""
