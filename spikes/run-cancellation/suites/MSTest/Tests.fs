/// Six tests of a second each, which fail while the file that CANCEL_FAIL names exists.
namespace Slow.Tests.MSTest

open Microsoft.VisualStudio.TestTools.UnitTesting

module Work =
    let second () =
        System.Threading.Thread.Sleep 1000

        // As a mutant that breaks every test, switched on and off between runs.
        if System.IO.File.Exists(System.Environment.GetEnvironmentVariable "CANCEL_FAIL") then
            failwith "mutated"

    let last () = second ()

[<TestClass>]
type Slow() =
    [<TestMethod>]
    member _.T1() = Work.second ()

    [<TestMethod>]
    member _.T2() = Work.second ()

    [<TestMethod>]
    member _.T3() = Work.second ()

    [<TestMethod>]
    member _.T4() = Work.second ()

    [<TestMethod>]
    member _.T5() = Work.second ()

    [<TestMethod>]
    member _.T6() = Work.last ()
