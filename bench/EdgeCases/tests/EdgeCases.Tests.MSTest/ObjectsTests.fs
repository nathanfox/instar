namespace EdgeCases.Tests.MSTest

open System
open Microsoft.VisualStudio.TestTools.UnitTesting
open EdgeCases.Core.Objects

[<TestClass>]
type ObjectsTests() =
    [<TestMethod>]
    member _.``interface implementation``() =
        let s = Square(3.0) :> IShape
        Assert.AreEqual(9.0, s.Area, 1e-9)
        Assert.AreEqual("square", s.Name)

    [<TestMethod>]
    member _.``default and override``() =
        Assert.AreEqual("Tom says ...", Cat("Tom").Speak())
        Assert.AreEqual("Rex says woof", Dog("Rex").Speak())

    // Planted gaps: withdrawing exactly the balance, and the exception message.
    [<TestMethod>]
    member _.``account withdraw``() =
        let a = Account(100m)
        a.Withdraw(30m)
        Assert.AreEqual(70m, a.Balance)
        Assert.ThrowsExactly<Exception>(fun () -> a.Withdraw(200m)) |> ignore

    [<TestMethod>]
    member _.``object expression``() =
        let c = circle 2.0
        Assert.AreEqual(4.0 * Math.PI, c.Area, 1e-9)
        // At r = 2 area and circumference coincide (4 pi), so check a second radius too.
        Assert.AreEqual(9.0 * Math.PI, (circle 3.0).Area, 1e-9)
        Assert.AreEqual("circle", c.Name)

    [<TestMethod>]
    member _.``struct member``() =
        // One negative coordinate per point, each on a different side, so removing either `abs` is caught.
        Assert.AreEqual(7, { X = -3; Y = 4 }.ManhattanDistance)
        Assert.AreEqual(7, { X = 3; Y = -4 }.ManhattanDistance)

    [<TestMethod>]
    member _.``custom equality``() =
        let abc = { Value = "ABC" }
        Assert.IsTrue(abc.Equals({ Value = "abc" }))
        Assert.IsFalse(abc.Equals({ Value = "abd" }))
        Assert.IsFalse(abc.Equals(box "abc"))
        Assert.AreEqual(abc.GetHashCode(), { Value = "abc" }.GetHashCode())
