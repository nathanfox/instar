namespace EdgeCases.Tests.MSTest

open Microsoft.VisualStudio.TestTools.UnitTesting
open EdgeCases.Core.CrossInline

[<TestClass>]
type CrossInlineTests() =
    [<TestMethod>]
    member _.``inline square used from another assembly``() = Assert.AreEqual(25, squaredDistance 3 4)

    [<TestMethod>]
    member _.``non-inline control``() = Assert.AreEqual(6, tripled 2)

    [<TestMethod>]
    member _.``inline clamp used from another assembly``() =
        Assert.AreEqual(1.0, bounded 1.5)
        Assert.AreEqual(0.0, bounded -0.5)
        Assert.AreEqual(0.5, bounded 0.5)
