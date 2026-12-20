/// Cross-check file: every one of the five test projects tests all of it strongly,
/// so each framework on its own should kill every non-equivalent mutant here.
module EdgeCases.Core.Arithmetic

let add (a: int) (b: int) = a + b //@ *=killed
let subtract (a: int) (b: int) = a - b //@ *=killed
let multiply (a: int) (b: int) = a * b //@ *=killed
let divide (a: int) (b: int) = a / b //@ *=killed
let remainder (a: int) (b: int) = a % b //@ *=killed
let isPositive (n: int) = n > 0 //@ *=killed

/// Boundary mutants: `n <= lo` is equivalent given lo <= hi (clamp 5 3 5 tells it apart); `n >= hi` for any input.
let clamp (lo: int) (hi: int) (n: int) =
    if n < lo then lo //@ empty=none; boundary=equiv-given; *=killed
    elif n > hi then hi //@ boundary=equiv; *=killed
    else n
