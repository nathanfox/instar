using EdgeCases.Core;
using NUnit.Framework;

namespace EdgeCases.Tests.NUnit;

public class LoopsTests
{
    [TestCase(0, 1)] [TestCase(1, 1)] [TestCase(5, 120)]
    public void Factorial(int n, int expected) => Assert.That(Loops.Factorial(n), Is.EqualTo(expected));

    [TestCase(3, 6)] [TestCase(0, 0)]
    public void SumTo(int n, int expected) => Assert.That(Loops.SumTo(n), Is.EqualTo(expected));

    [TestCase(3, 3)] [TestCase(0, 1)]
    public void CountDown(int from, int expected) => Assert.That(Loops.CountDown(from), Is.EqualTo(expected));

    [Test]
    public void EvenOdd()
    {
        Assert.That(Loops.IsEven(4), Is.True);
        Assert.That(Loops.IsEven(3), Is.False);
        Assert.That(Loops.IsOdd(3), Is.True);
        Assert.That(Loops.IsOdd(4), Is.False);
    }

    [Test]
    public void FindIndex()
    {
        Assert.That(Loops.FindIndex([5, 7, 9], 7), Is.EqualTo(1));
        Assert.That(Loops.FindIndex([5, 7, 9], 4), Is.EqualTo(-1));
    }

    [TestCase(12, 8, 4)] [TestCase(7, 0, 7)]
    public void Gcd(int a, int b, int expected) => Assert.That(Loops.Gcd(a, b), Is.EqualTo(expected));
}
