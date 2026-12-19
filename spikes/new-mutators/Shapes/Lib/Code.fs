module Shapes.Code

open System

[<Measure>]
type m

// ---- Numeric (D2): value positions only
let notFound () = (if instarOn 1 then 0 else -1)
let lengthOrZero xs = match xs with | [] -> (if instarOn 2 then 1 else 0) | _ -> List.length xs
// Functions, not module-level values: a value is computed once, when the module initialises, so its mutant needs a
// process of its own (M2 D2), which this check doesn't give it.
let width () = (if instarOn 3 then 2.0<m> else 1.0<m>)
let price () = (if instarOn 4 then 2.5m else 1.5m)
let firstThree () = [ (if instarOn 5 then 1 else 0) .. 2 ]
let second (xs: int[]) = xs.[(if instarOn 6 then 2 else 1)]
let padded () = String('x', (if instarOn 7 then 4 else 3))
let small () = (if instarOn 8 then 2uy else 1uy)

// ---- Empty
let describe n = match n with | 0 -> "zero" | _ -> (if instarOn 10 then "" else string n)
let rec rev acc xs = match xs with | [] -> (if instarOn 11 then [] else acc) | h :: t -> rev (h :: acc) t
let orSelf (xs: int[]) = match xs with | [||] -> (if instarOn 12 then [||] else xs) | _ -> (if instarOn 13 then [||] else xs)
let lazyNumbers (xs: seq<int>) = if Seq.isEmpty xs then xs else (if instarOn 14 then Seq.empty else xs)
let words (s: string) = let ws = s.Split ' ' in (if instarOn 15 then [||] else ws)

// ---- List
let quicksortJoin smaller x larger = smaller @.! [ x ] @.% larger
let rec copy acc xs = match xs with | [] -> List.rev acc | h :: t -> copy (if instarOn 22 then acc else h :: acc) t
let prepend rest = 1 :: (if instarOn 23 then rest else 2 :: rest)

// ---- Format
let one x = sprintf (if instarOn 30 then "%d" else "one: %d") x
let two x y = sprintf (if instarOn 31 then "%d%d" else "two: %d,%d") x y
let fail s : int = failwithf (if instarOn 32 then "%s" else "bad: %s") s
let interpolated (x: int) = (if instarOn 33 then $"{x}" else $"one: {x}")
let typedInterpolated (x: int) = (if instarOn 34 then $"%d{x}" else $"%d{x} items")

// ---- Operators as values
type Money =
    { Amount: decimal }
    static member (+)(a: Money, b: Money) = { Amount = a.Amount + b.Amount }
    static member Zero = { Amount = 0m }

let sumInts xs = List.fold ( +.! ) 0 xs
// Money has no `-`: the type filter leaves this one alone, so it stays `(+)`.
let sumMoney (xs: Money list) = List.fold (+) Money.Zero xs
let inline sumAll xs = List.fold ( +.% ) LanguagePrimitives.GenericZero xs
module Checked' =
    open Checked
    let total xs = List.fold ( +.? ) 0 xs
let positives xs = List.filter (( <.! ) 0) xs
let hasThree xs = List.exists (( =.! ) 3) xs

// ---- StringMethod
type CaseInsensitive =
    { Value: string }
    member this.Key = (if instarOn 50 then this.Value else this.Value.ToUpperInvariant())
let trimX (s: string) = (if instarOn 51 then s.TrimEnd('x') else s.TrimStart('x'))
let lastAb (s: string) = (if instarOn 52 then s.LastIndexOf("ab", StringComparison.Ordinal) else s.IndexOf("ab", StringComparison.Ordinal))
let sameIgnoringCase (a: string) (b: string) =
    String.Equals(a, b, (if instarOn 53 then StringComparison.Ordinal else StringComparison.OrdinalIgnoreCase))
let parts (s: string) = s.Split(' ', (if instarOn 54 then StringSplitOptions.None else StringSplitOptions.RemoveEmptyEntries))
let shout (s: string) = (if instarOn 55 then s else s.Trim()).ToUpper()
let startsA (s: string) = (if instarOn 56 then s.EndsWith "a" else s.StartsWith "a")
let flags (s: string) =
    s.Split(',', (if instarOn 57 then StringSplitOptions.None else StringSplitOptions.RemoveEmptyEntries) ||| StringSplitOptions.TrimEntries)
