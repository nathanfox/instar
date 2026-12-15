/// Five tests of a second each, and one that can hang: when does each result reach the client?
module Slow.Tests.NUnit.SlowTests

open NUnit.Framework

let private second () = System.Threading.Thread.Sleep 1000

/// Spins for ever with STREAM_HANG set, as a mutated loop does; otherwise takes a second like the others.
let private last () =
    if isNull (System.Environment.GetEnvironmentVariable "STREAM_HANG") then
        second ()
    else
        while true do
            ()

[<Test>]
let ``t1`` () = second ()

[<Test>]
let ``t2`` () = second ()

[<Test>]
let ``t3`` () = second ()

[<Test>]
let ``t4`` () = second ()

[<Test>]
let ``t5`` () = second ()

[<Test>]
let ``t6`` () = last ()
