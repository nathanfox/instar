module Instar.Build.Tests.SmokeTests

open Xunit

[<Fact>]
let ``the Instar.Build assembly loads`` () =
    Assert.Equal("Instar.Build", typeof<Instar.Build.Placeholder>.Assembly.GetName().Name)
