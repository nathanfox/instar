/// Six tests of a second each, which fail while the file that CANCEL_FAIL names exists.
module Slow.Tests.NUnit.SlowTests

open NUnit.Framework

let private second () =
    System.Threading.Thread.Sleep 1000

    // As a mutant that breaks every test, switched on and off between runs.
    if System.IO.File.Exists(System.Environment.GetEnvironmentVariable "CANCEL_FAIL") then
        failwith "mutated"

let private last () = second ()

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
