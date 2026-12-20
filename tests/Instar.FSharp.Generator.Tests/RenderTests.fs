module Instar.FSharp.Generator.Tests.RenderTests

open Xunit
open Instar.FSharp.Generator
open Instar.FSharp.Generator.Tests.Check

let private header = "module Sample\n\n"

/// The instrumented text of a one-line body, without the module header, and the operator definitions.
let private rendered (line: string) =
    let generation = generate (analyze (header + line + "\n"))

    let text =
        match generation.Files with
        | [ f ] -> f.Text.Substring(header.Length).TrimEnd '\n'
        | [] -> line
        | _ -> failwith "one file expected"

    let definitions =
        generation.OperatorModules.Head.Text.Split '\n'
        |> Array.filter (fun l -> l.Contains "let inline ( ")
        |> Array.map _.Trim()
        |> List.ofArray

    text, definitions

[<Fact>]
let ``an operator becomes a generated operator, spaced so it still parses`` () =
    let text, definitions = rendered "let f (a: int) (b: int) = a+b"

    Assert.Equal("let f (a: int) (b: int) = a +.% b", text)

    Assert.Equal<string list>([ "let inline ( +.% ) a b = if instarOn 1 then ( - ) a b else ( + ) a b" ], definitions)

[<Fact>]
let ``a comparison's operator switches between its two mutants`` () =
    let text, definitions = rendered "let f (a: int) (b: int) = a < b"

    Assert.Equal("let f (a: int) (b: int) = a <.% b", text)

    Assert.Equal<string list>(
        [
            "let inline ( <.% ) a b = if instarOn 1 then ( <= ) a b elif instarOn 2 then ( >= ) a b else ( < ) a b"
        ],
        definitions
    )

[<Fact>]
let ``checked arithmetic stays checked in the generated operator`` () =
    let _, definitions =
        rendered "open Microsoft.FSharp.Core.Operators.Checked\nlet f (a: int) (b: int) = a - b"

    Assert.Equal<string list>(
        [
            "let inline ( -.% ) a b = if instarOn 1 then Microsoft.FSharp.Core.Operators.Checked.( + ) a b else Microsoft.FSharp.Core.Operators.Checked.( - ) a b"
        ],
        definitions
    )

[<Fact>]
let ``logic switches the whole expression, with nested sites rendered inside it`` () =
    let text, _ = rendered "let f (a: int) (ok: bool) = a > 0 && ok"

    Assert.Equal("let f (a: int) (ok: bool) = (if instarOn 1 then (a >.? 0 || ok) else (a >.? 0 && ok))", text)

[<Fact>]
let ``literals, union cases and module functions are wrapped in a switch`` () =
    let text, _ = rendered "let f (xs: int list) = (\"a\", true, Some 1, List.min xs)"

    Assert.Equal(
        "let f (xs: int list) = ((if instarOn 1 then \"\" else \"a\"), (if instarOn 2 then false else true), (if instarOn 3 then None else Some 1), (if instarOn 4 then List.max else List.min) xs)",
        text
    )

[<Fact>]
let ``Seq functions go through their helper`` () =
    let text, _ = rendered "let f (xs: int list) = xs |> Seq.take 2"

    Assert.Equal("let f (xs: int list) = xs |> (instarSeq2 1 Seq.skip Seq.take) 2", text)

[<Fact>]
let ``a condition is compared with its switch`` () =
    let text, _ = rendered "let f (ok: bool) = if ok then 1 else 2"

    Assert.Equal("let f (ok: bool) = if (instarOn 1 <> (ok)) then 1 else 2", text)

[<Fact>]
let ``operator suffixes are the id in base 4`` () =
    Assert.Equal<string list>(
        [ ".!"; ".%"; ".?"; ".&"; ".!%"; ".%%"; ".&&&" ],
        [ 0; 1; 2; 3; 4; 5; 63 ] |> List.map Render.operatorSuffix
    )

[<Fact>]
let ``markers name each site where it appears in the instrumented text`` () =
    let generation =
        generate (analyze (header + "let f (a: int) (xs: int list) = (a + 1, xs |> Seq.head, \"s\")\n"))

    Assert.Equal<string list>([ "+.%"; "instarSeq1 2 "; "instarOn 3 " ], generation.Sites |> List.map _.Marker)

    let text = generation.Files.Head.Text
    Assert.All(generation.Sites, fun s -> Assert.Contains(s.Marker, text))

[<Fact>]
let ``a numeric literal is wrapped in a switch`` () =
    let generation = generate (analyzeAll (header + "let notFound () = -1\n"))

    let text = generation.Files.Head.Text.Substring(header.Length).TrimEnd '\n'

    Assert.Equal("let notFound () = (if instarOn 1 then 0 else -1)", text)

