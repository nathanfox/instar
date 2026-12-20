module Instar.FSharp.Generator.Tests.SitesTests

open Xunit
open Instar.FSharp.Generator
open Instar.FSharp.Generator.Sites
open Instar.FSharp.Generator.Tests.Check

let private source (lines: string list) =
    "module Sample\n\n" + String.concat "\n" lines + "\n"

let private sitesOf lines = analyze (source lines)

let private assertMutants (expected: string list) (analysis: FileAnalysis) =
    Assert.Equal<string list>(expected, mutants analysis)

let private assertRefused (reason: RefusalReason) (analysis: FileAnalysis) =
    Assert.Contains(reason, refusals analysis)

// ---------------------------------------------------------------- Arithmetic

[<Fact>]
let ``arithmetic operators on primitive numbers are swapped`` () =
    sitesOf
        [
            "let f (a: int) (b: int) = a + b"
            "let g (a: float) (b: float) = a - b"
            "let h (a: int64) (b: int64) = a * b"
            "let i (a: decimal) (b: decimal) = a / b"
            "let j (a: int) (b: int) = a % b"
        ]
    |> assertMutants
        [
            "Arithmetic: + -> -"
            "Arithmetic: - -> +"
            "Arithmetic: * -> /"
            "Arithmetic: / -> *"
            "Arithmetic: % -> *"
        ]

[<Fact>]
let ``units of measure keep + and - but refuse * and /`` () =
    let analysis =
        sitesOf
            [
                "[<Measure>] type m"
                "let f (a: float<m>) (b: float<m>) = a + b"
                "let g (a: float<m>) (b: float<m>) = a * b"
            ]

    assertMutants [ "Arithmetic: + -> -" ] analysis
    Assert.Equal<RefusalReason list>([ OperandType("*", "/") ], refusals analysis)

[<Fact>]
let ``string concatenation is refused: strings have no subtraction`` () =
    let analysis = sitesOf [ "let f (a: string) (b: string) = a + b" ]

    assertMutants [] analysis
    Assert.Equal<RefusalReason list>([ OperandType("+", "-") ], refusals analysis)

[<Fact>]
let ``a user type keeps only the swaps it defines`` () =
    let analysis =
        sitesOf
            [
                "type V ="
                "    { X: int }"
                "    static member (+)(a: V, b: V) = { X = a.X }"
                "    static member (-)(a: V, b: V) = { X = b.X }"
                "    static member (*)(a: V, b: V) = { X = a.X }"
                "let f (a: V) (b: V) = a + b"
                "let g (a: V) (b: V) = a * b"
            ]

    assertMutants [ "Arithmetic: + -> -" ] analysis
    Assert.Equal<RefusalReason list>([ OperandType("*", "/") ], refusals analysis)

[<Fact>]
let ``an operator in an inline function on generic operands is generic`` () =
    let analysis = sitesOf [ "let inline add a b = a + b" ]

    assertMutants [ "Arithmetic: + -> -" ] analysis
    let site = Assert.Single analysis.Sites
    Assert.True site.Generic
    Assert.Equal("add", site.Enclosing)

[<Fact>]
let ``every site in an inline function is generic, an ordinary one isn't`` () =
    let analysis =
        sitesOf
            [
                "let inline first (xs: int list) = List.head xs"
                "let second (xs: int list) = List.head xs"
            ]

    Assert.Equal<bool list>([ true; false ], analysis.Sites |> List.map _.Generic)
    Assert.Equal<string list>([ "first"; "second" ], analysis.Sites |> List.map _.Enclosing)

[<Fact>]
let ``open Checked makes the replacement operators checked`` () =
    let analysis =
        sitesOf
            [
                "module Checked ="
                "    open Microsoft.FSharp.Core.Operators.Checked"
                "    let f (a: int) (b: int) = a + b"
                "    let g (a: int) (b: int) = a / b"
                "let h (a: int) (b: int) = a + b"
            ]

    let kinds = analysis.Sites |> List.map _.Kind

    Assert.Equal<SiteKind list>([ Operator("+", true); Operator("/", true); Operator("+", false) ], kinds)

[<Fact>]
let ``a local shadowing operator isn't an operator call`` () =
    let analysis =
        sitesOf
            [
                "let f (x: int) (y: int) ="
                "    let (+) (a: int) (b: int) = a * b"
                "    x + y"
            ]

    assertMutants [ "Arithmetic: * -> /" ] analysis
    Assert.Equal<RefusalReason list>([ NoOperatorCall ], refusals analysis)

[<Fact>]
let ``a module-level shadowing operator is a foreign operator`` () =
    let analysis =
        sitesOf [ "let (+) (a: int) (b: int) = a * b"; "let f (x: int) (y: int) = x + y" ]

    assertMutants [ "Arithmetic: * -> /" ] analysis
    Assert.Equal<RefusalReason list>([ ForeignOperator "Sample" ], refusals analysis)

[<Fact>]
let ``an operator from another module is refused`` () =
    let analysis =
        sitesOf
            [
                "module Ops ="
                "    let (-) (a: int list) (b: int list) = a |> List.filter (fun x -> not (List.contains x b))"
                "open Ops"
                "let f (xs: int list) (ys: int list) = xs - ys"
            ]

    assertRefused (ForeignOperator "Sample.Ops") analysis
    Assert.DoesNotContain("Arithmetic: - -> +", mutants analysis)

[<Fact>]
let ``a named argument parses as = but isn't an equality`` () =
    let analysis = sitesOf [ "let s = System.String('x', count = 3)" ]

    assertMutants [] analysis
    Assert.Equal<RefusalReason list>([ NoOperatorCall ], refusals analysis)

// ---------------------------------------------------------------- Bitwise, Comparison, Equality, Logical

[<Fact>]
let ``bitwise operators are swapped`` () =
    sitesOf
        [
            "let f (a: int) (b: int) = a &&& b"
            "let g (a: int) (b: int) = a ||| b"
            "let h (a: int) (b: int) = a ^^^ b"
            "let i (a: int) = a <<< 1"
            "let j (a: int) = a >>> 1"
        ]
    |> assertMutants
        [
            "Bitwise: &&& -> |||"
            "Bitwise: ||| -> &&&"
            "Bitwise: ^^^ -> &&&"
            "Bitwise: <<< -> >>>"
            "Bitwise: >>> -> <<<"
        ]

[<Fact>]
let ``comparisons get a boundary and a negation mutant`` () =
    let analysis =
        sitesOf
            [
                "let a (x: int) (y: int) = x < y"
                "let b (x: int) (y: int) = x <= y"
                "let c (x: int) (y: int) = x > y"
                "let d (x: int) (y: int) = x >= y"
            ]

    assertMutants
        [
            "Comparison: < -> <="
            "Comparison: < -> >="
            "Comparison: <= -> <"
            "Comparison: <= -> >"
            "Comparison: > -> >="
            "Comparison: > -> <="
            "Comparison: >= -> >"
            "Comparison: >= -> <"
        ]
        analysis

    Assert.All(analysis.Sites, fun s -> Assert.Equal(2, s.Mutants.Length))

[<Fact>]
let ``equality operators are swapped, on any type`` () =
    sitesOf
        [
            "let a (x: string) (y: string) = x = y"
            "let b (x: int list) (y: int list) = x <> y"
        ]
    |> assertMutants [ "Equality: = -> <>"; "Equality: <> -> =" ]

[<Fact>]
let ``logical operators are swapped around the whole expression`` () =
    let text = "let f (a: bool) (b: bool) = a && b"
    let analysis = sitesOf [ text; "let g (a: bool) (b: bool) = a || b" ]

    assertMutants [ "Logical: && -> ||"; "Logical: || -> &&" ] analysis

    let site = analysis.Sites.Head
    let file = analysis.File
    Assert.Equal("a && b", file.Text.Substring(site.Start, site.End - site.Start))

    match site.Kind with
    | Logical("&&", os, oe) -> Assert.Equal("&&", file.Text.Substring(os, oe - os))
    | other -> failwithf "unexpected kind %A" other

[<Fact>]
let ``a logical expression over several lines gets no site`` () =
    sitesOf [ "let f (a: bool) (b: bool) ="; "    a"; "    && b" ]
    |> assertMutants []

