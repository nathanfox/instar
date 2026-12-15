/// Five tests of a second each, and one that can hang: when does each result reach the client?
namespace Slow.Tests.MSTest

open Microsoft.VisualStudio.TestTools.UnitTesting

module Work =
    let second () = System.Threading.Thread.Sleep 1000

    /// Spins for ever with STREAM_HANG set, as a mutated loop does; otherwise takes a second like the others.
    let last () =
        if isNull (System.Environment.GetEnvironmentVariable "STREAM_HANG") then
            second ()
        else
            while true do
                ()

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
