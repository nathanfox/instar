module Instar.FSharp.Generator.Tests.SmokeTests

open Xunit
open Instar.FSharp.Generator

[<Fact>]
let ``the registry names PoC 2's eleven mutators`` () =
    Assert.Equal(11, Mutators.names.Count)
    Assert.Contains("ModuleFunction", Mutators.names)
