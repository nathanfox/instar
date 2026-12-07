using EdgeCases.Core;
using NUnit.Framework;

namespace EdgeCases.Tests.NUnit;

public class RareTests
{
    [Test] public void ModeIsDebug() => Assert.That(Rare.Mode, Is.EqualTo("debug"));

    [Test]
    public void ExpressionTree()
    {
        var isSmall = Rare.IsSmall().Compile();
        Assert.That(isSmall(9), Is.True);
        Assert.That(isSmall(10), Is.False);
    }

    [Test] public void LocalFunction() => Assert.That(Rare.TwicePlusOne(4), Is.EqualTo(9));
    [Test] public void Internal() => Assert.That(Rare.Hidden(5), Is.EqualTo(4));
    [Test] public void NameLength() => Assert.That(Rare.NameLength(), Is.EqualTo(4));
    [Test] public void GeneratedRegex() => Assert.That(Rare.IsWord("abc"), Is.True);

    [TestCase("ABC", true)] [TestCase("AB", false)] [TestCase("ABCD", false)]
    [TestCase("abc", false)] [TestCase("xABC", false)] [TestCase("ABCx", false)]
    public void IsCode(string s, bool expected) => Assert.That(Rare.IsCode(s), Is.EqualTo(expected));
}
