using CsCheck;
using EdgeCases.Core;
using Xunit;

namespace EdgeCases.Tests.CsCheck;

public class PropertiesTests
{
    static readonly Gen<string> Words = Gen.String[Gen.Char['a', 'z'], 1, 12];

    [Fact]
    public void SortAscendingIsOrderedPermutation() =>
        Gen.Int[-100, 100].Array[0, 20].Sample(xs =>
        {
            var sorted = Properties.SortAscending(xs);
            Assert.Equal(xs.OrderBy(x => x), sorted);
        });

    [Fact]
    public void ReverseMovesLastToFirst() =>
        Words.Sample(s =>
        {
            Assert.Equal(s[^1], Properties.Reverse(s)[0]);
            Assert.Equal(s, Properties.Reverse(Properties.Reverse(s)));
        });

    [Fact] public void Abs() => Gen.Int[-1000, 1000].Sample(x => Assert.Equal(Math.Abs(x), Properties.Abs(x)));
    [Fact] public void Max() => Gen.Select(Gen.Int[-50, 50], Gen.Int[-50, 50]).Sample(t => Assert.Equal(Math.Max(t.Item1, t.Item2), Properties.Max(t.Item1, t.Item2)));

    [Fact]
    public void PalindromeOfWordAndItsReverse() =>
        Words.Sample(s => Assert.True(Properties.IsPalindrome(s + new string(s.Reverse().ToArray()))));

    [Fact] public void NotPalindrome() => Assert.False(Properties.IsPalindrome("ab"));
}
