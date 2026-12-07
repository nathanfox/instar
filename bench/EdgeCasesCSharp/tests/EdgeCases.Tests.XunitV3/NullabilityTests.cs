using EdgeCases.Core;
using Xunit;

namespace EdgeCases.Tests.XunitV3;

public class NullabilityTests
{
    [Fact]
    public void DisplayName()
    {
        Assert.Equal("nick", Nullability.DisplayName("nick", "name"));
        Assert.Equal("name", Nullability.DisplayName(null, "name"));
    }

    [Fact]
    public void ParseOrNull()
    {
        Assert.Equal(42, Nullability.ParseOrNull("42"));
        Assert.Null(Nullability.ParseOrNull("x"));
    }

    [Fact]
    public void LengthOrZero()
    {
        Assert.Equal(3, Nullability.LengthOrZero("abc"));
        Assert.Equal(0, Nullability.LengthOrZero(null));
    }

    [Fact]
    public void ValueOr()
    {
        Assert.Equal(5, Nullability.ValueOr(5, 0));
        Assert.Equal(9, Nullability.ValueOr(null, 9));
    }

    [Fact]
    public void Describe()
    {
        Assert.Equal("value 3", Nullability.Describe(3));
        Assert.Equal("none", Nullability.Describe(null));
    }

    [Fact]
    public void EnsureName()
    {
        Assert.Equal("anonymous", Nullability.EnsureName(null));
        Assert.Equal("bob", Nullability.EnsureName("bob"));
    }

    // Planted gap: the error message isn't checked.
    [Fact]
    public void Parse()
    {
        var ok = Nullability.Parse("12");
        Assert.True(ok.IsOk);
        Assert.Equal(12, ok.Value);
        Assert.False(Nullability.Parse("x").IsOk);
    }
}
