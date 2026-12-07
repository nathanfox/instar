module EdgeCases.Tests.NUnit.ArithmeticTests

open NUnit.Framework
open EdgeCases.Core.Arithmetic

[<Test>]
let ``add`` () = Assert.That(add 2 3, Is.EqualTo 5)

[<Test>]
let ``subtract`` () = Assert.That(subtract 7 2, Is.EqualTo 5)

[<Test>]
let ``multiply`` () = Assert.That(multiply 3 4, Is.EqualTo 12)

[<Test>]
let ``divide`` () = Assert.That(divide 12 4, Is.EqualTo 3)

[<Test>]
let ``remainder`` () = Assert.That(remainder 7 3, Is.EqualTo 1)

[<Test>]
let ``isPositive`` () =
    Assert.That(isPositive 0, Is.False)
    Assert.That(isPositive 1, Is.True)
    Assert.That(isPositive -1, Is.False)

[<TestCase(-1, 0)>]
[<TestCase(0, 0)>]
[<TestCase(5, 5)>]
[<TestCase(10, 10)>]
[<TestCase(11, 10)>]
let ``clamp`` (n: int, expected: int) = Assert.That(clamp 0 10 n, Is.EqualTo expected)
