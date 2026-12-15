/// A quick test, which fails while the file that CANCEL_FAIL names exists, beside two that keep a processor busy:
/// do they go on after the run has ended?
module Slow.Tests.NUnitParallel.BesideTests

open NUnit.Framework

let private quick () =
    System.Threading.Thread.Sleep 1000

    if System.IO.File.Exists(System.Environment.GetEnvironmentVariable "CANCEL_FAIL") then
        failwith "mutated"

/// Six seconds of work that can't be interrupted.
let private busy () =
    let watch = System.Diagnostics.Stopwatch.StartNew()

    while watch.ElapsedMilliseconds < 6000L do
        ()

[<assembly: Parallelizable(ParallelScope.All)>]
do ()

[<Test>]
let quickTest () = quick ()

[<Test>]
let busyTest1 () = busy ()

[<Test>]
let busyTest2 () = busy ()
