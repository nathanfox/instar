using EdgeCases.Multi;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace EdgeCases.Tests.MSTest;

[TestClass]
public class MultiTests
{
    [TestMethod] public void Runtime() => Assert.AreEqual("net10", Platform.Runtime);
    [TestMethod] public void Double() => Assert.AreEqual(8, Platform.Double(4));
}
