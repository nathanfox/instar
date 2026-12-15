/// Five tests of a second each, and one that can hang: when does each result reach the client?
module Slow.Tests.Expecto.SlowTests

open Expecto

let private second () = System.Threading.Thread.Sleep 1000

/// Spins for ever with STREAM_HANG set, as a mutated loop does; otherwise takes a second like the others.
let private last () =
    if isNull (System.Environment.GetEnvironmentVariable "STREAM_HANG") then
        second ()
    else
        while true do
            ()

[<Tests>]
let tests =
    testSequenced
    <| testList "slow" [
        for i in 1..5 do
            testCase $"t{i}" second

        testCase "t6" last
    ]
