module Ops

/// Its `+` swapped for `-` breaks App, which calls it on strings (EdgeCases' addGeneric, from PoC 2).
let inline addGeneric a b = a + b
