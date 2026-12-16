module Instar.FSharp.Generator.Tests.RollbackTests

open System.IO
open Xunit
open Instar.FSharp.Generator
open Instar.FSharp.Generator.Rollback
open Instar.FSharp.Generator.Tests.Check

[<Fact>]
let ``errors are parsed from MSBuild's lines, each once, with or without a position`` () =
    let errors =
        parse
            [
                "/repo/src/A.fs(12,5): error FS0001: The type 'string' does not support the operator '-' [/repo/src/A.fsproj]"
                "  /repo/src/A.fs(12,5): error FS0001: The type 'string' does not support the operator '-' [/repo/src/A.fsproj]"
                @"C:\repo\src\B.fs(3,10,3,14): error FS0039: The value 'x' is not defined."
                "/repo/src/A.fsproj : error NU1101: Unable to find package Nope. [/repo/src/A.fsproj]"
                "MSBUILD : error MSB1009: Project file does not exist."
                "/repo/src/A.fs(1,1): warning FS0064: This construct causes code to be less generic"
                "Build FAILED."
                "    1 Error(s)"
            ]

    let error file line column code message =
        {
            File = file
            Line = line
            Column = column
            Code = code
            Message = message
        }

    Assert.Equal<CompileError list>(
        [
            error "/repo/src/A.fs" 12 5 "FS0001" "The type 'string' does not support the operator '-'"
            error @"C:\repo\src\B.fs" 3 10 "FS0039" "The value 'x' is not defined."
            error "/repo/src/A.fsproj" 0 0 "NU1101" "Unable to find package Nope."
            error "MSBUILD" 0 0 "MSB1009" "Project file does not exist."
        ],
        errors
    )

let private error (file: string) line column message =
    {
        File = file
        Line = line
        Column = column
        Code = "FS0001"
        Message = message
    }

[<Fact>]
let ``an error at an operator maps to that operator's site, not to one whose name starts the same`` () =
    // Ids 1 and 5 give +.% and +.%%: the first is a prefix of the second.
    withProject [ "A.fs", "module A\n\nlet f (a: int) = (a + 1, a - 1, a * 1, a / 1, a + 2)\n" ] (fun sample ->
        let generation, _ = compile sample Set.empty []
        let file = generation.Files.Head
        let line = file.Text.Split('\n')[2]
        let column = line.IndexOf "+.%%" + 1
        Assert.True(column > 0)

        let mapping = map false generation [ error file.Path 3 column "an error" ]

        Assert.Equal<int list>([ 5 ], mapping.Sites)
        Assert.Empty mapping.Unmapped)

[<Fact>]
let ``an error in the operator module maps to the switch on its line`` () =
    withProject [ "A.fs", "module A\n\nlet f (a: int) = (a < 1, a + 1)\n" ] (fun sample ->
        let generation, _ = compile sample Set.empty []
        let ops = generation.OperatorModules.Head
        let lines = ops.Text.Split '\n'
        let line = 1 + (lines |> Array.findIndex (fun l -> l.Contains "( +."))

        let mapping = map false generation [ error ops.Path line 20 "an error" ]

        Assert.Equal<int list>([ 3 ], mapping.Sites))

[<Fact>]
let ``a module function swap that needs comparison is rolled back, and the rebuild succeeds`` () =
    withProject
        [
            "A.fs",
            "module A\n\n[<NoComparison>]\ntype V =\n    { X: int }\n    static member (+)(a: V, b: V) = { X = a.X }\n    static member Zero = { X = 0 }\n\nlet total (xs: V list) = List.sum xs\n"
        ]
        (fun sample ->
            let rounds, left = buildWithRollback sample []

            Assert.Empty left

            let sumSite =
                (compile sample Set.empty [] |> fst).Sites
                |> List.find (fun s -> s.Marker = "instarOn 1 ")

            Assert.Equal("List.sum", sumSite.Site.Mutants.Head.Original)
            Assert.Equal<int list list>([ [ 1 ] ], rounds))

[<Fact>]
let ``a caller in the same project of a broken inline function maps through the call on its line`` () =
    // EdgeCases' addGeneric: `+` to `-` in an inline function breaks its use on strings. Within one project the
    // message names only the operator, and the caller's file has no sites.
    withProject
        [
            "Ops.fs", "module Ops\n\nlet inline addGeneric a b = a + b\n"
            "Use.fs", "module Use\n\nlet join (x: string) (y: string) = Ops.addGeneric x y\n"
        ]
        (fun sample ->
            let _, errors = compile sample Set.empty []
            Assert.Contains("does not support the operator '-'", Assert.Single errors)

            let rounds, left = buildWithRollback sample []

            Assert.Empty left
            Assert.Equal<int list list>([ [ 1 ] ], rounds))

[<Fact>]
let ``a site in a local function of an inline function maps through the inline function's name`` () =
    withProject
        [
            "Ops.fs", "module Ops\n\nlet inline outer a b =\n    let inner x = x + b\n    inner a\n"
            "Use.fs", "module Use\n\nlet join (x: string) (y: string) = Ops.outer x y\n"
        ]
        (fun sample ->
            let rounds, left = buildWithRollback sample []

            Assert.Empty left
            Assert.Equal<int list list>([ [ 1 ] ], rounds))

