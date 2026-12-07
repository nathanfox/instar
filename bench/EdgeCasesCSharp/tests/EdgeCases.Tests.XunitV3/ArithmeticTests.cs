using EdgeCases.Core;
using Xunit;

namespace EdgeCases.Tests.XunitV3;

public class ArithmeticTests
{
    [Fact] public void Add() => Assert.Equal(5, Arithmetic.Add(2, 3));
    [Fact] public void Subtract() => Assert.Equal(2, Arithmetic.Subtract(5, 3));
    [Fact] public void Multiply() => Assert.Equal(18, Arithmetic.Multiply(6, 3));
    [Fact] public void Divide() => Assert.Equal(4, Arithmetic.Divide(12, 3));
    [Fact] public void Remainder() => Assert.Equal(1, Arithmetic.Remainder(7, 3));

    [Fact]
    public void IsPositive()
    {
        Assert.True(Arithmetic.IsPositive(5));
        Assert.False(Arithmetic.IsPositive(0));
        Assert.False(Arithmetic.IsPositive(-3));
    }

    [Fact]
    public void Clamp()
    {
        Assert.Equal(0, Arithmetic.Clamp(0, 10, -5));
        Assert.Equal(10, Arithmetic.Clamp(0, 10, 15));
        Assert.Equal(5, Arithmetic.Clamp(0, 10, 5));
    }
}
