/// Six tests of a second each, which fail while the file that CANCEL_FAIL names exists.
module Slow.Tests.FsCheck.SlowTests

open FsCheck.Xunit

let private second () =
    System.Threading.Thread.Sleep 1000

    // As a mutant that breaks every test, switched on and off between runs.
    if System.IO.File.Exists(System.Environment.GetEnvironmentVariable "CANCEL_FAIL") then
        failwith "mutated"

let private last () = second ()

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
