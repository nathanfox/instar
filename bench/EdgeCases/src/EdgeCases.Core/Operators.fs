/// Operators where type inference decides whether a mutant can compile at all.
module EdgeCases.Core.Operators

/// Inline and generic: the tests call this with both ints and strings, so `-`, `*`, `/`
/// still compile here but break the TEST project's build (strings only have `+`).
/// A tool has to recover from a compile error in a different project from the one it mutated.
let inline addGeneric (a: ^T) (b: ^T) : ^T = a + b //@ arith=dropped|killed; *=killed

/// Custom operator: apply f twice.
let (|>>) (x: int) (f: int -> int) = f (f x)
let applyTwiceDoubled (n: int) = n |>> (fun x -> x * 2) //@ *=killed

/// Operator overloading on a record.
type Money =
    { Cents: int64 }

    static member (+)(a: Money, b: Money) = { Cents = a.Cents + b.Cents } //@ *=killed
    static member Zero = { Cents = 0L } //@ numlit=killed

let sumMoney (xs: Money list) = List.fold (+) Money.Zero xs //@ arith=dropped|killed; *=killed

[<Measure>]
type cm

/// Units of measure: `w + h`, `w - h` and `w / h` have the wrong unit for the declared
/// return type, so every arithmetic mutant here fails to type-check.
let area (w: float<cm>) (h: float<cm>) : float<cm^2> = w * h //@ *=dropped

/// `2.0 * ...` -> `2.0 / ...` has the wrong unit and doesn't compile; `+` -> `-` does.
let perimeter (w: float<cm>) (h: float<cm>) : float<cm> = 2.0 * (w + h) //@ numlit=killed; arith=dropped|killed; *=killed

let hasFlag (flags: int) (flag: int) = flags &&& flag = flag //@ *=killed
let combineFlags (a: int) (b: int) = a ||| b //@ *=killed
let shiftLeftTwo (n: int) = n <<< 2 //@ *=killed

module Safe =
    open Microsoft.FSharp.Core.Operators.Checked

    /// Checked arithmetic: overflow throws instead of wrapping.
    let add (a: int) (b: int) = a + b //@ *=killed

let average (xs: decimal list) = List.sum xs / decimal (List.length xs) //@ *=killed
let toCents (d: decimal) = int64 (d * 100m) //@ *=killed

/// String `+`: swapping to `-` doesn't compile; swapping operand order does.
let greet (name: string) = "Hello, " + name + "!" //@ arith=dropped; *=killed
