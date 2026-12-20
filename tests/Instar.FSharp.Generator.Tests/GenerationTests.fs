module Instar.FSharp.Generator.Tests.GenerationTests

open System
open System.IO
open Xunit
open Instar.FSharp.Generator
open Instar.FSharp.Generator.Tests.Check

let private named (name: string) (sample: Sample) =
    { sample.Analysis with
        Path = Path.Combine(sample.Root, name + ".fsproj")
    }

[<Fact>]
let ``ids are contiguous, by project name, then file path, then site`` () =
    withProject
        [
            "Z.fs", "module Z\n\nlet z (a: int) = a < 1\n"
            "Y.fs", "module Y\n\nlet y (a: int) = a + 1\n"
        ]
        (fun b ->
            withProject [ "A.fs", "module A\n\nlet s = \"a\"\n" ] (fun a ->
                let generation =
                    Generation.generate b.Root (outDir b) 10 Set.empty [ named "B" b; named "A" a ]

                let ids =
                    generation.Sites |> List.map (fun s -> s.Project, Path.GetFileName s.File, s.Id)

                // B's files in path order: Y.fs before Z.fs, though Z.fs compiles first. The comparison has two mutants.
                Assert.Equal<(string * string * int) list>([ "A", "A.fs", 10; "B", "Y.fs", 11; "B", "Z.fs", 12 ], ids)
                Assert.Equal(14, generation.NextId)

                Assert.Equal<int list>(
                    [ 12; 13 ],
                    generation.Sites |> List.last |> Generation.mutants |> List.map fst
                )))

[<Fact>]
let ``a dropped site keeps its id but is rendered as the original code`` () =
    withProject [ "A.fs", "module A\n\nlet f (a: int) = a + 1\nlet g (a: int) = a - 1\n" ] (fun sample ->
        let generation =
            Generation.generate sample.Root (outDir sample) 1 (set [ 1 ]) [ sample.Analysis ]

        Assert.Equal<(int * bool) list>([ 1, true; 2, false ], generation.Sites |> List.map (fun s -> s.Id, s.Dropped))
        let text = generation.Files.Head.Text
        Assert.Contains("a + 1", text)
        Assert.Contains("a -.? 1", text)
        Assert.DoesNotContain("+.%", generation.OperatorModules.Head.Text)
        Assert.Contains("-.?", generation.OperatorModules.Head.Text))

[<Fact>]
let ``a file whose sites are all dropped isn't instrumented, but the project still gets its operator module`` () =
    withProject [ "A.fs", "module A\n\nlet f (a: int) = a + 1\n" ] (fun sample ->
        let generation =
            Generation.generate sample.Root (outDir sample) 1 (set [ 1 ]) [ sample.Analysis ]

        Assert.Empty generation.Files
        Assert.Single generation.OperatorModules |> ignore)

[<Theory>]
[<InlineData("Same", "Same")>]
[<InlineData("Same", "same")>]
[<InlineData("My.Lib", "My-Lib")>]
let ``two projects whose output would collide are refused`` (first: string, second: string) =
    withProject [ "A.fs", "module A\n\nlet x = 1\n" ] (fun a ->
        withProject [ "B.fs", "module B\n\nlet y = 2\n" ] (fun b ->
            let e =
                Assert.Throws<ArgumentException>(fun () ->
                    Generation.generate a.Root (outDir a) 1 Set.empty [ named first a; named second b ]
                    |> ignore)

            Assert.Contains("their generated files would collide", e.Message)))