// ---------------------------------------------------------------- Boolean and String

[<Fact>]
let ``boolean literals are swapped`` () =
    sitesOf [ "let t = true"; "let f = false" ]
    |> assertMutants [ "Boolean: true -> false"; "Boolean: false -> true" ]

[<Fact>]
let ``string literals are emptied, and an empty one filled`` () =
    sitesOf [ "let s = \"abc\""; "let e = \"\"" ]
    |> assertMutants [ "String: \"abc\" -> \"\""; "String: \"\" -> \"Instar was here\"" ]

[<Fact>]
let ``format strings are refused`` () =
    let analysis =
        sitesOf [ "let s = sprintf \"%d items\" 3"; "let t = System.String.Format(\"{0}\", 3)" ]

    assertMutants [ "String: \"{0}\" -> \"\"" ] analysis
    Assert.Equal<RefusalReason list>([ InFormatString ], refusals analysis)

// ---------------------------------------------------------------- Numeric (M6 D2)

/// The Numeric mutants of `lines`, analysed with every mutator on, as Numeric works beside the others.
let private numericOf lines =
    analyzeAll (source lines)
    |> mutants
    |> List.filter (fun m -> m.StartsWith("Numeric:", System.StringComparison.Ordinal))

[<Fact>]
let ``numeric literals where a value goes are increased by one`` () =
    numericOf
        [
            "type R = { Size: int }"
            "let binding = 0"
            "let arm (n: int) = match n with | 0 -> 10 | _ -> 20"
            "let branch (ok: bool) = if ok then 30 else 40"
            "let argument () = max 50 (List.length [])"
            "let named () = System.String('x', count = 60)"
            "let element () = [ 70; 80 ]"
            "let field () = { Size = 90 }"
            "let index (xs: int[]) = xs.[100]"
            "let range () = [ 110 .. 120 ]"
            "let piped () = 130 |> string"
            "let consed (xs: int list) = 140 :: xs"
        ]
    |> fun actual ->
        Assert.Equal<string list>(
            [
                "Numeric: 0 -> 1"
                "Numeric: 10 -> 11"
                "Numeric: 20 -> 21"
                "Numeric: 30 -> 31"
                "Numeric: 40 -> 41"
                "Numeric: 50 -> 51"
                "Numeric: 60 -> 61"
                "Numeric: 70 -> 71"
                "Numeric: 80 -> 81"
                "Numeric: 90 -> 91"
                "Numeric: 100 -> 101"
                "Numeric: 110 -> 111"
                "Numeric: 120 -> 121"
                "Numeric: 130 -> 131"
                "Numeric: 140 -> 141"
            ],
            actual
        )

[<Fact>]
let ``each numeric type keeps its suffix, and a unit of measure stays as written`` () =
    numericOf
        [
            "[<Measure>] type m"
            "let all () = (-1, 1L, 2uy, 3y, 4s, 5us, 6u, 7UL, 8n, 9un, 1.5, 2.5f, 1.5m, 0x1F, 1.0<m>, 2<m>, 2.0e3)"
        ]
    |> fun actual ->
        Assert.Equal<string list>(
            [
                "Numeric: -1 -> 0"
                "Numeric: 1L -> 2L"
                "Numeric: 2uy -> 3uy"
                "Numeric: 3y -> 4y"
                "Numeric: 4s -> 5s"
                "Numeric: 5us -> 6us"
                "Numeric: 6u -> 7u"
                "Numeric: 7UL -> 8UL"
                "Numeric: 8n -> 9n"
                "Numeric: 9un -> 10un"
                "Numeric: 1.5 -> 2.5"
                "Numeric: 2.5f -> 3.5f"
                "Numeric: 1.5m -> 2.5m"
                "Numeric: 0x1F -> 32"
                "Numeric: 1.0<m> -> 2.0<m>"
                "Numeric: 2<m> -> 3<m>"
                "Numeric: 2.0e3 -> 2001.0"
            ],
            actual
        )

[<Fact>]
let ``a literal that can't grow by one in its type gets no mutant`` () =
    numericOf [ "let all () = (255uy, 2147483647, 1e300, 1I)" ]
    |> fun actual -> Assert.Empty actual

[<Fact>]
let ``an operand of an operator Arithmetic, Comparison or Bitwise changes is left to it`` () =
    let lines =
        [
            "let arithmetic (n: int) = n - 1"
            "let comparison (i: int) = i < 0"
            "let bitwise (x: int) = x &&& 1"
            "let left (n: int) = 2 * n"
            "let equality (n: int) = n = 3"
            "[<Measure>] type m"
            "let scaled (d: float<m>) = d * 2.0"
        ]

    // Equality's mutant (= to <>) tests another thing than 3 to 4: that operand is mutated. So is one of an operator
    // that gets no site: `*` to `/` would change the unit.
    Assert.Equal<string list>([ "Numeric: 3 -> 4"; "Numeric: 2.0 -> 3.0" ], numericOf lines)

    // With Arithmetic off, its operands are values like any other.
    let withoutArithmetic =
        analyzeWith
            { Sites.defaultOptions with
                Mutators = Mutators.names |> Set.remove "Arithmetic"
            }
            (source lines)
        |> mutants
        |> List.filter (fun m -> m.StartsWith("Numeric:", System.StringComparison.Ordinal))

    Assert.Equal<string list>(
        [
            "Numeric: 1 -> 2"
            "Numeric: 2 -> 3"
            "Numeric: 3 -> 4"
            "Numeric: 2.0 -> 3.0"
        ],
        withoutArithmetic
    )

[<Fact>]
let ``literals that must stay constants are left alone`` () =
    numericOf
        [
            "[<Literal>]"
            "let Size = 5"
            "[<System.Obsolete(\"old\", true)>]"
            "type E ="
            "    | A = 1"
            "    | B = 2"
            "let pattern (n: int) = match n with | 0 -> \"zero\" | 1 -> \"one\" | _ -> \"many\""
            "let quoted = <@ 1 + 41 @>"
            "let inArray : int[] = Array.zeroCreate Size"
        ]
    |> fun actual -> Assert.Empty actual

// ---------------------------------------------------------------- Empty (M6 D1)

/// The Empty mutants of `lines`, analysed with every mutator on, as Empty works beside the others.
let private emptyOf lines =
    analyzeAll (source lines)
    |> mutants
    |> List.filter (fun m -> m.StartsWith("Empty:", System.StringComparison.Ordinal))

[<Fact>]
let ``string x becomes the empty string`` () =
    emptyOf
        [
            "let plain (n: int) = string n"
            "let operand (c: char) = \"c\" + string c"
            "let parenthesised (n: int) = string (n + 1)"
            "let ofRecord (r: {| A: int |}) = string r"
        ]
    |> fun actual ->
        Assert.Equal<string list>(
            [
                "Empty: string n -> \"\""
                "Empty: string c -> \"\""
                "Empty: string (n + 1) -> \"\""
                "Empty: string r -> \"\""
            ],
            actual
        )

[<Fact>]
let ``string passed as a value, or a user's own string, is left alone`` () =
    Assert.Empty(
        emptyOf
            [
                "let piped (n: int) = n |> string"
                "let mapped (xs: int list) = List.map string xs"
            ]
    )

    let analysis =
        analyzeAll (source [ "let string (x: int) = \"s\""; "let mine (n: int) = string n" ])

    Assert.DoesNotContain(mutants analysis, fun m -> m.StartsWith("Empty:", System.StringComparison.Ordinal))
    Assert.Contains(UnconfirmedStringFunction, refusals analysis)

