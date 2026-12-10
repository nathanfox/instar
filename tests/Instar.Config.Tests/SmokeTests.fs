module Instar.Config.Tests.SmokeTests

open Xunit

[<Fact>]
let ``the Instar.Config assembly loads`` () =
    Assert.Equal("Instar.Config", typeof<Instar.Config.Placeholder>.Assembly.GetName().Name)
