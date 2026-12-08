module NUnitWarm.Tests

open NUnit.Framework

[<TestFixture>]
type Arithmetic() =
    [<Test>]
    member _.``adds``() = Assert.That(1 + 1, Is.EqualTo 2)

    [<Test>]
    member _.``multiplies``() = Assert.That(2 * 3, Is.EqualTo 6)
