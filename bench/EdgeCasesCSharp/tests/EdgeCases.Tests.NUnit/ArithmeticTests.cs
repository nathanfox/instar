using EdgeCases.Core;
using NUnit.Framework;

namespace EdgeCases.Tests.NUnit;

public class ArithmeticTests
{
    [Test] public void Add() => Assert.That(Arithmetic.Add(2, 3), Is.EqualTo(5));
    [Test] public void Subtract() => Assert.That(Arithmetic.Subtract(5, 3), Is.EqualTo(2));
    [Test] public void Multiply() => Assert.That(Arithmetic.Multiply(6, 3), Is.EqualTo(18));
    [Test] public void Divide() => Assert.That(Arithmetic.Divide(12, 3), Is.EqualTo(4));
    [Test] public void Remainder() => Assert.That(Arithmetic.Remainder(7, 3), Is.EqualTo(1));

    [Test]
    public void IsPositive()
    {
        Assert.That(Arithmetic.IsPositive(5), Is.True);
        Assert.That(Arithmetic.IsPositive(0), Is.False);
        Assert.That(Arithmetic.IsPositive(-3), Is.False);
    }

    [Test]
    public void Clamp()
    {
        Assert.That(Arithmetic.Clamp(0, 10, -5), Is.EqualTo(0));
        Assert.That(Arithmetic.Clamp(0, 10, 15), Is.EqualTo(10));
        Assert.That(Arithmetic.Clamp(0, 10, 5), Is.EqualTo(5));
    }
}
