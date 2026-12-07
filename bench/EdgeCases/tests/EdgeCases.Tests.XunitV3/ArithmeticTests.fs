module EdgeCases.Tests.XunitV3.ArithmeticTests

open Xunit
open EdgeCases.Core.Arithmetic

[<Fact>]
let ``add`` () = Assert.Equal(5, add 2 3)

[<Fact>]
let ``subtract`` () = Assert.Equal(5, subtract 7 2)

[<Fact>]
let ``multiply`` () = Assert.Equal(12, multiply 3 4)

[<Fact>]
let ``divide`` () = Assert.Equal(3, divide 12 4)

[<Fact>]
let ``remainder`` () = Assert.Equal(1, remainder 7 3)

[<Fact>]
let ``isPositive`` () =
    Assert.False(isPositive 0)
    Assert.True(isPositive 1)
    Assert.False(isPositive -1)

[<Theory>]
[<InlineData(-1, 0)>]
[<InlineData(0, 0)>]
[<InlineData(5, 5)>]
[<InlineData(10, 10)>]
[<InlineData(11, 10)>]
let ``clamp`` (n: int, expected: int) = Assert.Equal(expected, clamp 0 10 n)
