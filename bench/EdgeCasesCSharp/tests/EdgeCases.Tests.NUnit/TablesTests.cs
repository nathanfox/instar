using EdgeCases.Core;
using NUnit.Framework;

namespace EdgeCases.Tests.NUnit;

public class TablesTests
{
    [Test] public void SumPrimes() => Assert.That(Tables.SumPrimes(), Is.EqualTo(28));

    [Test]
    public void IsSmallPrime()
    {
        Assert.That(Tables.IsSmallPrime(5), Is.True);
        Assert.That(Tables.IsSmallPrime(4), Is.False);
    }
}
