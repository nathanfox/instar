/// Code that runs once per process: lazy values, top-level module values (evaluated by the
/// module's static initializer) and mutable module state.
/// A tool that reuses a warm test process can wrongly report these mutants as survivors,
/// because the value was already computed before the mutant was switched on. The correct
/// verdict is still `killed`.
module EdgeCases.Core.Init

let private squaresTable = lazy [| for i in 0..10 -> i * i |] //@ numlit(11)=survived; numlit=killed; *=killed

let squareOf (n: int) = squaresTable.Force().[n]

/// Evaluated once, in the static initializer.
let defaultLimit = 10 * 5 //@ *=killed

let withinLimit (n: int) = n <= defaultLimit //@ *=killed

let mutable private counter = 0 //@ numlit=survived

let nextId () =
    counter <- counter + 1 //@ *=killed
    counter

let resetIds () = counter <- 0 //@ numlit=killed
