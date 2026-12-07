using EdgeCases.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace EdgeCases.Tests.MSTest;

[TestClass]
public class InitTests
{
    [TestMethod] public void Threshold() => Assert.AreEqual(42, Init.Threshold);
    [TestMethod] public void StartCount() => Assert.AreEqual(30, Init.StartCount);
    [TestMethod] public void Banner() => Assert.AreEqual("EdgeCases 1.0", Init.GetBanner());

    // Planted gap: no test uses exactly the threshold.
    [TestMethod]
    public void AboveThreshold()
    {
        Assert.IsTrue(Init.AboveThreshold(50));
        Assert.IsFalse(Init.AboveThreshold(10));
    }

    [TestMethod]
    public void NextIncrementsByOne()
    {
        var a = Init.Next();
        var b = Init.Next();
        Assert.AreEqual(1, b - a);
    }
}
