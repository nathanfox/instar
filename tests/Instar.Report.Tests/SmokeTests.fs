module Instar.Report.Tests.SmokeTests

open Xunit

[<Fact>]
let ``the Instar.Report assembly loads`` () =
    Assert.Equal("Instar.Report", typeof<Instar.Report.Placeholder>.Assembly.GetName().Name)