[<Fact>]
let ``a file outside the root is copied under _outside, never outside the output folder`` () =
    let root = Path.Combine(Path.GetTempPath(), "repo")
    let out = Path.Combine(root, ".instar")
    let files = Path.Combine(out, "files", "P")

    Assert.Equal(
        Path.Combine(files, "src", "A.fs"),
        Generation.copyPath root out "P" (Path.Combine(root, "src", "A.fs"))
    )

    let linked = Path.GetFullPath(Path.Combine(root, "..", "shared", "X.fs"))
    let copy = Generation.copyPath root out "P" linked
    Assert.StartsWith(Path.Combine(files, "_outside") + string Path.DirectorySeparatorChar, copy)
    Assert.EndsWith(Path.Combine("shared", "X.fs"), copy)

    if OperatingSystem.IsWindows() then
        Assert.Equal(
            Path.Combine(files, "_outside", "D", "shared", "X.fs"),
            Generation.copyPath @"C:\repo" out "P" @"D:\shared\X.fs"
        )

[<Fact>]
let ``writing lays out the instrumented files, signatures and operator modules, replacing earlier ones`` () =
    withProject
        [
            "Lib.fsi", "module Lib\n\nval f: int -> int\n"
            "Lib.fs", "module Lib\n\nlet f (a: int) = a + 1\n"
        ]
        (fun sample ->
            let out = outDir sample
            let stale = Path.Combine(out, "files", "Sample", "Stale.fs")
            let staleOps = Path.Combine(out, "ops", "Gone.fs")

            for f in [ stale; staleOps ] do
                Directory.CreateDirectory(Path.GetDirectoryName f) |> ignore
                File.WriteAllText(f, "")

            let generation = Generation.generate sample.Root out 1 Set.empty [ sample.Analysis ]

            Generation.write out generation

            let file = Path.Combine(out, "files", "Sample", "Lib.fs")
            Assert.Equal(file, generation.Files.Head.Path)
            Assert.Contains("a +.% 1", File.ReadAllText file)
            Assert.True(File.Exists(Path.Combine(out, "files", "Sample", "Lib.fsi")))
            Assert.True(File.Exists(Path.Combine(out, "ops", "Sample.fs")))
            Assert.False(File.Exists stale)
            Assert.False(File.Exists staleOps))