[<Fact>]
let ``a name returned from a match arm or branch becomes the empty value of its type`` () =
    emptyOf
        [
            "let rec list acc xs = match xs with | [] -> acc | h :: t -> list (h :: acc) t"
            "let array (xs: int[]) (ys: int[]) = if xs.Length > ys.Length then xs else ys"
            "let sequence (xs: seq<int>) = match Seq.isEmpty xs with | true -> xs | false -> Seq.tail xs"
            "let text (s: string) = function | 0 -> s | _ -> \"\""
            "let strings (s: string) = match s with | \"\" -> [||] | _ -> let words = s.Split ' ' in words"
            "let generic (xs: 'a list) = if List.isEmpty xs then [] else xs"
            "let handler (xs: int list) = try List.head xs |> ignore; [] with _ -> xs"
            "let parenthesised (xs: int list) = if xs.IsEmpty then [] else (xs)"
            "let sequential (xs: int list) = if xs.IsEmpty then [] else printfn \"x\"; xs"
            "let nested (n: int) (xs: int list) = if n > 0 then (if n > 1 then xs else []) elif n = 0 then xs else []"
            "type Alias = int list"
            "let abbreviated (xs: Alias) = if xs.IsEmpty then [] else xs"
            "let shared = [ 1 ]"
            "let mutable counter : int list = []"
            "let moduleLevel (b: bool) = if b then shared elif b then counter else []"
            "type C(xs: int list) ="
            "    let items = List.rev xs"
            "    member _.A(b: bool) = if b then items else []"
            "    member _.B(b: bool) = if b then xs else []"
        ]
    |> fun actual ->
        Assert.Equal<string list>(
            [
                "Empty: acc -> []"
                "Empty: xs -> [||]"
                "Empty: ys -> [||]"
                "Empty: xs -> Seq.empty"
                "Empty: s -> \"\""
                "Empty: words -> [||]"
                "Empty: xs -> []"
                "Empty: xs -> []"
                "Empty: xs -> []"
                "Empty: xs -> []"
                "Empty: xs -> []"
                "Empty: xs -> []"
                "Empty: xs -> []"
                "Empty: shared -> []"
                "Empty: counter -> []"
                "Empty: items -> []"
                "Empty: xs -> []"
            ],
            actual
        )

[<Fact>]
let ``Empty leaves other names, positions and values alone`` () =
    emptyOf
        [
            // Other types: numbers, options, other collections, a two-dimensional array, functions, generic values.
            "let number (n: int) (m: int) = if n > m then n else m"
            "let option (o: int option) = match o with | Some _ -> o | None -> None"
            "let other (r: ResizeArray<int>) (s: Set<int>) (m: Map<int, int>) (a: int[,]) ="
            "    if r.Count > 0 then (r, s, m, a) else (r, s, m, a)"
            "let fn (f: int -> int list) = if true then f else f"
            "let anything (x: 'a) (y: 'a) = if true then x else y"
            // Not a branch's result: a body, an if without else, a guard, an argument, a tuple, a pipeline.
            "let body (xs: int list) = xs"
            "let noElse (xs: int list) = if xs.IsEmpty then printfn \"%A\" xs"
            "let guard (xs: int list) (ok: bool) = match xs with | _ when ok -> 1 | _ -> 0"
            "let argument (xs: int list) = if xs.IsEmpty then 0 else List.length xs"
            "let piped (xs: int list) = if xs.IsEmpty then [] else xs |> List.rev"
            // Already empty, or a literal: no Empty mutant.
            "let empties () = if true then [] else [||] |> List.ofArray"
            "let literal (n: int) = match n with | 0 -> \"zero\" | _ -> \"\""
            "let quoted = <@ fun (xs: int list) -> if xs.IsEmpty then [] else xs @>"
        ]
    |> fun actual -> Assert.Empty actual

[<Fact>]
let ``in an interpolated string's hole, the empty string is System.String.Empty`` () =
    emptyOf
        [
            "let text (n: int) = $\"n: {string n}\""
            "let pick (a: string) (b: string) = $\"{if a < b then a else b}\""
        ]
    |> fun actual ->
        Assert.Equal<string list>(
            [
                "Empty: string n -> System.String.Empty"
                "Empty: a -> System.String.Empty"
                "Empty: b -> System.String.Empty"
            ],
            actual
        )

[<Fact>]
let ``a compiler-generated value at a name's range doesn't give the name its type`` () =
    // FSharpx.Collections' BKTree: the typed tree has a list-typed value at `id`'s range, which made `id` `[]`.
    emptyOf
        [
            "let cons (x: int) (xs: int list) = x :: xs"
            "let pick (d: int) (n: int) (b: int) (xs: int list) = xs |> if d <= n then cons b else id"
        ]
    |> fun actual -> Assert.Empty actual

[<Fact>]
let ``with Empty off, its sites aren't placed`` () =
    let analysis =
        analyzeWith
            { Sites.defaultOptions with
                Mutators = Mutators.names |> Set.remove "Empty"
            }
            (source
                [
                    "let text (n: int) = string n"
                    "let pick (a: string) (b: string) = if a < b then a else b"
                ])

    Assert.DoesNotContain(mutants analysis, fun m -> m.StartsWith("Empty:", System.StringComparison.Ordinal))
    Assert.Empty(refusals analysis)

// ---------------------------------------------------------------- List (M6 D1)

/// The List mutants of `lines`, analysed with every mutator on.
let private listOf lines =
    analyzeAll (source lines)
    |> mutants
    |> List.filter (fun m -> m.StartsWith("List:", System.StringComparison.Ordinal))

[<Fact>]
let ``an append becomes either operand, and h :: t becomes t`` () =
    listOf
        [
            "let joined (a: int list) (b: int list) = a @ b"
            "let chained (s: int list) (x: int) (l: int list) = s @ [ x ] @ l"
            "let consed (h: string) (t: string list) = h :: t"
            "let rec go acc rest = match rest with | [] -> acc | h :: t -> go (h :: acc) t"
            "let both (t: int list) = 1 :: 2 :: t"
            "let generic (a: 'a list) (b: 'a list) = a @ b"
        ]
    |> fun actual ->
        Assert.Equal<string list>(
            [
                "List: a @ b -> a"
                "List: a @ b -> b"
                "List: s @ [ x ] @ l -> s"
                "List: s @ [ x ] @ l -> [ x ] @ l"
                "List: [ x ] @ l -> [ x ]"
                "List: [ x ] @ l -> l"
                "List: h :: t -> t"
                "List: h :: acc -> acc"
                "List: 1 :: 2 :: t -> 2 :: t"
                "List: 2 :: t -> t"
                "List: a @ b -> a"
                "List: a @ b -> b"
            ],
            actual
        )

[<Fact>]
let ``List leaves patterns, a user's own append operator, a multi-line cons and list literals alone`` () =
    let analysis =
        analyzeAll (
            source
                [
                    "let first (xs: int list) = match xs with | h :: _ -> h | [] -> 0"
                    "module Mine ="
                    "    let (@) (a: int) (b: int) = a + b"
                    "    let mine () = 1 @ 2"
                    "let multi (h: int) (t: int list) ="
                    "    h"
                    "    :: t"
                    "let literal () = [ 1; 2 ] |> List.length"
                ]
        )

    Assert.DoesNotContain(mutants analysis, fun m -> m.StartsWith("List:", System.StringComparison.Ordinal))
    Assert.Contains(ForeignOperator "Sample.Mine", refusals analysis)

[<Fact>]
let ``with List off, its sites aren't placed`` () =
    let analysis =
        analyzeWith
            { Sites.defaultOptions with
                Mutators = Mutators.names |> Set.remove "List"
            }
            (source
                [
                    "let f (a: int list) (b: int list) = a @ b"
                    "let g (h: int) (t: int list) = h :: t"
                ])

    Assert.DoesNotContain(mutants analysis, fun m -> m.StartsWith("List:", System.StringComparison.Ordinal))
    Assert.Empty(refusals analysis)

// ---------------------------------------------------------------- Format (M6 D1)

/// The Format mutants of `lines`, analysed with every mutator on.
let private formatOf lines =
    analyzeAll (source lines)
    |> mutants
    |> List.filter (fun m -> m.StartsWith("Format:", System.StringComparison.Ordinal))

