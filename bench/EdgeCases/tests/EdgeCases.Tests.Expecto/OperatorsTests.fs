module EdgeCases.Tests.Expecto.OperatorsTests

open System
open Expecto
open EdgeCases.Core.Operators

[<Tests>]
let tests =
    testList "Operators" [
        test "addGeneric works on ints and strings" {
            Expect.equal (addGeneric 2 3) 5 "ints"
            Expect.equal (addGeneric "a" "b") "ab" "strings"
        }
        test "custom operator applies twice" { Expect.equal (applyTwiceDoubled 3) 12 "" }
        test "record operator overloading" {
            Expect.equal (sumMoney [ { Cents = 150L }; { Cents = 250L } ]) { Cents = 400L } ""
        }
        test "operators passed as values" {
            Expect.equal (sumInts [ 1; 2; 3 ]) 6 "sum"
            Expect.equal (positives [ -1; 0; 2 ]) [ 2 ] "positives"
            Expect.equal (countOf 3 [ 3; 1; 3 ]) 2 "count"
        }
        test "units of measure area" { Expect.equal (area 3.0<cm> 4.0<cm>) 12.0<cm^2> "" }
        test "units of measure perimeter" { Expect.equal (perimeter 3.0<cm> 4.0<cm>) 14.0<cm> "" }
        test "bitwise" {
            Expect.isTrue (hasFlag 0b101 0b100) "has"
            Expect.isFalse (hasFlag 0b001 0b100) "has not"
            Expect.equal (combineFlags 0b1010 0b0110) 0b1110 "or"
            Expect.equal (shiftLeftTwo 3) 12 "shift"
        }
        test "checked add" {
            Expect.equal (Safe.add 2 3) 5 "add"
            Expect.throwsT<OverflowException> (fun () -> Safe.add Int32.MaxValue 1 |> ignore) "overflow"
        }
        test "checked total of an operator passed as a value" {
            Expect.equal (Safe.total [ 1; 2 ]) 3 "total"
            Expect.throwsT<OverflowException> (fun () -> Safe.total [ Int32.MaxValue; 1 ] |> ignore) "overflow"
        }
        test "decimal average and cents" {
            Expect.equal (average [ 2m; 4m ]) 3m "average"
            Expect.equal (toCents 1.25m) 125L "cents"
        }
        test "string concat" { Expect.equal (greet "Ann") "Hello, Ann!" "" }
    ]
