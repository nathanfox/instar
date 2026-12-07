module EdgeCases.Tests.XunitV3.LayoutTests

open Xunit
open EdgeCases.Core.Layout

[<Fact>]
let ``pipeline`` () = Assert.Equal(21, pipeline [ 1..5 ])

[<Fact>]
let ``backPipe`` () = Assert.Equal("12", backPipe 4)

[<Fact>]
let ``interpolated`` () = Assert.Equal("Ann has 3 items", interpolated "Ann" 2)

[<Fact>]
let ``tripleQuoted`` () = Assert.Equal("value: \"6\" ", tripleQuoted 3)

[<Fact>]
let ``verbatimPath`` () = Assert.Equal("C:\\data\\file.txt", verbatimPath)

// Planted gap: 70 is never tested.
[<Theory>]
[<InlineData(95, "A")>]
[<InlineData(90, "A")>]
[<InlineData(89, "B")>]
[<InlineData(80, "B")>]
[<InlineData(75, "C")>]
[<InlineData(69, "D")>]
[<InlineData(60, "D")>]
[<InlineData(50, "D")>]
[<InlineData(49, "F")>]
let ``grade`` (score: int, expected: string) = Assert.Equal(expected, grade score)
