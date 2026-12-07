module EdgeCases.Tests.Expecto.CollectionsTests

open Expecto
open EdgeCases.Core.Collections

let items = [ 1, "a"; 2, "b"; 3, "c" ]

[<Tests>]
let tests =
    testList "Collections" [
        // Planted gap: 100 itself is never tested.
        test "bigOnes" { Expect.equal (bigOnes [ 50; 150; 200 ]) [ 150; 200 ] "" }
        test "anyNegative" {
            Expect.isTrue (anyNegative [ 1; -1 ]) "has negative"
            Expect.isFalse (anyNegative [ 1; 2 ]) "positive"
            Expect.isFalse (anyNegative [ 0; 3 ]) "zero"
        }
        test "allEven" {
            Expect.isTrue (allEven [ 2; 4 ]) "even"
            Expect.isFalse (allEven [ 2; 3 ]) "mixed"
        }
        test "min and max" {
            Expect.equal (smallest [ 3; 1; 2 ]) 1 "min"
            Expect.equal (largest [ 3; 1; 2 ]) 3 "max"
        }
        test "head and last" {
            Expect.equal (firstItem [ "a"; "b"; "c" ]) "a" "head"
            Expect.equal (lastItem [ "a"; "b"; "c" ]) "c" "last"
        }
        test "sorting" {
            Expect.equal (ascending [ 3; 1; 2 ]) [ 1; 2; 3 ] "asc"
            Expect.equal (descending [ 3; 1; 2 ]) [ 3; 2; 1 ] "desc"
        }
        test "paging" {
            Expect.equal (page 1 2 [ 1..10 ]) [ 3; 4 ] "middle page"
            Expect.equal (page 3 3 [ 1..10 ]) [ 10 ] "short last page"
        }
        test "findById" {
            Expect.equal (findById 2 items) (Some(2, "b")) "found"
            Expect.equal (findById 9 items) None "missing"
        }
        test "countWhere" { Expect.equal (countWhere (fun x -> x > 2) [ 1; 2; 3; 4; 5 ]) 3 "" } // asymmetric, so an inverted predicate shows
        test "total" { Expect.equal (total [| 1.5; 2.5 |]) 4.0 "" }
    ]
