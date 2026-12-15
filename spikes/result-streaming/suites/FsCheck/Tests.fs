/// Five tests of a second each, and one that can hang: when does each result reach the client?
module Slow.Tests.FsCheck.SlowTests

open FsCheck.Xunit

let private second () = System.Threading.Thread.Sleep 1000

/// Spins for ever with STREAM_HANG set, as a mutated loop does; otherwise takes a second like the others.
let private last () =
    if isNull (System.Environment.GetEnvironmentVariable "STREAM_HANG") then
        second ()
    else
        while true do
            ()

[<Property(MaxTest = 1)>]
let ``t1`` () = second ()

[<Property(MaxTest = 1)>]
let ``t2`` () = second ()

[<Property(MaxTest = 1)>]
let ``t3`` () = second ()

[<Property(MaxTest = 1)>]
let ``t4`` () = second ()

[<Property(MaxTest = 1)>]
let ``t5`` () = second ()

[<Property(MaxTest = 1)>]
let ``t6`` () = last ()
