using System.Text;
using EdgeCases.Core;
using NUnit.Framework;

namespace EdgeCases.Tests.NUnit;

public class AsyncTests
{
    [Test] public async Task DoubleAsync() => Assert.That(await Async.DoubleAsync(4), Is.EqualTo(8));

    [Test]
    public async Task SumAsync() =>
        Assert.That(await Async.SumAsync([Task.FromResult(1), Task.FromResult(2), Task.FromResult(3)]), Is.EqualTo(6));

    [Test] public void Evens() => Assert.That(Async.Evens(4).ToArray(), Is.EqualTo(new[] { 0, 2, 4 }));

    [Test] public void UntilNegative() => Assert.That(Async.UntilNegative([3, 0, -1, 5]).ToArray(), Is.EqualTo(new[] { 3, 0 }));

    // Planted gap: checks the first value and that 1 is included, not the count.
    [Test]
    public async Task CountdownAsync()
    {
        var values = new List<int>();
        await foreach (var v in Async.CountdownAsync(3))
            values.Add(v);
        Assert.That(values[0], Is.EqualTo(3));
        Assert.That(values, Does.Contain(1));
    }

    [Test]
    public async Task ReadAllAsync()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("  hi  "));
        Assert.That(await Async.ReadAllAsync(stream), Is.EqualTo("hi"));
    }
}
