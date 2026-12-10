module Instar.FSharp.Generator.Tests.SmokeTests

open Xunit

[<Fact>]
let ``the Instar.FSharp.Generator assembly loads`` () =
    Assert.Equal("Instar.FSharp.Generator", typeof<Instar.FSharp.Generator.Placeholder>.Assembly.GetName().Name)
