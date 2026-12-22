module Tiny.Library

let add (a: int) (b: int) = a + b

let clamp (lo: int) (hi: int) (n: int) =
    if n < lo then lo
    elif n > hi then hi
    else n
