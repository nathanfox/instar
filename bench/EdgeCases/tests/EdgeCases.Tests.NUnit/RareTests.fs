module EdgeCases.Tests.NUnit.RareTests

open NUnit.Framework
open EdgeCases.Core.Rare

[<Test>]
let ``build label matches configuration`` () =
#if DEBUG
    Assert.That(buildLabel (), Is.EqualTo "debug")
#else
    Assert.That(buildLabel (), Is.EqualTo "release")
#endif

[<Test>]
let ``quotation evaluates`` () = Assert.That(evalDouble 5, Is.EqualTo 10)

[<Test>]
let ``internal function via InternalsVisibleTo`` () = Assert.That(scaleInternal 4, Is.EqualTo 12)

[<Test>]
let ``public wrapper`` () = Assert.That(publicScale 4, Is.EqualTo 13)