[<Fact>]
let ``a format string keeps its placeholders in order and loses its text`` () =
    formatOf
        [
            "let one (x: int) = sprintf \"one: %d\" x"
            "let two (x: int) (y: int) = sprintf \"two: %d,%d\" x y"
            "let failing (s: string) : int = failwithf \"bad: %s\" s"
            "let printed () = printfn \"done\""
            "let flagged (f: float) = sprintf \"[%-8.2f] %%\" f"
            "let star (w: int) (x: int) = sprintf \"<%*d>\" w x"
            "let verbatim (x: int) = sprintf @\"v %d\" x"
            "let triple (x: int) = sprintf \"\"\"t %A\"\"\" x"
        ]
    |> fun actual ->
        Assert.Equal<string list>(
            [
                "Format: \"one: %d\" -> \"%d\""
                "Format: \"two: %d,%d\" -> \"%d%d\""
                "Format: \"bad: %s\" -> \"%s\""
                "Format: \"done\" -> \"\""
                "Format: \"[%-8.2f] %%\" -> \"%-8.2f\""
                "Format: \"<%*d>\" -> \"%*d\""
                "Format: @\"v %d\" -> \"%d\""
                "Format: \"\"\"t %A\"\"\" -> \"%A\""
            ],
            actual
        )

[<Fact>]
let ``an interpolated string keeps its holes as written and loses its text`` () =
    formatOf
        [
            "let x = 1"
            "let y = 2.0"
            "let f (s: string) = s"
            "let a = $\"one: {x}!\""
            "let b = $\"%d{x} items\""
            "let c = $\"\"\"a {f \"b\"} c\"\"\""
            "let d = $$\"\"\"x {{y}} z\"\"\""
            "let e = $\"{x,5} and {y:N2}\""
            "let g = $\"hello\""
        ]
    |> fun actual ->
        Assert.Equal<string list>(
            [
                "Format: $\"one: {x}!\" -> $\"{x}\""
                "Format: $\"%d{x} items\" -> $\"%d{x}\""
                "Format: $\"\"\"a {f \"b\"} c\"\"\" -> $\"\"\"{f \"b\"}\"\"\""
                "Format: $$\"\"\"x {{y}} z\"\"\" -> $$\"\"\"{{y}}\"\"\""
                "Format: $\"{x,5} and {y:N2}\" -> $\"{x,5}{y:N2}\""
                "Format: $\"hello\" -> $\"\""
            ],
            actual
        )

[<Fact>]
let ``an interpolated string's delimiters, escaped quotes and escaped percents stay text`` () =
    formatOf
        [
            "let x = 1"
            "let quoted = $\"\\\"{x}\\\"\""
            "let verbatim = $@\"a \"\"{x}\"\" b\""
            "let percent = $\"100%%d{x}\""
            "let typed = $\"%%%d{x}\""
            "let extended = $$\"\"\"%%d{{x}} z\"\"\""
            "let blank = ($\"\", $\"\"\"\"\"\", $@\"\")"
        ]
    |> fun actual ->
        Assert.Equal<string list>(
            [
                "Format: $\"\\\"{x}\\\"\" -> $\"{x}\""
                "Format: $@\"a \"\"{x}\"\" b\" -> $@\"{x}\""
                "Format: $\"100%%d{x}\" -> $\"{x}\""
                "Format: $\"%%%d{x}\" -> $\"%d{x}\""
                "Format: $$\"\"\"%%d{{x}} z\"\"\" -> $$\"\"\"{{x}}\"\"\""
            ],
            actual
        )

[<Fact>]
let ``Format leaves placeholders alone, other strings to String, and quotations, literals and multi-line strings alone``
    ()
    =
    let analysis =
        analyzeAll (
            source
                [
                    "let only (x: int) = (sprintf \"%d\" x, $\"{x}\", sprintf \"\")"
                    "let dotnet (x: int) = System.String.Format(\"a {0}\", x)"
                    "let quoted = <@ sprintf \"q %d\" 1 @>"
                    "[<Literal>]"
                    "let Text = \"lit %d\""
                    "let multi (x: int) = $\"\"\"a {x}"
                    "b\"\"\""
                ]
        )

    Assert.DoesNotContain(mutants analysis, fun m -> m.StartsWith("Format:", System.StringComparison.Ordinal))
    Assert.Contains("String: \"a {0}\" -> \"\"", mutants analysis)

[<Fact>]
let ``with Format off, a format string gets no site, and String still refuses it`` () =
    let analysis =
        analyzeWith
            { Sites.defaultOptions with
                Mutators = Mutators.names |> Set.remove "Format"
            }
            (source
                [
                    "let one (x: int) = sprintf \"one: %d\" x"
                    "let two (x: int) = $\"two: {x}\""
                ])

    Assert.Empty(mutants analysis)
    Assert.Equal<RefusalReason list>([ InFormatString ], refusals analysis)

// ---------------------------------------------------------------- Operators as values (M6 D1)

let private operatorMutators =
    set [ "Arithmetic"; "Bitwise"; "Comparison"; "Equality" ]

/// The operator mutants of an analysis.
let private operatorMutants (analysis: FileAnalysis) =
    [
        for site in analysis.Sites do
            for m in site.Mutants do
                if operatorMutators.Contains m.Mutator then
                    $"{m.Mutator}: {m.Original} -> {m.Replacement} at {m.Start.Line}:{m.Start.Column}"
    ]

[<Fact>]
let ``an operator passed as a value gets its operator's mutants, applied or not`` () =
    let analysis =
        analyzeAll (
            source
                [
                    "let sum (xs: int list) = List.fold (+) 0 xs"
                    "let spaced (xs: int list) = List.fold ( - ) 0 xs"
                    "let product (xs: int list) = List.fold ( * ) 1 xs"
                    "let tight (xs: int list) = List.fold ( *) 1 xs"
                    "let quotient (xs: int list) = (List.reduce (/) xs, List.reduce (%) xs)"
                    "let bits (xs: int list) = (List.reduce (&&&) xs, List.reduce (|||) xs, List.reduce (^^^) xs)"
                    "let shifts (a: int) = ((<<<) a 1, (>>>) a 1)"
                    "let positive (xs: int list) = List.filter ((<) 0) xs"
                    "let compared (a: int) (b: int) = ((<=) a b, (>) a b, (>=) a b)"
                    "let threes (xs: int list) = (List.filter ((=) 3) xs, List.filter ((<>) 3) xs)"
                    "let prefix (a: int) (b: int) = (+) a b"
                    "let partial = (+) 1"
                    "let piped (x: int) = x |> (-) 10"
                    "let chosen c = if c then (+) else (-)"
                ]
        )

    Assert.Equal<string list>(
        [
            "Arithmetic: + -> - at 3:37"
            "Arithmetic: - -> + at 4:41"
            "Arithmetic: * -> / at 5:42"
            "Arithmetic: * -> / at 6:40"
            "Arithmetic: / -> * at 7:45"
            "Arithmetic: % -> * at 7:65"
            "Bitwise: &&& -> ||| at 8:41"
            "Bitwise: ||| -> &&& at 8:63"
            "Bitwise: ^^^ -> &&& at 8:85"
            "Bitwise: <<< -> >>> at 9:25"
            "Bitwise: >>> -> <<< at 9:36"
            "Comparison: < -> <= at 10:45"
            "Comparison: < -> >= at 10:45"
            "Comparison: <= -> < at 11:36"
            "Comparison: <= -> > at 11:36"
            "Comparison: > -> >= at 11:46"
            "Comparison: > -> <= at 11:46"
            "Comparison: >= -> > at 11:55"
            "Comparison: >= -> < at 11:55"
            "Equality: = -> <> at 12:44"
            "Equality: <> -> = at 12:68"
            "Arithmetic: + -> - at 13:33"
            "Arithmetic: + -> - at 14:16"
            "Arithmetic: - -> + at 15:28"
            "Arithmetic: + -> - at 16:27"
            "Arithmetic: - -> + at 16:36"
        ],
        operatorMutants analysis
    )

    // Each site is the operator alone, inside its parentheses, as an infix operator's site is.
    Assert.All(
        analysis.Sites |> List.filter (fun s -> s.Kind.IsOperator),
        fun s -> Assert.Equal(s.Mutants.Head.Original.Length, s.End - s.Start)
    )

    Assert.Empty(refusals analysis)