[<Fact>]
let ``the instrumented code of every mutator compiles`` () =
    withProjectUsing
        Sites.defaultOptions
        [
            "All.fs",
            String.concat
                "\n"
                [
                    "module All"
                    ""
                    "[<Measure>] type m"
                    "let arithmetic (a: int) (b: float<m>) (c: float<m>) = (a + 1 - 2 * 3 / 4 % 5, b + c)"
                    "let bitwise (a: int) = (a &&& 1, a ||| 2, a ^^^ 3, a <<< 1, a >>> 1)"
                    "let comparison (a: int) = (a < 1, a <= 1, a > 1, a >= 1, a = 1, a <> 1)"
                    "let logic (a: bool) (b: bool) = a && b || not a"
                    "let literals () = (\"s\", \"\", true, false)"
                    "let numbers () = (0, -1, 1L, 2uy, 3y, 4s, 5us, 6u, 7UL, 8n, 9un, 1.5, 2.5f, 1.5m, 1e10, 0x1F, 1.0<m>)"
                    "let text (n: int) = \"n: \" + string n"
                    "let rec reversed acc xs = match xs with | [] -> acc | h :: t -> reversed (h :: acc) t"
                    "let longer (xs: int[]) (ys: int[]) = if xs.Length > ys.Length then xs else ys"
                    "let rest (xs: seq<int>) = match Seq.isEmpty xs with | true -> xs | false -> Seq.tail xs"
                    "let named (a: string) (b: string) = if a.Length > 0 then a else b"
                    "let inline either c (xs: 'a list) ys = if c then xs else ys"
                    "let interpolated (n: int) = $\"n: {string n}\""
                    "let lists (a: int list) (b: int list) = (a @ b @ a, 1 :: 2 :: a)"
                    "let matched (h: int) (xs: int list) = h :: match xs with [] -> [] | _ -> xs"
                    "let inline joined (a: 'a list) b = a @ b"
                    "let formats (n: int) (f: float) = (sprintf \"one: %d\" n, sprintf \"two: %d,%.2f%%\" n f, $\"n: {n}!\", $\"%d{n} items\")"
                    "let printed (n: int) = printfn $\"n: {n}\"; printfn \"done\""
                    "let failing (s: string) : int = failwithf \"bad: %s\" s"
                    "let escapes (s: string) (n: int) = ($\"\\\"{s}\\\"\", $\"100%%d{s}\", $\"%%%d{n}\", $\"\", $@\"a \"\"{s}\"\"\")"
                    "let unions () : int option * int option * Result<int, string> * Result<int, string> ="
                    "    (Some 1, None, Ok 1, Error \"e\")"
                    "let modules (xs: int list) (arr: int[]) ="
                    "    (List.min xs, Array.filter (fun x -> x > 0) arr, Seq.head xs, xs |> Seq.take 1 |> List.ofSeq)"
                    "let conditions (ok: bool) (n: int) ="
                    "    while ok do ()"
                    "    match n with"
                    "    | x when ok -> if ok then x else 0"
                    "    | _ -> 1"
                    "let inline generic a b = a + b"
                    "let useGeneric () = generic 1 2"
                    "let values (xs: int list) (fs: float list) ="
                    "    (List.fold (+) 0 xs, List.reduce ( * ) fs, List.filter ((<) 0) xs, List.filter ((=) 1) xs, (-) 3 1)"
                    "let bitValues (xs: int list) = (List.reduce (|||) xs, List.map ((<<<) 1) xs)"
                    "let inline sumAll xs = List.fold (+) LanguagePrimitives.GenericZero xs"
                    "let useSumAll () = (sumAll [ 1; 2 ], sumAll [ 1.5 ])"
                    "module Checked ="
                    "    open Microsoft.FSharp.Core.Operators.Checked"
                    "    let f (a: int) = a * 2 + 1"
                    "    let g (xs: int list) = (List.fold (+) 0 xs, List.reduce (/) xs, List.map (( * ) 2) xs)"
                    "let strings (s: string) ="
                    "    (s.Trim().ToUpper(), s.IndexOf(\"a\", System.StringComparison.Ordinal), s.StartsWith \"a\", s.PadLeft 3)"
                    "let comparisons (a: string) (b: string) ="
                    "    (System.String.Equals(a, b, System.StringComparison.OrdinalIgnoreCase), $\"{a.ToLowerInvariant()}\")"
                    "let splits (s: string) ="
                    "    s.Split(',', System.StringSplitOptions.RemoveEmptyEntries ||| System.StringSplitOptions.TrimEntries)"
                ]
            + "\n"
        ]
        (fun sample ->
            let generation, errors = compile sample Set.empty []

            Assert.Empty errors
            let mutators = generation.Sites |> List.map _.Site.Mutants.Head.Mutator |> set
            Assert.Equal<Set<string>>(Mutators.names, mutators))

/// The functions of `runInstrumented`'s sample: operators passed as values, concrete, on a user type the filter leaves
/// alone, inline and generic, and under `open Checked`.
let private operatorValues =
    String.concat
        "\n"
        [
            "module Values"
            ""
            "type Money ="
            "    { Cents: int64 }"
            "    static member (+)(a: Money, b: Money) = { Cents = a.Cents + b.Cents }"
            "    static member Zero = { Cents = 0L }"
            ""
            "let sumInts (xs: int list) = List.fold (+) 0 xs"
            "let product (xs: int list) = List.fold ( * ) 1 xs"
            "let sumMoney (xs: Money list) = List.fold (+) Money.Zero xs"
            "let positives (xs: int list) = List.filter ((<) 0) xs"
            "let threes (xs: int list) = List.filter ((=) 3) xs"
            "let minus (a: int) (b: int) = (-) a b"
            "let inline sumAll xs = List.fold (+) LanguagePrimitives.GenericZero xs"
            ""
            "module Safe ="
            "    open Checked"
            "    let total (xs: int list) = List.fold (+) 0 xs"
            "    let scaled (xs: int list) = List.map (( * ) 1000) xs"
            ""
        ]

