using EdgeCases.Core;

namespace EdgeCases.Tests.TUnit;

public class ArithmeticTests
{
    [Test] public async Task Add() => await Assert.That(Arithmetic.Add(2, 3)).IsEqualTo(5);
    [Test] public async Task Subtract() => await Assert.That(Arithmetic.Subtract(5, 3)).IsEqualTo(2);
    [Test] public async Task Multiply() => await Assert.That(Arithmetic.Multiply(6, 3)).IsEqualTo(18);
    [Test] public async Task Divide() => await Assert.That(Arithmetic.Divide(12, 3)).IsEqualTo(4);
    [Test] public async Task Remainder() => await Assert.That(Arithmetic.Remainder(7, 3)).IsEqualTo(1);

    [Test]
    public async Task IsPositive()
    {
        await Assert.That(Arithmetic.IsPositive(5)).IsTrue();
        await Assert.That(Arithmetic.IsPositive(0)).IsFalse();
        await Assert.That(Arithmetic.IsPositive(-3)).IsFalse();
    }

    [Test]
    public async Task Clamp()
    {
        await Assert.That(Arithmetic.Clamp(0, 10, -5)).IsEqualTo(0);
        await Assert.That(Arithmetic.Clamp(0, 10, 15)).IsEqualTo(10);
        await Assert.That(Arithmetic.Clamp(0, 10, 5)).IsEqualTo(5);
    }
}
