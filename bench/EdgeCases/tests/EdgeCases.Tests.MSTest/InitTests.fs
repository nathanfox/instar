namespace EdgeCases.Tests.MSTest

open Microsoft.VisualStudio.TestTools.UnitTesting
open EdgeCases.Core.Init

[<TestClass>]
type InitTests() =
    [<TestMethod>]
    member _.``lazy table``() =
        Assert.AreEqual(9, squareOf 3)
        Assert.AreEqual(100, squareOf 10)

    [<TestMethod>]
    member _.``module value from static initializer``() =
        Assert.AreEqual(50, defaultLimit)
        Assert.IsTrue(withinLimit 50)
        Assert.IsFalse(withinLimit 51)

    [<TestMethod>]
    member _.``mutable module state``() =
        resetIds ()
        Assert.AreEqual(1, nextId ())
        Assert.AreEqual(2, nextId ())
