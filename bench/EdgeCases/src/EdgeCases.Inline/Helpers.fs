/// Inline functions consumed from another assembly (EdgeCases.Core.CrossInline).
/// The F# compiler copies an inline body into each caller, so a mutant here only takes
/// effect if the calling assembly is rebuilt against the mutated version.
/// Tests only call these through EdgeCases.Core.
module EdgeCases.Inline.Helpers

let inline square (x: ^T) = x * x //@ *=killed

/// Boundary mutants are equivalent (returning lo when x = lo is the same value).
let inline clampTo (lo: ^T) (hi: ^T) (x: ^T) =
    if x < lo then lo //@ boundary=equiv; *=killed
    elif x > hi then hi //@ boundary=equiv; *=killed
    else x

/// Not inline: the control case for the two functions above.
let plainTriple (x: int) = x * 3 //@ *=killed
