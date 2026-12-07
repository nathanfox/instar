module EdgeCases.Tests.Expecto.ArithmeticTests

open Expecto
open EdgeCases.Core.Arithmetic

[<Tests>]
let tests =
    testList "Arithmetic" [
        test "add" { Expect.equal (add 2 3) 5 "" }
        test "subtract" { Expect.equal (subtract 7 2) 5 "" }
        test "multiply" { Expect.equal (multiply 3 4) 12 "" }
        test "divide" { Expect.equal (divide 12 4) 3 "" }
        test "remainder" { Expect.equal (remainder 7 3) 1 "" }
        test "isPositive" {
            Expect.isFalse (isPositive 0) "0"
            Expect.isTrue (isPositive 1) "1"
            Expect.isFalse (isPositive -1) "-1"
        }
        test "clamp" {
            for n, expected in [ -1, 0; 0, 0; 5, 5; 10, 10; 11, 10 ] do
                Expect.equal (clamp 0 10 n) expected (string n)
        }
    ]