[<Fact>]
let ``List splices a generated operator for append and wraps a cons, a chain's inner cons inside its outer one`` () =
    let generation =
        generate (
            analyzeAll (
                header
                + "let joined (a: int list) (b: int list) = a @ b\n"
                + "let consed (h: int) (t: int list) = h :: t\n"
                + "let chained (t: int list) = 1 :: 2 :: t\n"
            )
        )

    let text = generation.Files.Head.Text.Substring(header.Length).TrimEnd '\n'

    let definitions =
        generation.OperatorModules.Head.Text.Split '\n'
        |> Array.filter (fun l -> l.Contains "let inline ( @")
        |> Array.map _.Trim()
        |> List.ofArray

    Assert.Equal(
        "let joined (a: int list) (b: int list) = a @.% b\n"
        + "let consed (h: int) (t: int list) = (if instarOn 3 then (t) else h :: t)\n"
        + "let chained (t: int list) = (if instarOn 4 then (2 :: t) else (if instarOn 5 then 2 else 1) :: "
        + "(if instarOn 6 then (t) else (if instarOn 7 then 3 else 2) :: t))",
        text
    )

    Assert.Equal<string list>(
        [
            "let inline ( @.% ) a b = if instarOn 1 then a elif instarOn 2 then b else a @ b"
        ],
        definitions
    )

[<Fact>]
let ``Format wraps a format string and an interpolated string in a switch`` () =
    let generation =
        generate (
            analyzeAll (
                header
                + "let one (x: int) = sprintf \"one: %d\" x\n"
                + "let two (x: int) = $\"two: {x}\"\n"
            )
        )

    let text = generation.Files.Head.Text.Substring(header.Length).TrimEnd '\n'

    Assert.Equal(
        "let one (x: int) = sprintf (if instarOn 1 then \"%d\" else \"one: %d\") x\n"
        + "let two (x: int) = (if instarOn 2 then $\"{x}\" else $\"two: {x}\")",
        text
    )

[<Fact>]
let ``Empty wraps string x and a name returned from a match arm in a switch`` () =
    let generation =
        generate (
            analyzeAll (
                header
                + "let text (n: int) = string n\n"
                + "let rec rev acc xs = match xs with | [] -> acc | h :: t -> rev (h :: acc) t\n"
            )
        )

    let text = generation.Files.Head.Text.Substring(header.Length).TrimEnd '\n'

    Assert.Equal(
        "let text (n: int) = (if instarOn 1 then \"\" else string n)\n"
        + "let rec rev acc xs = match xs with | [] -> (if instarOn 2 then [] else acc) | h :: t -> "
        + "rev ((if instarOn 3 then (acc) else h :: acc)) t",
        text
    )

[<Fact>]
let ``an operator passed as a value becomes a generated operator inside its parentheses, checked under open Checked``
    ()
    =
    let generation =
        generate (
            analyzeWith
                { Sites.defaultOptions with
                    Mutators = set [ "Arithmetic"; "Comparison" ]
                }
                (header
                 + "let sum (xs: int list) = List.fold (+) 0 xs\n"
                 + "let product (xs: int list) = List.fold ( * ) 1 xs\n"
                 + "let tight (xs: int list) = List.fold ( *) 1 xs\n"
                 + "let positive (xs: int list) = List.filter ((<) 0) xs\n"
                 + "module Safe =\n"
                 + "    open Checked\n"
                 + "    let total (xs: int list) = List.fold (+) 0 xs\n")
        )

    let text = generation.Files.Head.Text.Substring(header.Length).TrimEnd '\n'

    let definitions =
        generation.OperatorModules.Head.Text.Split '\n'
        |> Array.filter (fun l -> l.Contains "let inline ( ")
        |> Array.map _.Trim()
        |> List.ofArray

    Assert.Equal(
        "let sum (xs: int list) = List.fold ( +.% ) 0 xs\n"
        + "let product (xs: int list) = List.fold ( *.? ) 1 xs\n"
        + "let tight (xs: int list) = List.fold ( *.& ) 1 xs\n"
        + "let positive (xs: int list) = List.filter (( <.!% ) 0) xs\n"
        + "module Safe =\n"
        + "    open Checked\n"
        + "    let total (xs: int list) = List.fold ( +.?% ) 0 xs",
        text
    )

    Assert.Equal<string list>(
        [
            "let inline ( +.% ) a b = if instarOn 1 then ( - ) a b else ( + ) a b"
            "let inline ( *.? ) a b = if instarOn 2 then ( / ) a b else ( * ) a b"
            "let inline ( *.& ) a b = if instarOn 3 then ( / ) a b else ( * ) a b"
            "let inline ( <.!% ) a b = if instarOn 4 then ( <= ) a b elif instarOn 5 then ( >= ) a b else ( < ) a b"
            "let inline ( +.?% ) a b = if instarOn 6 then Microsoft.FSharp.Core.Operators.Checked.( - ) a b else Microsoft.FSharp.Core.Operators.Checked.( + ) a b"
        ],
        definitions
    )
