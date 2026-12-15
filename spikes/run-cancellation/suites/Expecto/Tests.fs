/// Six tests of a second each, which fail while the file that CANCEL_FAIL names exists.
module Slow.Tests.Expecto.SlowTests

open Expecto

let private second () =
    System.Threading.Thread.Sleep 1000

    // As a mutant that breaks every test, switched on and off between runs.
    if System.IO.File.Exists(System.Environment.GetEnvironmentVariable "CANCEL_FAIL") then
        failwith "mutated"

let private last () = second ()

[<Tests>]
let tests =
    testSequenced
    <| testList "slow" [
        for i in 1..5 do
            testCase $"t{i}" second

        testCase "t6" last
    ]
