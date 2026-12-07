using EdgeCases.Core;
using Xunit;

namespace EdgeCases.Tests.XunitV3;

public class PatternsTests
{
    [Fact]
    public void Sign()
    {
        Assert.Equal("negative", Patterns.Sign(-5));
        Assert.Equal("negative", Patterns.Sign(-1));
        Assert.Equal("zero", Patterns.Sign(0));
        Assert.Equal("positive", Patterns.Sign(7));
    }

    [Theory]
    [InlineData('0', true)] [InlineData('5', true)] [InlineData('9', true)]
    [InlineData('a', true)] [InlineData('q', true)] [InlineData('z', true)]
    [InlineData('/', false)] [InlineData(':', false)] [InlineData('`', false)]
    [InlineData('{', false)] [InlineData('A', false)] [InlineData('!', false)]
    public void IsDigitOrLower(char c, bool expected) => Assert.Equal(expected, Patterns.IsDigitOrLower(c));

    [Fact]
    public void IsNull()
    {
        Assert.True(Patterns.IsNull(null));
        Assert.False(Patterns.IsNull(1));
    }

    // Planted gap: no test uses exactly 100.
    [Fact]
    public void Shape()
    {
        Assert.Equal("int", Patterns.Shape(5));
        Assert.Equal("big int", Patterns.Shape(500));
        Assert.Equal("empty string", Patterns.Shape(""));
        Assert.Equal("string 3", Patterns.Shape("abc"));
        Assert.Equal("other", Patterns.Shape(2.5));
    }

    [Fact]
    public void Head()
    {
        Assert.Equal(-1, Patterns.Head([]));
        Assert.Equal(4, Patterns.Head([4, 5]));
    }

    [Fact]
    public void IsAdult()
    {
        Assert.True(Patterns.IsAdult(new Person("a", 20)));
        Assert.True(Patterns.IsAdult(new Person("b", 18)));
        Assert.False(Patterns.IsAdult(new Person("c", 17)));
    }
}
