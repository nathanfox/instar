using EdgeCases.Core;
using Xunit;

namespace EdgeCases.Tests.XunitV3;

public class LayoutTests
{
    [Fact] public void OddTensTotal() => Assert.Equal(90, Layout.OddTensTotal([1, 2, 3, 4, 5]));
    [Fact] public void MakeAdder() => Assert.Equal(14, Layout.MakeAdder(3)(4));
    [Fact] public void Report() => Assert.Equal("ann: 7 points", Layout.Report("ann", 7));
    [Fact] public void DataPath() => Assert.Equal(@"C:\data\x.txt", Layout.DataPath("x.txt"));

    // Planted gap: no test uses exactly 70.
    [Theory]
    [InlineData(95, "A")] [InlineData(90, "A")]
    [InlineData(85, "B")] [InlineData(80, "B")]
    [InlineData(75, "C")] [InlineData(50, "F")]
    public void Grade(int score, string expected) => Assert.Equal(expected, Layout.Grade(score));

    [Theory]
    [InlineData(0, "weekend")] [InlineData(6, "weekend")] [InlineData(3, "weekday")]
    public void DayKind(int day, string expected) => Assert.Equal(expected, Layout.DayKind(day));
}
