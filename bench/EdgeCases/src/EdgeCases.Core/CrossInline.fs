/// Callers of the inline helpers in EdgeCases.Inline (see Helpers.fs).
module EdgeCases.Core.CrossInline

open EdgeCases.Inline.Helpers

let squaredDistance (x: int) (y: int) = square x + square y //@ *=killed
let tripled (x: int) = plainTriple x
let bounded (x: float) = clampTo 0.0 1.0 x //@ numlit=killed