/// The caller, in another assembly: each result as text, an exception as its type's name.
let private valuesCaller =
    String.concat
        "\n"
        [
            "module Caller"
            ""
            "let private attempt (f: unit -> 'a) ="
            "    try"
            "        string (f ())"
            "    with e ->"
            "        e.GetType().Name"
            ""
            "let run () : string array ="
            "    [|"
            "        attempt (fun () -> Values.sumInts [ 1; 2; 3 ])"
            "        attempt (fun () -> Values.product [ 2; 3; 4 ])"
            "        attempt (fun () -> (Values.sumMoney [ { Values.Money.Cents = 1L }; { Values.Money.Cents = 2L } ]).Cents)"
            "        attempt (fun () -> Values.positives [ -1; 0; 1 ] |> List.map string |> String.concat \",\")"
            "        attempt (fun () -> Values.threes [ 2; 3; 4 ] |> List.length)"
            "        attempt (fun () -> Values.minus 5 3)"
            "        attempt (fun () -> Values.sumAll [ 1; 2 ])"
            "        attempt (fun () -> Values.sumAll [ 1.5; 2.5 ])"
            "        attempt (fun () -> Values.Safe.total [ 1; 2 ])"
            "        attempt (fun () -> Values.Safe.total [ System.Int32.MaxValue; 1 ])"
            "        attempt (fun () -> Values.Safe.total [ System.Int32.MinValue ])"
            "        attempt (fun () -> Values.Safe.scaled [ 3 ] |> List.head)"
            "        attempt (fun () -> Values.Safe.scaled [ System.Int32.MaxValue ] |> List.head)"
            "    |]"
            ""
        ]

[<Theory>]
[<InlineData(false)>]
[<InlineData(true)>]
let ``operators passed as values run as written with no mutant active, and as their mutant with it`` (optimize: bool) =
    withProjectUsing
        { Sites.defaultOptions with
            Mutators = set [ "Arithmetic"; "Comparison"; "Equality" ]
        }
        [ "Values.fs", operatorValues ]
        (fun sample ->
            // What `Caller.run` returns as written: `Safe`'s overflows are still checked.
            let baseline =
                [
                    "6"
                    "24"
                    "3"
                    "1"
                    "1"
                    "2"
                    "3"
                    "4"
                    "3"
                    "OverflowException"
                    "-2147483648"
                    "3000"
                    "OverflowException"
                ]

            let changed (changes: (int * string) list) =
                baseline
                |> List.mapi (fun i v ->
                    changes
                    |> List.tryFind (fst >> (=) i)
                    |> Option.map snd
                    |> Option.defaultValue v)

            // Each mutant, by its line and replacement, and what it changes. Money's `(+)` gets none: Money has no `-`.
            // The inline `sumAll` runs inlined in the caller's assembly; `Safe`'s replacements are checked too
            // (`0 - Int32.MinValue` overflows).
            let expected =
                Map
                    [
                        (5, "-"), changed [ 2, "-3" ] // Money's own `a.Cents + b.Cents`, infix
                        (8, "-"), changed [ 0, "-6" ]
                        (9, "/"), changed [ 1, "0" ]
                        (11, "<="), changed [ 3, "0,1" ]
                        (11, ">="), changed [ 3, "-1,0" ]
                        (12, "<>"), changed [ 4, "2" ]
                        (13, "+"), changed [ 5, "8" ]
                        (14, "-"), changed [ 6, "-3"; 7, "-4" ]
                        (18, "-"), changed [ 8, "-3"; 9, "-2147483648"; 10, "OverflowException" ]
                        (19, "/"), changed [ 11, "333"; 12, "0" ]
                    ]

            let idsOf (generation: Generation.Generation) =
                [
                    for site in generation.Sites do
                        yield!
                            Generation.mutants site
                            |> List.map (fun (id, m) -> id, (m.Start.Line, m.Replacement))
                ]

            let generation, results =
                runInstrumented sample optimize valuesCaller (fun g -> 0 :: (idsOf g |> List.map fst))

            let ids = idsOf generation
            Assert.Equal<Set<int * string>>(set expected.Keys, ids |> List.map snd |> set)
            let results = Map results
            Assert.Equal<string list>(baseline, results[0])

            for id, key in ids do
                Assert.True((expected[key] = results[id]), $"mutant {id} {key}: {results[id]}"))

