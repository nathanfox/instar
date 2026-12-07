/// Instrumented copy (mutant schemata, written by hand for PoC 1). Ids 1-11; see mutants-fs.json.
module EdgeCases.Core.Arithmetic

open Instar

let add (a: int) (b: int) = if MutantControl.On 1 then a - b else a + b
let subtract (a: int) (b: int) = if MutantControl.On 2 then a + b else a - b
let multiply (a: int) (b: int) = if MutantControl.On 3 then a / b else a * b
let divide (a: int) (b: int) = if MutantControl.On 4 then a * b else a / b
let remainder (a: int) (b: int) = if MutantControl.On 5 then a * b else a % b
let isPositive (n: int) = if MutantControl.On 6 then n >= 0 elif MutantControl.On 7 then n < 0 else n > 0

let clamp (lo: int) (hi: int) (n: int) =
    if (if MutantControl.On 8 then n <= lo elif MutantControl.On 9 then n > lo else n < lo) then lo
    elif (if MutantControl.On 10 then n >= hi elif MutantControl.On 11 then n < hi else n > hi) then hi
    else n
