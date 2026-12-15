/// Five tests of a second each, and one that can hang: when does each result reach the client?
module Slow.Tests.XunitV3.SlowTests

open Xunit

let private second () = System.Threading.Thread.Sleep 1000

/// Spins for ever with STREAM_HANG set, as a mutated loop does; otherwise takes a second like the others.
let private last () =
    if isNull (System.Environment.GetEnvironmentVariable "STREAM_HANG") then
        second ()
    else
        while true do
            ()

[<Fact>]
let ``t1`` () = second ()

[<Fact>]
let ``t2`` () = second ()

[<Fact>]
let ``t3`` () = second ()

[<Fact>]
let ``t4`` () = second ()

[<Fact>]
let ``t5`` () = second ()

[<Fact>]
let ``t6`` () = last ()
