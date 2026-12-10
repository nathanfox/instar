module Instar.Ai.Tests.SmokeTests

open Xunit

[<Fact>]
let ``the Instar.Ai assembly loads`` () =
    Assert.Equal("Instar.Ai", typeof<Instar.Ai.Placeholder>.Assembly.GetName().Name)
