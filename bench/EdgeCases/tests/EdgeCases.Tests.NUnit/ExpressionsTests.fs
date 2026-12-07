module EdgeCases.Tests.NUnit.ExpressionsTests

open NUnit.Framework
open EdgeCases.Core.Expressions

let listEq (expected: 'a list) (actual: 'a list) =
    Assert.That((actual = expected), Is.True, sprintf "expected %A but got %A" expected actual)

[<Test>]
let ``seq with if`` () = listEq [ 0; 2; 4; 6 ] (evens 6)

[<Test>]
let ``list comprehension`` () = listEq [ 1; 4; 9 ] (squares 3)

// Planted gap: 10 is never in the input.
[<Test>]
let ``implicit yield`` () = listEq [ 20; 30 ] (bigOnly [ 5; 20; 30 ])

[<Test>]
let ``async`` () =
    Assert.That(fetchAsync 3 |> Async.RunSynchronously, Is.EqualTo 30)
    Assert.That(combineAsync 1 2 |> Async.RunSynchronously, Is.EqualTo 30)

[<Test>]
let ``task with loop`` () = Assert.That((sumPositiveTask [ 1; -2; 3 ]).Result, Is.EqualTo 4)

[<Test>]
let ``task with match!`` () =
    Assert.That((firstPositiveDoubled [ -1; 0; 3 ]).Result, Is.EqualTo 6)
    Assert.That((firstPositiveDoubled [ 2; 5 ]).Result, Is.EqualTo 4)
    Assert.That((firstPositiveDoubled []).Result, Is.EqualTo -1)
    Assert.That((firstPositiveDoubled [ -5 ]).Result, Is.EqualTo -1)

[<Test>]
let ``applicative and!`` () =
    Assert.That((makeArea 2 3 = Ok 6), Is.True)
    Assert.That((makeArea 0 3 = Error [ "width must be positive" ]), Is.True)
    Assert.That((makeArea 0 0 = Error [ "width must be positive"; "height must be positive" ]), Is.True)
    Assert.That((makeArea 2 -1 = Error [ "height must be positive" ]), Is.True)

[<Test>]
let ``use disposes after work`` () =
    let log = ResizeArray<string>()
    Assert.That(withTracker log, Is.EqualTo 1)
    listEq [ "working"; "disposed" ] (List.ofSeq log)

[<Test>]
let ``yield!`` () = listEq [ 1; 2; 3 ] (flatten (Node(Leaf 1, Node(Leaf 2, Leaf 3))) |> List.ofSeq)