[<Fact>]
let ``an operator passed as a value keeps the infix filters: operand types, units, generic operands`` () =
    let analysis =
        analyzeAll (
            source
                [
                    "[<Measure>] type m"
                    "type Money ="
                    "    { Cents: int64 }"
                    "    static member (+)(a: Money, b: Money) = { Cents = 1L }"
                    "    static member Zero = { Cents = 0L }"
                    "let money (xs: Money list) = List.fold (+) Money.Zero xs"
                    "let text (xs: string list) = List.reduce (+) xs"
                    "let lengths (xs: float<m> list) (ys: float<m> list) = (List.reduce (+) xs, List.map2 ( * ) xs ys)"
                    "let inline sumAll xs = List.fold (+) LanguagePrimitives.GenericZero xs"
                    "let atLeast a b = (>=) a b"
                ]
        )

    Assert.Equal<string list>(
        [
            "Arithmetic: + -> - at 10:69"
            "Arithmetic: + -> - at 11:35"
            "Comparison: >= -> > at 12:20"
            "Comparison: >= -> < at 12:20"
        ],
        operatorMutants analysis
    )

    Assert.Equal<RefusalReason list>(
        [ OperandType("+", "-"); OperandType("+", "-"); OperandType("*", "/") ],
        refusals analysis
    )

    let generic =
        analysis.Sites
        |> List.filter (fun s -> s.Kind.IsOperator)
        |> List.map (fun s -> s.Mutants.Head.Start.Line, s.Generic, s.InlineFunction)

    Assert.Equal<(int * bool * string option) list>(
        [ 10, false, None; 11, true, Some "sumAll"; 12, true, None ],
        generic
    )

[<Fact>]
let ``an operator passed as a value under open Checked calls the checked operators`` () =
    let analysis =
        analyzeAll (
            source
                [
                    "module Safe ="
                    "    open Checked"
                    "    let total (xs: int list) = List.fold (+) 0 xs"
                    "    let ratio (xs: int list) = List.reduce (/) xs"
                    "let total (xs: int list) = List.fold (+) 0 xs"
                ]
        )

    Assert.Equal<SiteKind list>(
        [ Operator("+", true); Operator("/", true); Operator("+", false) ],
        analysis.Sites |> List.map _.Kind |> List.filter _.IsOperator
    )

[<Fact>]
let ``a user's own operator passed as a value is refused, as its infix use is`` () =
    let analysis =
        analyzeAll (
            source
                [
                    "module Mine ="
                    "    let (+) (a: int) (b: int) = a * b"
                    "    let sum (xs: int list) = List.fold (+) 0 xs"
                    "let local (xs: int list) ="
                    "    let (-) (a: int) (b: int) = a / b"
                    "    List.reduce (-) xs"
                ]
        )

    Assert.Equal<string list>([ "Arithmetic: * -> / at 4:35"; "Arithmetic: / -> * at 7:35" ], operatorMutants analysis)

    Assert.Equal<RefusalReason list>([ ForeignOperator "Sample.Mine"; NoOperatorCall ], refusals analysis)

[<Fact>]
let ``operators outside the table, by name, qualified, defined or quoted are left alone`` () =
    let analysis =
        analyzeAll (
            source
                [
                    "let named = op_Addition 1 2"
                    "let qualified (xs: int list) = List.fold Operators.(+) 0 xs"
                    "let all (xs: bool list) = List.fold (&&) true xs"
                    "let negated = List.map (~-) [ 1 ]"
                    "let joined = List.reduce (@) [ [ 1 ] ]"
                    "let consed = List.fold (fun acc x -> x :: acc) [] [ 1 ]"
                    "let inline ( +. ) (a: float) (b: float) = a"
                    "type V ="
                    "    { X: int }"
                    "    static member (-)(a: V, b: V) = a"
                    "let quoted = <@ List.fold (+) 0 [ 1 ] @>"
                ]
        )

    Assert.Empty(operatorMutants analysis)
    Assert.Empty(refusals analysis)

[<Fact>]
let ``an operator value is switched off with its operator's mutator, and off for PoC 2 parity`` () =
    let lines =
        [
            "let sum (xs: int list) = List.fold (+) 0 xs"
            "let positive (xs: int list) = List.filter ((<) 0) xs"
            "let text (xs: string list) = List.reduce (+) xs"
        ]

    let withoutArithmetic =
        analyzeWith
            { Sites.defaultOptions with
                Mutators = Mutators.names |> Set.remove "Arithmetic"
            }
            (source lines)

    Assert.Equal<string list>(
        [ "Comparison: < -> <= at 4:45"; "Comparison: < -> >= at 4:45" ],
        operatorMutants withoutArithmetic
    )

    Assert.Empty(refusals withoutArithmetic)

    let classic = analyze (source lines)
    Assert.Empty(operatorMutants classic)
    Assert.Empty(refusals classic)

[<Fact>]
let ``a literal operand of an operator passed as a value is left to the operator, as an infix operand is`` () =
    let lines =
        [
            "let positive (xs: int list) = List.filter ((<) 0) xs"
            "let next (n: int) = (+) n 1"
            "let fromTen = (-) 10"
            "let threes (xs: int list) = List.filter ((=) 3) xs"
            "let sum (xs: int list) = List.fold (+) 0 xs"
            "let text (xs: string list) = List.map ((+) \"a\") xs"
            "let scaled (xs: float list) = List.map (( * ) 2.0) xs"
        ]

    let numeric options =
        analyzeWith options (source lines)
        |> mutants
        |> List.filter (fun m -> m.StartsWith("Numeric:", System.StringComparison.Ordinal))

    // `= 3` is Equality's, which Numeric doesn't defer to; fold's `0` isn't an operand.
    Assert.Equal<string list>([ "Numeric: 3 -> 4"; "Numeric: 0 -> 1" ], numeric Sites.defaultOptions)

    // With the operator's mutator off, or operators as values off, the literal is Numeric's again.
    Assert.Equal<string list>(
        [
            "Numeric: 1 -> 2"
            "Numeric: 10 -> 11"
            "Numeric: 3 -> 4"
            "Numeric: 0 -> 1"
            "Numeric: 2.0 -> 3.0"
        ],
        numeric
            { Sites.defaultOptions with
                Mutators = Mutators.names |> Set.remove "Arithmetic"
            }
    )

    Assert.Equal<string list>(
        [
            "Numeric: 0 -> 1"
            "Numeric: 1 -> 2"
            "Numeric: 10 -> 11"
            "Numeric: 3 -> 4"
            "Numeric: 0 -> 1"
            "Numeric: 2.0 -> 3.0"
        ],
        numeric
            { Sites.defaultOptions with
                OperatorValues = false
            }
    )

// ---------------------------------------------------------------- StringMethod (M6 D1)

/// The StringMethod mutants of `lines`, analysed with every mutator on.
let private stringMethodsOf lines =
    analyzeAll (source ("open System" :: lines))
    |> mutants
    |> List.filter (fun m -> m.StartsWith("StringMethod:", System.StringComparison.Ordinal))

[<Fact>]
let ``a String method is swapped as Stryker.NET swaps it, and a case or trim call is removed`` () =
    stringMethodsOf
        [
            "let upper (s: string) = s.ToUpperInvariant()"
            "let lower (s: string) = s.ToLower(Globalization.CultureInfo.InvariantCulture)"
            "let trimmed (s: string) = s.Trim()"
            "let start (s: string) = s.TrimStart('x', 'y')"
            "let ending (s: string) = s.TrimEnd()"
            "let prefix (s: string) = s.StartsWith \"a\""
            "let suffix (s: string) = s.EndsWith(\"a\", StringComparison.Ordinal)"
            "let padded (s: string) = s.PadLeft(3, 'x')"
            "let right (s: string) = s.PadRight 3"
            "let first (s: string) = s.IndexOf(\"ab\")"
            "let last (s: string) = s.LastIndexOf('a')"
        ]
    |> fun actual ->
        Assert.Equal<string list>(
            [
                "StringMethod: s.ToUpperInvariant() -> s.ToLowerInvariant()"
                "StringMethod: s.ToUpperInvariant() -> s"
                "StringMethod: s.ToLower(Globalization.CultureInfo.InvariantCulture) -> s.ToUpper(Globalization.CultureInfo.InvariantCulture)"
                "StringMethod: s.ToLower(Globalization.CultureInfo.InvariantCulture) -> s"
                "StringMethod: s.Trim() -> s"
                "StringMethod: s.TrimStart('x', 'y') -> s.TrimEnd('x', 'y')"
                "StringMethod: s.TrimStart('x', 'y') -> s"
                "StringMethod: s.TrimEnd() -> s.TrimStart()"
                "StringMethod: s.TrimEnd() -> s"
                "StringMethod: s.StartsWith \"a\" -> s.EndsWith \"a\""
                "StringMethod: s.EndsWith(\"a\", StringComparison.Ordinal) -> s.StartsWith(\"a\", StringComparison.Ordinal)"
                "StringMethod: StringComparison.Ordinal -> StringComparison.OrdinalIgnoreCase"
                "StringMethod: s.PadLeft(3, 'x') -> s.PadRight(3, 'x')"
                "StringMethod: s.PadRight 3 -> s.PadLeft 3"
                "StringMethod: s.IndexOf(\"ab\") -> s.LastIndexOf(\"ab\")"
                "StringMethod: s.LastIndexOf('a') -> s.IndexOf('a')"
            ],
            actual
        )

