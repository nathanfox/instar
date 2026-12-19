// M6 T1: what the typed tree records at the new mutators' sites. Run with: Count typed probe.fsx
module Probe

type Money =
    { Amount: decimal }
    static member (+)(a: Money, b: Money) = { Amount = a.Amount + b.Amount }
    static member Zero = { Amount = 0m }

// ---- operators as values (lines 10-16)
let sumMoney (xs: Money list) = List.fold (+) Money.Zero xs
let sumInts xs = List.fold (+) 0 xs
let inline sumAll xs = List.fold (+) LanguagePrimitives.GenericZero xs
let joined = List.reduce (+) [ "a"; "b" ]
let positive = List.filter ((<) 0) [ -1; 2 ]
module Checked' =
    open Checked
    let total xs = List.fold (+) 0 xs

// ---- string methods (lines 20-24)
let up (s: string) = s.ToUpperInvariant()
let trimmed (s: string) = s.Trim().TrimStart('x')
let idx (s: string) = s.IndexOf('a'), s.IndexOf("ab", System.StringComparison.Ordinal)
let starts (s: string) = s.StartsWith "a"
let notString (sb: System.Text.StringBuilder) = sb.Append("x").ToString()

// ---- Empty (lines 27-30)
let rec rev acc xs = match xs with | [] -> acc | h :: t -> rev (h :: acc) t
let arr (xs: int[]) = match xs with | [||] -> xs | _ -> xs
let sq (xs: seq<int>) = if Seq.isEmpty xs then xs else xs
let split (s: string) = let words = s.Split ' ' in words

// ---- List (lines 33-34)
let appended a b = a @ b
let consed h t = h :: t
