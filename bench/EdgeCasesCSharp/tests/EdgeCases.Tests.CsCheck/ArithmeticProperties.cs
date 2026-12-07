using CsCheck;
using EdgeCases.Core;
using Xunit;

namespace EdgeCases.Tests.CsCheck;

public class ArithmeticProperties
{
    static readonly Gen<int> Small = Gen.Int[-1000, 1000];
    static readonly Gen<int> NonZero = Gen.Int[1, 100];

    [Fact] public void Add() => Gen.Select(Small, Small).Sample(t => Assert.Equal(t.Item1 + t.Item2, Arithmetic.Add(t.Item1, t.Item2)));
    [Fact] public void Subtract() => Gen.Select(Small, Small).Sample(t => Assert.Equal(t.Item1 - t.Item2, Arithmetic.Subtract(t.Item1, t.Item2)));
    [Fact] public void Multiply() => Gen.Select(Small, Small).Sample(t => Assert.Equal(t.Item1 * t.Item2, Arithmetic.Multiply(t.Item1, t.Item2)));
    [Fact] public void Divide() => Gen.Select(Small, NonZero).Sample(t => Assert.Equal(t.Item1 / t.Item2, Arithmetic.Divide(t.Item1, t.Item2)));
    [Fact] public void Remainder() => Gen.Select(Small, NonZero).Sample(t => Assert.Equal(t.Item1 % t.Item2, Arithmetic.Remainder(t.Item1, t.Item2)));
    [Fact] public void IsPositive() => Gen.Int[-5, 5].Sample(n => Assert.Equal(n > 0, Arithmetic.IsPositive(n)));
    [Fact] public void Clamp() => Gen.Int[-20, 20].Sample(n => Assert.Equal(Math.Clamp(n, 0, 10), Arithmetic.Clamp(0, 10, n)));
}
