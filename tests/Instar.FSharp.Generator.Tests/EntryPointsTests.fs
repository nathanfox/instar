module Instar.FSharp.Generator.Tests.EntryPointsTests

open Xunit
open Instar.FSharp.Generator

let private find (symbols: string list) (text: string) =
    EntryPoints.find symbols "/r/Main.fs" text

[<Theory>]
[<InlineData("module Main\n[<EntryPoint>]\nlet main _ = 0", 2)>]
[<InlineData("module Main\nlet a = 1\n[<EntryPointAttribute>]\nlet main (_: string array) = 0", 3)>]
[<InlineData("module Main\n[<Core.EntryPoint; System.Obsolete>] let main _ = 0", 2)>]
[<InlineData("namespace N\nmodule Main =\n    module Inner =\n        [<EntryPoint>]\n        let main _ = 0", 4)>]
// A file without a module of its own, as Program.fs has it.
[<InlineData("open System\n[<EntryPoint>]\nlet main _ = 0", 2)>]
let ``an entry point is found, with its line`` (text: string, line: int) = Assert.Equal(Some line, find [] text)

[<Theory>]
[<InlineData("module Main\n// [<EntryPoint>]\nlet main _ = 0")>]
[<InlineData("module Main\nlet text = \"[<EntryPoint>]\"")>]
[<InlineData("module Main\n(* [<EntryPoint>]\nlet main _ = 0 *)\nlet a = 1")>]
[<InlineData("module Main\nlet EntryPoint = 1")>]
[<InlineData("module Main\nlet main _ = 0")>]
let ``the text alone isn't one`` (text: string) = Assert.Equal(None, find [] text)

[<Fact>]
let ``an entry point counts only where it's compiled`` () =
    let conditional (symbol: string) =
        $"module Main\n#if {symbol}\n[<EntryPoint>]\nlet main _ = 0\n#endif"

    Assert.Equal(None, find [ "DEBUG" ] (conditional "OWN_MAIN"))
    Assert.Equal(Some 3, find [ "OWN_MAIN" ] (conditional "OWN_MAIN"))
    Assert.Equal(Some 3, find [] (conditional "COMPILED"))
    Assert.Equal(Some 3, find [] (conditional "!FABLE_COMPILER"))
    let symbols = EntryPoints.frameworkSymbols "net10.0"
    Assert.Equal(Some 3, find symbols (conditional "NET8_0_OR_GREATER"))
    Assert.Equal(None, find symbols (conditional "NETFRAMEWORK"))
    // Only F# source is parsed.
    Assert.Equal(None, EntryPoints.find [] "/r/Main.cs" "[<EntryPoint>]")

[<Fact>]
let ``a file that doesn't parse has what could be read of it, or nothing`` () =
    Assert.Equal(None, find [] "module Main\n[<EntryPoint")
    find [] "module Main\n[<EntryPoint>]\nlet main _ = (" |> ignore

/// What SDK 10.0.405 gives `-t:AddImplicitDefineConstants -getProperty:DefineConstants`, but for TRACE and DEBUG.
[<Theory>]
[<InlineData("net8.0",
             "NET;NET8_0;NETCOREAPP;NET5_0_OR_GREATER;NET6_0_OR_GREATER;NET7_0_OR_GREATER;NET8_0_OR_GREATER;NETCOREAPP1_0_OR_GREATER;NETCOREAPP1_1_OR_GREATER;NETCOREAPP2_0_OR_GREATER;NETCOREAPP2_1_OR_GREATER;NETCOREAPP2_2_OR_GREATER;NETCOREAPP3_0_OR_GREATER;NETCOREAPP3_1_OR_GREATER")>]
[<InlineData("netcoreapp3.1",
             "NETCOREAPP;NETCOREAPP3_1;NETCOREAPP1_0_OR_GREATER;NETCOREAPP1_1_OR_GREATER;NETCOREAPP2_0_OR_GREATER;NETCOREAPP2_1_OR_GREATER;NETCOREAPP2_2_OR_GREATER;NETCOREAPP3_0_OR_GREATER;NETCOREAPP3_1_OR_GREATER")>]
[<InlineData("net472",
             "NETFRAMEWORK;NET472;NET20_OR_GREATER;NET30_OR_GREATER;NET35_OR_GREATER;NET40_OR_GREATER;NET45_OR_GREATER;NET451_OR_GREATER;NET452_OR_GREATER;NET46_OR_GREATER;NET461_OR_GREATER;NET462_OR_GREATER;NET47_OR_GREATER;NET471_OR_GREATER;NET472_OR_GREATER")>]
[<InlineData("portable-net45", "")>]
let ``a framework's symbols are those the SDK defines`` (framework: string, expected: string) =
    let expected =
        expected.Split(';', System.StringSplitOptions.RemoveEmptyEntries) |> Set.ofArray

    Assert.Equal<Set<string>>(expected, EntryPoints.frameworkSymbols framework |> Set.ofList)

[<Fact>]
let ``a platform is a symbol too`` () =
    let symbols = EntryPoints.frameworkSymbols "net10.0-windows10.0.19041"
    Assert.Contains("WINDOWS", symbols)
    Assert.Contains("NET10_0", symbols)
