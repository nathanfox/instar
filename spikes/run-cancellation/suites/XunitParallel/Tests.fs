/// A quick test, which fails while the file that CANCEL_FAIL names exists, beside two that keep a processor busy:
/// do they go on after the run has ended?
module Slow.Tests.XunitParallel.BesideTests

open Xunit

let private quick () =
    System.Threading.Thread.Sleep 1000

    if System.IO.File.Exists(System.Environment.GetEnvironmentVariable "CANCEL_FAIL") then
        failwith "mutated"

/// Six seconds of work that can't be interrupted.
let private busy () =
    let watch = System.Diagnostics.Stopwatch.StartNew()

    while watch.ElapsedMilliseconds < 6000L do
        ()

// A class each, as xUnit runs classes at once, not the tests in one.
type QuickTests() =
    [<Fact>]
    member _.quick() = quick ()

type Busy1Tests() =
    [<Fact>]
    member _.busy1() = busy ()

type Busy2Tests() =
    [<Fact>]
    member _.busy2() = busy ()
