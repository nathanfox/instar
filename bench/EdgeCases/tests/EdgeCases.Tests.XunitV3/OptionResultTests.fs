module EdgeCases.Tests.XunitV3.OptionResultTests

open Xunit
open EdgeCases.Core.OptionResult

[<Fact>]
let ``tryParseInt`` () =
    Assert.Equal(Some 42, tryParseInt "42")
    Assert.Equal(None, tryParseInt "abc")

[<Fact>]
let ``parsePositive`` () =
    Assert.Equal(Ok 5, parsePositive "5")
    Assert.Equal(Error "not positive: 0", parsePositive "0")
    Assert.Equal(Error "not positive: -3", parsePositive "-3")
    Assert.Equal(Error "not a number", parsePositive "x")

[<Fact>]
let ``nextAge`` () =
    Assert.Equal(5, nextAge (Some 4))
    Assert.Equal(0, nextAge None)

[<Fact>]
let ``nameOrDefault`` () =
    Assert.Equal("a", nameOrDefault (Some "a"))
    Assert.Equal("anonymous", nameOrDefault None)

// Planted gap: 0 is never in the input.
[<Fact>]
let ``validateAll`` () =
    Assert.Equal(Ok [ 1; 2; 3 ], validateAll [ 1; 2; 3 ])
    Assert.Equal(Error -2, validateAll [ 1; -2; -3 ])
    Assert.Equal(Ok [], validateAll [])

[<Fact>]
let ``withContext`` () =
    Assert.Equal(Error "ctx: x", withContext (Error "x"))
    Assert.Equal(Ok 1, withContext (Ok 1))

[<Fact>]
let ``isSet`` () =
    Assert.True(isSet (Some 1))
    Assert.False(isSet None)