[<Fact>]
let ``each call of a chain gets its own mutants, with the receiver as written`` () =
    stringMethodsOf
        [
            "let shout (s: string) = s.Trim().ToUpper()"
            "let joined (xs: string list) = String.Join(\" \", xs).ToLowerInvariant()"
            "let both (a: string) (b: string) = (a + b).Trim()"
            "type Name = { Value: string }"
            "let key (n: Name) = n.Value.ToUpperInvariant().GetHashCode()"
        ]
    |> fun actual ->
        Assert.Equal<string list>(
            [
                "StringMethod: s.Trim().ToUpper() -> s.Trim().ToLower()"
                "StringMethod: s.Trim().ToUpper() -> s.Trim()"
                "StringMethod: s.Trim() -> s"
                "StringMethod: String.Join(\" \", xs).ToLowerInvariant() -> String.Join(\" \", xs).ToUpperInvariant()"
                "StringMethod: String.Join(\" \", xs).ToLowerInvariant() -> String.Join(\" \", xs)"
                "StringMethod: (a + b).Trim() -> (a + b)"
                "StringMethod: n.Value.ToUpperInvariant() -> n.Value.ToLowerInvariant()"
                "StringMethod: n.Value.ToUpperInvariant() -> n.Value"
            ],
            actual
        )

[<Fact>]
let ``an enum value passed to a String method is swapped in place, static or instance, one flag of ||| too`` () =
    stringMethodsOf
        [
            "let same (a: string) (b: string) = String.Equals(a, b, System.StringComparison.OrdinalIgnoreCase)"
            "let exact (a: string) = a.Equals(\"x\", StringComparison.Ordinal)"
            "let culture (a: string) (b: string) = String.Compare(a, b, StringComparison.CurrentCultureIgnoreCase)"
            "let current (a: string) = a.Contains(\"x\", StringComparison.CurrentCulture)"
            "let invariant (a: string) = a.Replace(\"x\", \"y\", StringComparison.InvariantCultureIgnoreCase)"
            "let cased (a: string) = a.Contains(\"x\", StringComparison.InvariantCulture)"
            "let words (s: string) = s.Split(' ', StringSplitOptions.RemoveEmptyEntries)"
            "let all (s: string) = s.Split([| ',' |], StringSplitOptions.None)"
            "let flags (s: string) = s.Split(',', StringSplitOptions.TrimEntries ||| StringSplitOptions.RemoveEmptyEntries)"
        ]
    |> fun actual ->
        Assert.Equal<string list>(
            [
                "StringMethod: System.StringComparison.OrdinalIgnoreCase -> System.StringComparison.Ordinal"
                "StringMethod: StringComparison.Ordinal -> StringComparison.OrdinalIgnoreCase"
                "StringMethod: StringComparison.CurrentCultureIgnoreCase -> StringComparison.CurrentCulture"
                "StringMethod: StringComparison.CurrentCulture -> StringComparison.CurrentCultureIgnoreCase"
                "StringMethod: StringComparison.InvariantCultureIgnoreCase -> StringComparison.InvariantCulture"
                "StringMethod: StringComparison.InvariantCulture -> StringComparison.InvariantCultureIgnoreCase"
                "StringMethod: StringSplitOptions.RemoveEmptyEntries -> StringSplitOptions.None"
                "StringMethod: StringSplitOptions.None -> StringSplitOptions.RemoveEmptyEntries"
                "StringMethod: StringSplitOptions.RemoveEmptyEntries -> StringSplitOptions.None"
            ],
            actual
        )

[<Fact>]
let ``StringMethod leaves other types' methods, other methods, methods as values and other enum uses alone`` () =
    let analysis =
        analyzeAll (
            source
                [
                    "open System"
                    "type Shouter() ="
                    "    member _.ToUpper() = \"A\""
                    "    member _.Trim(s: string) = s"
                    "let own (x: Shouter) = (x.ToUpper(), x.Trim \"a\")"
                    "let builder (b: Text.StringBuilder) = b.Insert(0, 'x')"
                    "let others (s: string) = (s.Contains \"a\", s.Substring 1, s.Replace(\"a\", \"b\"), s.Length)"
                    "let static' (s: string) = String.IsNullOrEmpty s"
                    "let unapplied (s: string) = List.map (s.StartsWith: string -> bool) [ \"a\" ]"
                    "let lambda (xs: string list) = xs |> List.map _.Trim()"
                    "let multiLine (s: string) ="
                    "    s"
                    "        .Trim()"
                    "let comparison = StringComparison.Ordinal"
                    "let notString (s: string) = StringComparer.FromComparison(StringComparison.OrdinalIgnoreCase).Equals(s, \"a\")"
                    "let viaValue (s: string) = s.Contains(\"a\", comparison)"
                    "let otherOption (s: string) = s.Split(',', StringSplitOptions.TrimEntries)"
                    "let quoted = <@ fun (s: string) -> s.ToUpper() @>"
                ]
        )

    Assert.DoesNotContain(mutants analysis, fun m -> m.StartsWith("StringMethod:", System.StringComparison.Ordinal))

[<Fact>]
let ``a swap is refused where the replacement has no overload with the same parameter types`` () =
    let analysis =
        analyzeAll (
            source
                [
                    "open System"
                    "let first (s: string) = s.IndexOf('a', StringComparison.Ordinal)"
                ]
        )

    // `LastIndexOf(char, StringComparison)` doesn't exist; the enum argument keeps its own mutant.
    assertRefused (NoMatchingOverload("IndexOf", "LastIndexOf")) analysis

    Assert.Equal<string list>(
        [
            "StringMethod: StringComparison.Ordinal -> StringComparison.OrdinalIgnoreCase"
        ],
        mutants analysis
        |> List.filter (fun m -> m.StartsWith("StringMethod:", System.StringComparison.Ordinal))
    )

[<Fact>]
let ``with StringMethod off, String's methods and enum arguments get no site`` () =
    let analysis =
        analyzeWith
            { Sites.defaultOptions with
                Mutators = Mutators.names |> Set.remove "StringMethod"
            }
            (source
                [
                    "open System"
                    "let f (s: string) = s.Trim().StartsWith(s, StringComparison.OrdinalIgnoreCase)"
                ])

    Assert.Empty(mutants analysis)

// ---------------------------------------------------------------- raise

[<Fact>]
let ``no site inside a raise whose value is used, where F# mis-compiles a branch`` () =
    let analysis =
        analyzeAll (
            source
                [
                    "let inCe (t: System.Threading.Tasks.Task<int>) ="
                    "    async {"
                    "        try"
                    "            return! Async.AwaitTask t"
                    "        with :? System.AggregateException as e when e.InnerExceptions.Count = 1 ->"
                    "            return raise e.InnerExceptions[0]"
                    "    }"
                    "let argument () : int = id (raise (System.Exception \"argument\"))"
                    "let piped () : int option = Some(System.Exception \"piped\" |> raise)"
                    "let element () : int * int = (1, raise <| System.Exception \"element\")"
                    "let qualified () : int = id (Operators.raise (System.Exception \"qualified\"))"
                    "let typed () : int = id (raise<int> (System.Exception \"typed\"))"
                    "let inLet () : int * int = (1, (let x : int = raise (System.Exception \"inLet\") in x))"
                    "let bound (c: bool) = for i in 0 .. (if c then 2 else raise (System.Exception \"bound\")) do ignore i"
                ]
        )

    // Outside the raises, sites stay: the guard's `=` and `1`, `Some` (whose switch is outside the raise), the tuples'
    // `1`s, and the loop's range bound, condition and `2`.
    Assert.Equal<string list>(
        [
            "Equality: = -> <>"
            "Numeric: 1 -> 2"
            "Option: Some(System.Exception \"piped\" |> raise) -> None"
            "Numeric: 1 -> 2"
            "Numeric: 1 -> 2"
            "Numeric: 0 -> 1"
            "Conditional: c -> not (c)"
            "Numeric: 2 -> 3"
        ],
        mutants analysis
    )

    Assert.Equal(8, refusals analysis |> List.filter ((=) InUsedRaise) |> List.length)