[<Fact>]
let ``a caller in another assembly maps through the function the message names`` () =
    // PoC 2's error on EdgeCases, verbatim: the inline function lives in another project, so the message names it.
    withProject [ "Ops.fs", "module Ops\n\nlet inline addGeneric a b = a + b\n" ] (fun sample ->
        let generation, _ = compile sample Set.empty []

        let errors =
            parse
                [
                    "/elsewhere/tests/EdgeCases.Tests.Expecto/OperatorsTests.fs(12,38): error FS0001: The type 'string' does not support the operator 'addGeneric' [/elsewhere/tests/EdgeCases.Tests.Expecto/EdgeCases.Tests.Expecto.fsproj]"
                ]

        Assert.Equal<int list>([ 1 ], (map false generation errors).Sites))

[<Fact>]
let ``the trial's FS3569 from a [<TailCall>] function maps to the mutated ||`` () =
    // FSharpLint, SuggestUseAutoProperty.fs line 39 (site 1550 in the trial): the real compiler reported FS3569 at the
    // recursive call in the mutated branch, column 70. The compiler service doesn't run the tail call check, so the
    // error is the trial's, verbatim, against the same rendered line.
    let source =
        String.concat
            "\n"
            [
                "module Sample"
                ""
                "[<TailCall>]"
                "let rec isImmutableValueExpression (args: int) (innerExpr: int list) (continuation: bool -> bool) ="
                "    match innerExpr with"
                "    | [] -> continuation (args = 0)"
                "    | _ :: rest ->"
                "        isImmutableValueExpression"
                "            args"
                "            rest"
                "            (fun prevResult -> prevResult || isImmutableSequentialExpression args innerExpr id)"
                ""
                "and [<TailCall>] isImmutableSequentialExpression (args: int) (innerExpr: int list) (continuation: bool -> bool) ="
                "    continuation innerExpr.IsEmpty"
            ]
        + "\n"

    withProject [ "SuggestUseAutoProperty.fs", source ] (fun sample ->
        let first =
            Generation.generate sample.Root (outDir sample) 1 Set.empty [ sample.Analysis ]

        let logical =
            first.Sites |> List.find (fun s -> s.Site.Mutants.Head.Mutator = "Logical")

        // Number the sites so the || gets the trial's id.
        let generation =
            Generation.generate sample.Root (outDir sample) (1550 - (logical.Id - 1)) Set.empty [ sample.Analysis ]

        let file = generation.Files.Head

        Assert.Equal(
            "            (fun prevResult -> (if instarOn 1550 then (prevResult && isImmutableSequentialExpression args innerExpr id) else (prevResult || isImmutableSequentialExpression args innerExpr id)))",
            file.Text.Split('\n')[10]
        )

        let errors =
            parse
                [
                    $"{file.Path}(11,70): error FS3569: The member or function 'isImmutableSequentialExpression' has the 'TailCallAttribute' attribute, but is not being used in a tail recursive way. [/repo/src/FSharpLint.Core/FSharpLint.Core.fsproj]"
                ]

        let mapping = map false generation errors
        Assert.Equal<int list>([ 1550 ], mapping.Sites)
        Assert.Equal("FS3569", mapping.Causes[1550].Code)
        Assert.Empty mapping.Unmapped)

[<Fact>]
let ``an inline operator's broken caller maps through the operator on its line`` () =
    // The compiler names the operator `op_PlusDot`; the caller's line has `+.`.
    withProject
        [
            "Ops.fs", "module Ops\n\nlet inline (+.) a b = a + b\n"
            "Use.fs", "module Use\n\nopen Ops\n\nlet join (x: string) (y: string) = x +. y\n"
        ]
        (fun sample ->
            let rounds, left = buildWithRollback sample []

            Assert.Empty left
            Assert.Equal<int list list>([ [ 1 ] ], rounds))

[<Fact>]
let ``a line's names map only to inline functions, not to other generic sites' enclosing bindings`` () =
    withProject [ "A.fs", "module A\n\nlet inline map a b = a + b\n" ] (fun sample ->
        let generation, _ = compile sample Set.empty []
        let site = generation.Sites.Head

        // The same site as if it were in an ordinary binding named `map`, generic only through its operands.
        let ordinary =
            { generation with
                Sites =
                    [
                        { site with
                            Site = { site.Site with InlineFunction = None }
                        }
                    ]
            }

        let file = Path.Combine(sample.Root, "Other.fs")
        File.WriteAllText(file, "module Other\n\nlet ys = List.map id [ 1 ]\n")
        let e = error file 3 10 "The type 'int' does not match the type 'string'"

        Assert.Equal<int list>([ 1 ], (map false generation [ e ]).Sites)
        Assert.Empty (map false ordinary [ e ]).Sites)

[<Fact>]
let ``errors from other tools map to no site`` () =
    withProject [ "A.fs", "module A\n\nlet inline f a b = a + b\n" ] (fun sample ->
        let generation, _ = compile sample Set.empty []

        let errors =
            parse [ "/repo/A.fsproj : error MSB3021: Unable to copy file 'f'. [/repo/A.fsproj]" ]

        let mapping = map false generation errors

        Assert.Empty mapping.Sites
        Assert.Equal<CompileError list>(errors, mapping.Unmapped))

[<Fact>]
let ``an error no site explains is reported unmapped`` () =
    withProject [ "A.fs", "module A\n\nlet f (a: int) = a + 1\n" ] (fun sample ->
        let generation, _ = compile sample Set.empty []

        let e =
            error (Path.Combine(sample.Root, "Other.fs")) 1 1 "The value or constructor 'x' is not defined."

        let mapping = map false generation [ e ]

        Assert.Empty mapping.Sites
        Assert.Equal<CompileError list>([ e ], mapping.Unmapped))
