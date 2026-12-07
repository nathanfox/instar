module EdgeCases.Tests.NUnit.SigTests

open NUnit.Framework
open EdgeCases.Sig.Text

[<Test>]
let ``normalize`` () = Assert.That(normalize "  Hello   World ", Is.EqualTo "hello world")

[<Test>]
let ``score`` () =
    Assert.That(score "hat", Is.EqualTo 5)
    Assert.That(score "A", Is.EqualTo 3)
    Assert.That(score "", Is.EqualTo 0)
