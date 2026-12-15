/// Six tests of a second each, which fail while the file that CANCEL_FAIL names exists.
module Slow.Tests.XunitV3.SlowTests

open Xunit

let private second () =
    System.Threading.Thread.Sleep 1000

    // As a mutant that breaks every test, switched on and off between runs.
    if System.IO.File.Exists(System.Environment.GetEnvironmentVariable "CANCEL_FAIL") then
        failwith "mutated"

let private last () = second ()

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