/// `runInstrumented`'s sample for StringMethod: a chain, an overload picked by an enum argument, a static call, one
/// flag of `|||`, a call without parentheses.
let private stringMethods =
    String.concat
        "\n"
        [
            "module Strings"
            ""
            "open System"
            "let shout (s: string) = s.Trim().ToUpper()"
            "let find (s: string) = s.IndexOf(\"ab\", StringComparison.OrdinalIgnoreCase)"
            "let same (a: string) (b: string) = String.Equals(a, b, StringComparison.OrdinalIgnoreCase)"
            "let words (s: string) = s.Split(',', StringSplitOptions.RemoveEmptyEntries ||| StringSplitOptions.TrimEntries)"
            "let startsA (s: string) = s.StartsWith \"a\""
            "let padded (s: string) = s.PadLeft(4, '.')"
            ""
        ]

let private stringsCaller =
    String.concat
        "\n"
        [
            "module Caller"
            ""
            "let run () : string array ="
            "    [|"
            "        Strings.shout \" aB \""
            "        string (Strings.find \"xABabAB\")"
            "        string (Strings.same \"a\" \"A\")"
            "        Strings.words \"a,, b\" |> String.concat \"|\""
            "        string (Strings.startsA \"ab\")"
            "        Strings.padded \"x\""
            "    |]"
            ""
        ]

[<Theory>]
[<InlineData(false)>]
[<InlineData(true)>]
let ``string methods run as written with no mutant active, and as their mutant with it`` (optimize: bool) =
    withProjectUsing
        { Sites.defaultOptions with
            Mutators = set [ "StringMethod" ]
        }
        [ "Strings.fs", stringMethods ]
        (fun sample ->
            let baseline = [ "AB"; "1"; "True"; "a|b"; "True"; "...x" ]

            let changed i v =
                baseline |> List.mapi (fun j b -> if j = i then v else b)

            // Each mutant, by its line and replacement, and what it changes. The chain's outer mutants keep the inner
            // `Trim()`, which has its own; the enum arguments still pick their overloads.
            let expected =
                Map
                    [
                        (4, "s.Trim().ToLower()"), changed 0 "ab"
                        (4, "s.Trim()"), changed 0 "aB"
                        (4, "s"), changed 0 " AB "
                        (5, "s.LastIndexOf(\"ab\", StringComparison.OrdinalIgnoreCase)"), changed 1 "5"
                        (5, "StringComparison.Ordinal"), changed 1 "3"
                        (6, "StringComparison.Ordinal"), changed 2 "False"
                        (7, "StringSplitOptions.None"), changed 3 "a||b"
                        (8, "s.EndsWith \"a\""), changed 4 "False"
                        (9, "s.PadRight(4, '.')"), changed 5 "x..."
                    ]

            let idsOf (generation: Generation.Generation) =
                [
                    for site in generation.Sites do
                        yield!
                            Generation.mutants site
                            |> List.map (fun (id, m) -> id, (m.Start.Line, m.Replacement))
                ]

            let generation, results =
                runInstrumented sample optimize stringsCaller (fun g -> 0 :: (idsOf g |> List.map fst))

            let ids = idsOf generation
            Assert.Equal<Set<int * string>>(set expected.Keys, ids |> List.map snd |> set)
            let results = Map results
            Assert.Equal<string list>(baseline, results[0])

            for id, key in ids do
                Assert.True((expected[key] = results[id]), $"mutant {id} {key}: {results[id]}"))
