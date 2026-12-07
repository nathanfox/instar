/// Instrumented copy (mutant schemata, written by hand for PoC 1). Ids 30-41; see mutants-fs.json.
/// Several mutants never terminate: 33, 35 and 37 overflow the stack, 38 loops forever.
module EdgeCases.Core.Loops

open Instar

let rec factorial (n: int) =
    if (if MutantControl.On 30 then n < 1 elif MutantControl.On 31 then n > 1 else n <= 1) then 1
    else (if MutantControl.On 32 then n / factorial (if MutantControl.On 33 then n + 1 else n - 1)
          else n * factorial (if MutantControl.On 33 then n + 1 else n - 1))

let rec isEven (n: int) = if (if MutantControl.On 34 then n <> 0 else n = 0) then true else isOdd (if MutantControl.On 35 then n + 1 else n - 1)
and isOdd (n: int) = if (if MutantControl.On 36 then n <> 0 else n = 0) then false else isEven (if MutantControl.On 37 then n + 1 else n - 1)

let digitSum (n: int) =
    let mutable rest = abs n
    let mutable sum = 0

    while (if MutantControl.On 38 then rest >= 0 else rest > 0) do
        sum <- (if MutantControl.On 39 then sum - rest % 10 else sum + rest % 10)
        rest <- (if MutantControl.On 40 then rest * 10 else rest / 10)

    sum

let sumTo (n: int) =
    let mutable s = 0

    for i in 1..n do
        s <- (if MutantControl.On 41 then s - i else s + i)

    s

let reverseString (s: string) =
    let chars = s.ToCharArray()
    let mutable result = ""

    for i = (if MutantControl.On 42 then chars.Length + 1 else chars.Length - 1) downto 0 do
        result <- result + string chars.[i]

    result
