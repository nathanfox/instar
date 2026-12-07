/// Instrumented copy (mutant schemata, written by hand for PoC 1). Ids 20-24; see mutants-fs.json.
module EdgeCases.Core.Init

open Instar

let private squaresTable = lazy [| for i in 0..10 -> if MutantControl.On 20 then i + i else i * i |]

let squareOf (n: int) = squaresTable.Force().[n]

/// Evaluated once, in the static initializer.
let defaultLimit = if MutantControl.On 21 then 10 / 5 else 10 * 5

let withinLimit (n: int) = if MutantControl.On 22 then n < defaultLimit elif MutantControl.On 23 then n > defaultLimit else n <= defaultLimit

let mutable private counter = 0

let nextId () =
    counter <- (if MutantControl.On 24 then counter - 1 else counter + 1)
    counter

let resetIds () = counter <- 0
