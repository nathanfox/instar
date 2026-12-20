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
                    "module Checked ="
                    "    open Microsoft.FSharp.Core.Operators.Checked"
                    "    let f (a: int) = a * 2 + 1"
                ]
            + "\n"
        ]
        (fun sample ->
            let generation, errors = compile sample Set.empty []

            Assert.Empty errors
            let mutators = generation.Sites |> List.map _.Site.Mutants.Head.Mutator |> set
            Assert.Equal<Set<string>>(Mutators.names, mutators))