[<Fact>]
let ``a raise that is a statement or a function's result keeps its sites`` () =
    let analysis =
        analyzeAll (
            source
                [
                    "let result () : int = raise (System.Exception \"result\")"
                    "let arm (n: int) = match n with | 0 -> raise (System.ArgumentException(\"arm\", \"n\")) | _ -> n"
                    "let statement (ok: bool) = if not ok then raise <| System.Exception \"statement\""
                    "let lambda () = fun () -> System.Exception \"lambda\" |> raise"
                    "let bound () : int = let e = System.Exception \"bound\" in raise e"
                    "let handler () : int = try 0 with _ -> raise (System.Exception \"handler\")"
                ]
        )

    Assert.Equal<string list>(
        [
            "String: \"result\" -> \"\""
            "String: \"arm\" -> \"\""
            "String: \"n\" -> \"\""
            "String: \"statement\" -> \"\""
            "String: \"lambda\" -> \"\""
            "String: \"bound\" -> \"\""
            "Numeric: 0 -> 1"
            "String: \"handler\" -> \"\""
        ],
        mutants analysis
    )

    Assert.DoesNotContain(InUsedRaise, refusals analysis)

[<Fact>]
let ``attribute arguments and enum values are never visited`` () =
    let analysis =
        sitesOf
            [
                "[<System.Obsolete(\"old\", true)>]"
                "let f () = 1"
                "type E ="
                "    | A = 1"
                "    | B = 2"
            ]

    assertMutants [] analysis
    Assert.Empty(refusals analysis)

[<Fact>]
let ``nothing inside a [<Literal>] or a quotation is mutated`` () =
    let analysis =
        sitesOf
            [
                "[<Literal>]"
                "let Name = \"abc\""
                "[<Literal>]"
                "let Size = 1 + 2"
                "let q = <@ 1 + 2 = 3 && true @>"
            ]

    assertMutants [] analysis
    Assert.Empty(refusals analysis)

// ---------------------------------------------------------------- Option and Result

[<Fact>]
let ``Some and None are swapped`` () =
    sitesOf [ "let a = Some 1"; "let b: int option = None" ]
    |> assertMutants [ "Option: Some 1 -> None"; "Option: None -> Some(Unchecked.defaultof<_>)" ]

[<Fact>]
let ``Ok and Error are swapped`` () =
    sitesOf
        [
            "let a: Result<int, string> = Ok 1"
            "let b: Result<int, string> = Error \"no\""
        ]
    |> assertMutants
        [
            "Result: Ok 1 -> Error(Unchecked.defaultof<_>)"
            "Result: Error \"no\" -> Ok(Unchecked.defaultof<_>)"
            "String: \"no\" -> \"\""
        ]

[<Fact>]
let ``a user's own case named Some is refused`` () =
    let analysis =
        sitesOf [ "type Maybe ="; "    | Some of int"; "    | Nothing"; "let m = Some 3" ]

    assertMutants [] analysis
    Assert.Equal<RefusalReason list>([ UnconfirmedUnionCase ], refusals analysis)

// ---------------------------------------------------------------- ModuleFunction

[<Fact>]
let ``module functions are swapped`` () =
    let analysis =
        sitesOf
            [
                "let a (xs: int list) = List.min xs"
                "let b (xs: int[]) = Array.filter (fun x -> x > 0) xs"
                "let c (o: int option) = Option.isSome o"
            ]

    assertMutants
        [
            "ModuleFunction: List.min -> List.max"
            "ModuleFunction: Array.filter -> (fun _ xs -> xs)"
            "Comparison: > -> >="
            "Comparison: > -> <="
            "ModuleFunction: Option.isSome -> Option.isNone"
        ]
        analysis

    Assert.Equal<SiteKind list>(
        [ ModuleFunction; ModuleFunction; Operator(">", false); ModuleFunction ],
        analysis.Sites |> List.map _.Kind
    )

[<Fact>]
let ``Seq functions go through the helper that matches their arity`` () =
    let analysis =
        sitesOf
            [
                "let a (xs: int list) = xs |> Seq.head"
                "let b (xs: int list) = xs |> Seq.take 2"
            ]

    assertMutants
        [
            "ModuleFunction: Seq.head -> Seq.last"
            "ModuleFunction: Seq.take -> Seq.skip"
        ]
        analysis

    Assert.Equal<SiteKind list>(
        [ SeqFunction "instarSeq1"; SeqFunction "instarSeq2" ],
        analysis.Sites |> List.map _.Kind
    )

// ---------------------------------------------------------------- Conditional

[<Fact>]
let ``conditions are negated unless another mutator covers them`` () =
    let analysis =
        sitesOf
            [
                "let a (ok: bool) = if ok then 1 else 2"
                "let b (x: int) = if x > 0 then 1 else 2"
                "let c (ok: bool) = if not ok then 1 else 2"
                "let d (ok: unit -> bool) = while ok () do ()"
                "let e (x: int) (even: int -> bool) ="
                "    match x with"
                "    | n when even n -> 1"
                "    | _ -> 2"
            ]

    assertMutants
        [
            "Conditional: ok -> not (ok)"
            "Comparison: > -> >="
            "Comparison: > -> <="
            "Conditional: ok () -> not (ok ())"
            "Conditional: even n -> not (even n)"
        ]
        analysis

[<Fact>]
let ``a condition that applies a comparison passed as a value is left to it, as an infix one is`` () =
    let lines =
        [
            "let a (x: int) = if (=) x 0 then 1 else 2"
            "let b (x: int) = match x with | n when (<) n 0 -> 1 | _ -> 2"
            "let c (i: int) = while (<>) i 10 do ()"
            "let d (p: bool) (q: bool) = if (&&) p q then 1 else 2"
        ]

    let conditional options =
        analyzeWith options (source lines)
        |> mutants
        |> List.filter (fun m -> m.StartsWith("Conditional:", System.StringComparison.Ordinal))

    // `(&&)` passed as a value gets no site, so its condition is still negated.
    Assert.Equal<string list>([ "Conditional: (&&) p q -> not ((&&) p q)" ], conditional Sites.defaultOptions)

    // Without operators as values, as PoC 2 had it, each condition is negated.
    Assert.Equal(4, (conditional classic).Length)

// ---------------------------------------------------------------- filters on the context

[<Fact>]
let ``nothing in a binding that uses resumable code is mutated`` () =
    let analysis =
        sitesOf
            [
                "open Microsoft.FSharp.Core.CompilerServices.StateMachineHelpers"
                "let f (a: int) = if __useResumableCode then a + 1 else a - 1"
                "let g (a: int) = a + 1"
            ]

    assertMutants [ "Arithmetic: + -> -" ] analysis
    Assert.Equal<RefusalReason list>([ ResumableCode ], refusals analysis)
    Assert.Equal({ Line = 4; Column = 5 }, analysis.Refusals.Head.At)

[<Fact>]
let ``a class's let functions get sites`` () =
    // The compiler marks them as generated. PoC 2 skipped every generated member, so they got none (M1 T4, fixed in
    // T11b): only the generated structural members are skipped now.
    let analysis =
        sitesOf
            [
                "type T(n: int) ="
                "    let f (i: int) = if i = 0 then \"zero\" else \"other\""
                "    member _.M = f n"
            ]

    assertMutants [ "Equality: = -> <>"; "String: \"zero\" -> \"\""; "String: \"other\" -> \"\"" ] analysis
    Assert.Empty(refusals analysis)

