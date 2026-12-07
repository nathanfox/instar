namespace EdgeCases.Tests.MSTest

open Microsoft.VisualStudio.TestTools.UnitTesting
open EdgeCases.Multi.Platform

[<TestClass>]
type MultiTests() =
    [<TestMethod>]
    member _.``runtime label``() = Assert.AreEqual("net10", runtimeLabel ())

    [<TestMethod>]
    member _.``scaled``() = Assert.AreEqual(12, scaled 3)
