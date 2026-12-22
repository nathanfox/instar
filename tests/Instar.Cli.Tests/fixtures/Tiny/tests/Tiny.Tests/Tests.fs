module Tiny.LibraryTests

open Xunit
open Tiny.Library

[<Fact>]
let ``add adds`` () = Assert.Equal(5, add 2 3)

// Neither bound is tested at its edge, so the boundary mutants survive.
[<Fact>]
let ``clamp keeps a value within the bounds`` () = Assert.Equal(5, clamp 0 10 5)

[<Fact>]
let ``clamp raises a value below the bounds`` () = Assert.Equal(0, clamp 0 10 -3)
