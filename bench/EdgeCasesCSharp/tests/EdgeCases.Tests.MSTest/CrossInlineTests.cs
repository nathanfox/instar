using EdgeCases.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace EdgeCases.Tests.MSTest;

[TestClass]
public class CrossInlineTests
{
    [TestMethod] public void AreaOfSquare() => Assert.AreEqual(16, CrossInline.AreaOfSquare(4));

    // Planted gap: never exactly 1 or 100.
    [TestMethod]
    public void ValidScore()
    {
        Assert.IsTrue(CrossInline.ValidScore(50));
        Assert.IsFalse(CrossInline.ValidScore(0));
        Assert.IsFalse(CrossInline.ValidScore(150));
    }

    [TestMethod] public void Quadruple() => Assert.AreEqual(12, CrossInline.Quadruple(3));
}
