module EdgeCases.Tests.NUnit.LoopsTests

open NUnit.Framework
open EdgeCases.Core.Loops

[<Test>]
let ``factorial`` () =
    Assert.That(factorial 0, Is.EqualTo 1)
    Assert.That(factorial 1, Is.EqualTo 1)
    Assert.That(factorial 5, Is.EqualTo 120)

[<Test>]
let ``mutual recursion`` () =
    Assert.That(isEven 0, Is.True)
    Assert.That(isEven 4, Is.True)
    Assert.That(isEven 3, Is.False)
    Assert.That(isOdd 3, Is.True)
    Assert.That(isOdd 0, Is.False)

[<Test>]
let ``while loop`` () =
    Assert.That(digitSum 1234, Is.EqualTo 10)
    Assert.That(digitSum -56, Is.EqualTo 11)
    Assert.That(digitSum 0, Is.EqualTo 0)

[<Test>]
let ``for in loop`` () =
    Assert.That(sumTo 4, Is.EqualTo 10)
    Assert.That(sumTo 0, Is.EqualTo 0)

[<Test>]
let ``for downto loop`` () =
    Assert.That(reverseString "abc", Is.EqualTo "cba")
    Assert.That(reverseString "", Is.EqualTo "")
