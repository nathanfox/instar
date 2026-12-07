module EdgeCases.Tests.XunitV3.PatternsTests

open System
open Xunit
open EdgeCases.Core.Patterns

[<Fact>]
let ``area of each shape`` () =
    Assert.Equal(4.0 * Math.PI, area (Circle 2.0), 9)
    Assert.Equal(12.0, area (Rect(3.0, 4.0)), 9)
    // Not 3-4-5: there s - c = 1, which makes `* (s - c)` and `/ (s - c)` indistinguishable.
    Assert.Equal(12.0, area (Triangle(5.0, 5.0, 6.0)), 9)

[<Theory>]
[<InlineData(0, "zero")>]
[<InlineData(-1, "negative")>]
[<InlineData(-2, "negative")>]
[<InlineData(2, "even")>]
[<InlineData(1, "odd")>]
[<InlineData(3, "odd")>]
let ``classify`` (n: int, expected: string) = Assert.Equal(expected, classify n)

[<Theory>]
[<InlineData(15, "FizzBuzz")>]
[<InlineData(30, "FizzBuzz")>]
[<InlineData(3, "Fizz")>]
[<InlineData(9, "Fizz")>]
[<InlineData(5, "Buzz")>]
[<InlineData(10, "Buzz")>]
[<InlineData(7, "7")>]
let ``fizz`` (n: int, expected: string) = Assert.Equal(expected, fizz n)

[<Fact>]
let ``halfIfEven`` () =
    Assert.Equal(Some 2, halfIfEven 4)
    Assert.Equal(None, halfIfEven 3)

[<Fact>]
let ``describeList`` () =
    Assert.Equal("empty", describeList [])
    Assert.Equal("one: 7", describeList [ 7 ])
    Assert.Equal("two: 1,2", describeList [ 1; 2 ])
    Assert.Equal("many from 1", describeList [ 1; 2; 3 ])

[<Fact>]
let ``sign`` () =
    Assert.Equal(1, sign 5)
    Assert.Equal(-1, sign -5)
    Assert.Equal(0, sign 0)
