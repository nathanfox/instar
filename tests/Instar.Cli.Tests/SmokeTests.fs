module Instar.Cli.Tests.SmokeTests

open Xunit

[<Fact>]
let ``the Instar.Cli assembly loads`` () =
    Assert.Equal("Instar.Cli", typeof<Instar.Cli.Placeholder>.Assembly.GetName().Name)