[<Fact>]
let ``a when guard in resumable code isn't negated`` () =
    let analysis =
        sitesOf
            [
                "open Microsoft.FSharp.Core.CompilerServices.StateMachineHelpers"
                "let f (a: int) (ok: int -> bool) ="
                "    if __useResumableCode then (match a with n when ok n -> 1 | _ -> 2) else 0"
            ]

    assertMutants [] analysis
    Assert.Equal<RefusalReason list>([ ResumableCode ], refusals analysis)

[<Fact>]
let ``a site in a local function inside an inline function carries the inline function's name`` () =
    // Generic keeps PoC 2's rule (innermost binding only) for parity; rollback maps through InlineFunction.
    let analysis =
        sitesOf
            [
                "let inline outer (x: int) ="
                "    let inner (y: int) = y + x"
                "    inner 1"
            ]

    let site = Assert.Single analysis.Sites
    Assert.False site.Generic
    Assert.Equal("inner", site.Enclosing)
    Assert.Equal(Some "outer", site.InlineFunction)

[<Fact>]
let ``open Checked counts only for code after it`` () =
    let analysis =
        sitesOf
            [
                "module M ="
                "    let f (a: int) (b: int) = a / b"
                "    open Microsoft.FSharp.Core.Operators.Checked"
                "    let g (a: int) (b: int) = a / b"
            ]

    Assert.Equal<SiteKind list>([ Operator("/", false); Operator("/", true) ], analysis.Sites |> List.map _.Kind)

[<Fact>]
let ``a user's own module named Checked isn't FSharp.Core's`` () =
    let analysis =
        sitesOf
            [
                "module MyLib ="
                "    module Checked ="
                "        let helper = 1"
                "open MyLib.Checked"
                "let f (a: int) (b: int) = a / b"
                "module Short ="
                "    open Checked"
                "    let g (a: int) (b: int) = a / b"
            ]

    Assert.Equal<SiteKind list>([ Operator("/", false); Operator("/", true) ], analysis.Sites |> List.map _.Kind)

[<Fact>]
let ``a #line directive doesn't move ranges: sites keep their real positions`` () =
    // Ranges index this file's text, so a remapped range would slice the wrong text or throw. The compiler service
    // keeps the real lines (it applies #line to the compiled output only), and this pins that.
    let analysis =
        sitesOf
            [
                "let a (x: int) = x + 1"
                "#line 100 \"Other.fsy\""
                "let b (x: int) = x - 1"
            ]

    assertMutants [ "Arithmetic: + -> -"; "Arithmetic: - -> +" ] analysis
    Assert.Equal({ Line = 5; Column = 20 }, analysis.Sites[1].Mutants.Head.Start)

[<Fact>]
let ``a disabled mutator places no sites and reports no refusals`` () =
    let options =
        { defaultOptions with
            Mutators = Mutators.classic |> Set.remove "String" |> Set.remove "Arithmetic"
        }

    let analysis =
        analyzeWith options (source [ "let s = sprintf \"%d\" (1 + 2)"; "let t = \"x\""; "let u = true" ])

    assertMutants [ "Boolean: true -> false" ] analysis
    Assert.Empty(refusals analysis)

[<Fact>]
let ``positions are 1-based with an exclusive end, as reports give them`` () =
    let analysis = sitesOf [ "let x = 1 + 2" ]
    let m = (Assert.Single analysis.Sites).Mutants.Head

    Assert.Equal({ Line = 3; Column = 11 }, m.Start)
    Assert.Equal({ Line = 3; Column = 12 }, m.End)
    Assert.Equal("+", m.Original)

[<Fact>]
let ``the node budget truncates a large declaration but never visits the generated structural members`` () =
    let options = { defaultOptions with NodeBudget = 5 }

    let analysis =
        analyzeWith
            options
            (source
                [
                    "type U ="
                    "    | A of int"
                    "    | B of string"
                    "let big (a: int) = a + a + a + a + a + a + a + a"
                ])

    // U's generated Equals, GetHashCode and CompareTo would exceed a budget of 5 nodes: only `big` is truncated.
    let truncated = Assert.Single analysis.Truncated
    Assert.StartsWith("big at (6,", truncated)
    // The innermost additions lost their typed facts, so they are refused rather than guessed.
    assertRefused NoOperatorCall analysis
    Assert.True(analysis.Sites.Length < 7)

[<Fact>]
let ``a class's let function is walked within the node budget like any declaration`` () =
    let options = { defaultOptions with NodeBudget = 5 }

    let analysis =
        analyzeWith
            options
            (source
                [
                    "type T(n: int) ="
                    "    let sum (a: int) = a + a + a + a + a + a + a + a"
                    "    member _.M = sum n"
                ])

    Assert.Contains(analysis.Truncated, fun t -> t.StartsWith "sum at")

// ---------------------------------------------------------------- dedupe

let private site kind start finish =
    {
        Kind = kind
        Start = start
        End = finish
        Mutants =
            [
                {
                    Mutator = "String"
                    Replacement = ""
                    Start = { Line = 1; Column = start + 1 }
                    End = { Line = 1; Column = finish + 1 }
                    Original = ""
                }
            ]
        Enclosing = ""
        Generic = false
        InlineFunction = None
        InstanceLazy = false
        Declaration = (1, 1)
    }

[<Fact>]
let ``dedupe keeps nested sites, outer first, and removes repeats and partial overlaps`` () =
    let outer = site Condition 0 20
    let inner = site StringLiteral 5 10
    let repeat = site StringLiteral 5 10
    let sameSpanOtherKind = site BooleanLiteral 5 10
    let partial = site ModuleFunction 15 25

    let kept, removed = dedupe [ inner; partial; outer; repeat; sameSpanOtherKind ]

    Assert.Equal<Site list>([ outer; inner; sameSpanOtherKind ], kept)
    Assert.Equal<Site list>([ partial; repeat ], removed |> List.sortBy _.Start |> List.rev)

// ---------------------------------------------------------------- Lazy values (M2 decision D2)

let private lazyFlags lines =
    (sitesOf lines).Sites
    |> List.map (fun s -> s.Mutants.Head.Original, s.InstanceLazy)

[<Fact>]
let ``a lazy held at module level or in a static let is once per process`` () =
    Assert.Equal<(string * bool) list>(
        [ "+", false; "-", false ],
        lazyFlags
            [
                "let table = lazy (1 + 2)"
                "type Parser() ="
                "    static let shared = lazy (3 - 4)"
                "    member _.Value = shared.Value"
            ]
    )

[<Fact>]
let ``a lazy in a function, a member, a lambda or an instance let is per call or per object`` () =
    Assert.Equal<(string * bool) list>(
        [ "+", true; "-", true; "*", true; "/", true; "%", true ],
        lazyFlags
            [
                "let make (x: int) = lazy (x + 1)"
                "type Holder(x: int) ="
                "    let cached = lazy (x - 1)"
                "    member _.Lazy = lazy (x * 2)"
                "    member val Auto = lazy (x / 2)"
                "let makers = [ fun (x: int) -> lazy (x % 2) ]"
            ]
    )

[<Fact>]
let ``code outside any lazy, or a function called from one, isn't marked`` () =
    Assert.Equal<(string * bool) list>(
        [ "+", false; "-", true ],
        lazyFlags [ "let compute (x: int) = x + 1"; "let make (x: int) = lazy (compute x - 1)" ]
    )

// ---------------------------------------------------------------- Declarations (changed-code scope, M2 decision D5)

[<Fact>]
let ``a site's declaration is its outermost binding, a member, or a module's do`` () =
    let analysis =
        sitesOf
            [
                "let outer (x: int) =" // line 3
                "    let inner y = y + 1" // 4
                "    inner x - 2" // 5
                "type T() =" // 6
                "    member _.M (a: int) =" // 7
                "        a * 3" // 8
                "    member val P = 4 / 2 with get" // 9
                "do printfn \"%d\" (5 % 2)" // 10
            ]

    Assert.Equal<(string * (int * int)) list>(
        [ "+", (3, 5); "-", (3, 5); "*", (7, 8); "/", (9, 9); "%", (10, 10) ],
        analysis.Sites |> List.map (fun s -> s.Mutants.Head.Original, s.Declaration)
    )
