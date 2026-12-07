using EdgeCases.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace EdgeCases.Tests.MSTest;

[TestClass]
public class ArithmeticTests
{
    [TestMethod] public void Add() => Assert.AreEqual(5, Arithmetic.Add(2, 3));
    [TestMethod] public void Subtract() => Assert.AreEqual(2, Arithmetic.Subtract(5, 3));
    [TestMethod] public void Multiply() => Assert.AreEqual(18, Arithmetic.Multiply(6, 3));
    [TestMethod] public void Divide() => Assert.AreEqual(4, Arithmetic.Divide(12, 3));
    [TestMethod] public void Remainder() => Assert.AreEqual(1, Arithmetic.Remainder(7, 3));

    [TestMethod]
    public void IsPositive()
    {
        Assert.IsTrue(Arithmetic.IsPositive(5));
        Assert.IsFalse(Arithmetic.IsPositive(0));
        Assert.IsFalse(Arithmetic.IsPositive(-3));
    }

    [TestMethod]
    public void Clamp()
    {
        Assert.AreEqual(0, Arithmetic.Clamp(0, 10, -5));
        Assert.AreEqual(10, Arithmetic.Clamp(0, 10, 15));
        Assert.AreEqual(5, Arithmetic.Clamp(0, 10, 5));
    }
}
