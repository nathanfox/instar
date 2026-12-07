namespace EdgeCases.Tests.MSTest

open Microsoft.VisualStudio.TestTools.UnitTesting
open EdgeCases.Core.Arithmetic

[<TestClass>]
type ArithmeticTests() =
    [<TestMethod>]
    member _.``add``() = Assert.AreEqual(5, add 2 3)

    [<TestMethod>]
    member _.``subtract``() = Assert.AreEqual(5, subtract 7 2)

    [<TestMethod>]
    member _.``multiply``() = Assert.AreEqual(12, multiply 3 4)

    [<TestMethod>]
    member _.``divide``() = Assert.AreEqual(3, divide 12 4)

    [<TestMethod>]
    member _.``remainder``() = Assert.AreEqual(1, remainder 7 3)

    [<TestMethod>]
    member _.``isPositive``() =
        Assert.IsFalse(isPositive 0)
        Assert.IsTrue(isPositive 1)
        Assert.IsFalse(isPositive -1)

    [<TestMethod>]
    [<DataRow(-1, 0)>]
    [<DataRow(0, 0)>]
    [<DataRow(5, 5)>]
    [<DataRow(10, 10)>]
    [<DataRow(11, 10)>]
    member _.``clamp``(n: int, expected: int) = Assert.AreEqual(expected, clamp 0 10 n)
