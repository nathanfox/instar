/// Each check: a shape, its mutant id, and what it gives with no mutant active and with that mutant active.
module Shapes.Run

open System
open Shapes
open Shapes.Code

let show (f: unit -> obj) =
    try
        sprintf "%A" (f ())
    with e ->
        e.GetType().Name

let checks: (string * int * (unit -> obj) * string * string) list =
    [
        // Numeric
        "-1 to 0", 1, (fun () -> box (notFound ())), "-1", "0"
        "0 to 1 in a match arm", 2, (fun () -> box (lengthOrZero [])), "0", "1"
        "1.0<m> to 2.0<m>", 3, (fun () -> box (width ())), "1.0", "2.0"
        "1.5m to 2.5m", 4, (fun () -> box (price ())), "1.5M", "2.5M"
        "range bound", 5, (fun () -> box (firstThree ())), "[0; 1; 2]", "[1; 2]"
        "index", 6, (fun () -> box (second [| 10; 20; 30 |])), "20", "30"
        "constructor argument", 7, (fun () -> box (padded ())), "\"xxx\"", "\"xxxx\""
        "1uy to 2uy", 8, (fun () -> box (small ())), "1uy", "2uy"
        // Empty
        "string n to \"\"", 10, (fun () -> box (describe 7)), "\"7\"", "\"\""
        "acc to [] (list)", 11, (fun () -> box (rev [] [ 1; 2 ])), "[2; 1]", "[]"
        "xs to [||] (array)", 13, (fun () -> box (orSelf [| 1 |])), "[|1|]", "[||]"
        "xs to Seq.empty", 14, (fun () -> box (List.ofSeq (lazyNumbers [ 1 ]))), "[1]", "[]"
        "words to [||] (string array)", 15, (fun () -> box (words "a b")), "[|\"a\"; \"b\"|]", "[||]"
        // List
        "a @ b to a", 20, (fun () -> box (quicksortJoin [ 1 ] 2 [ 3 ])), "[1; 2; 3]", "[1]"
        "a @ b to b", 21, (fun () -> box (quicksortJoin [ 1 ] 2 [ 3 ])), "[1; 2; 3]", "[2; 3]"
        "inner @ to its left", 24, (fun () -> box (quicksortJoin [ 1 ] 2 [ 3 ])), "[1; 2; 3]", "[1; 2]"
        "h :: acc to acc", 22, (fun () -> box (copy [] [ 1; 2 ])), "[1; 2]", "[]"
        "inner :: of a chain to its tail", 23, (fun () -> box (prepend [ 3 ])), "[1; 2; 3]", "[1; 3]"
        // Format
        "\"one: %d\" to \"%d\"", 30, (fun () -> box (one 5)), "\"one: 5\"", "\"5\""
        "\"two: %d,%d\" to \"%d%d\"", 31, (fun () -> box (two 1 2)), "\"two: 1,2\"", "\"12\""
        "failwithf's text removed", 32, (fun () -> box (try fail "x" with e -> e.Message.Length)), "6", "1"
        "interpolated text removed", 33, (fun () -> box (interpolated 9)), "\"one: 9\"", "\"9\""
        "typed interpolated text removed", 34, (fun () -> box (typedInterpolated 9)), "\"9 items\"", "\"9\""
        // Operators as values
        "(+) to (-) at int", 40, (fun () -> box (sumInts [ 1; 2; 3 ])), "6", "-6"
        "(+) left alone on Money", 0, (fun () -> box (sumMoney [ { Amount = 1m }; { Amount = 2m } ]).Amount), "3M", "3M"
        "(+) in an inline generic function, at int", 41, (fun () -> box (sumAll [ 1; 2 ])), "3", "-3"
        "(+) in an inline generic function, at float", 41, (fun () -> box (sumAll [ 1.5; 2.5 ])), "4.0", "-4.0"
        "(+) under open Checked still checks overflow", 0, (fun () -> box (Checked'.total [ Int32.MaxValue; 1 ])), "OverflowException", "OverflowException"
        "(+) to (-) under open Checked", 42, (fun () -> box (Checked'.total [ 1; 2 ])), "3", "-3"
        "((<) 0) to ((<=) 0)", 43, (fun () -> box (positives [ 0; 1 ])), "[1]", "[0; 1]"
        "((<) 0) to ((>=) 0)", 44, (fun () -> box (positives [ 0; 1 ])), "[1]", "[0]"
        "((=) 3) to ((<>) 3)", 45, (fun () -> box (hasThree [ 3 ])), "true", "false"
        // StringMethod
        "ToUpperInvariant() removed", 50, (fun () -> box ({ Value = "ab" }.Key)), "\"AB\"", "\"ab\""
        "TrimStart to TrimEnd", 51, (fun () -> box (trimX "xax")), "\"ax\"", "\"xa\""
        "IndexOf to LastIndexOf (with StringComparison)", 52, (fun () -> box (lastAb "abab")), "0", "2"
        "OrdinalIgnoreCase to Ordinal", 53, (fun () -> box (sameIgnoringCase "a" "A")), "true", "false"
        "RemoveEmptyEntries to None", 54, (fun () -> box (parts "a  b")), "[|\"a\"; \"b\"|]", "[|\"a\"; \"\"; \"b\"|]"
        "Trim() removed in a chain", 55, (fun () -> box (shout " a ")), "\"A\"", "\" A \""
        "StartsWith to EndsWith (no parentheses)", 56, (fun () -> box (startsA "ab")), "true", "false"
        "one flag of two to None", 57, (fun () -> box (flags "a, ,b")), "[|\"a\"; \"b\"|]", "[|\"a\"; \"\"; \"b\"|]"
    ]

[<EntryPoint>]
let main _ =
    let mutable wrong = 0

    printfn "| Shape | Mutant | No mutant | Mutant active | Result |"
    printfn "|---|---|---|---|---|"

    for name, id, f, off, on in checks do
        Switch.active <- 0
        let gotOff = show f
        Switch.active <- (if id = 0 then -1 else id)
        let gotOn = show f
        Switch.active <- 0
        let ok = gotOff = off && gotOn = on
        if not ok then wrong <- wrong + 1
        let cell (s: string) = s.Replace("|", "\\|")
        printfn "| %s | %s | `%s` | `%s` | %s |" name (if id = 0 then "none" else string id) (cell gotOff) (cell gotOn) (if ok then "as expected" else $"**expected `{cell off}` / `{cell on}`**")

    printfn ""
    printfn "%d of %d as expected" (checks.Length - wrong) checks.Length
    if wrong = 0 then 0 else 1
