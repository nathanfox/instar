using EdgeCases.Core;

namespace EdgeCases.Tests.TUnit;

public class ConstantsTests
{
    [Test] public async Task Label() => await Assert.That(Constants.Label(7)).IsEqualTo("EC-7");

    [Test]
    public async Task Retries()
    {
        await Assert.That(Constants.Retries()).IsEqualTo(6);
        await Assert.That(Constants.Retries(2)).IsEqualTo(4);
    }

    [Test]
    public async Task Describe()
    {
        await Assert.That(Constants.Describe(Level.Low)).IsEqualTo("low");
        await Assert.That(Constants.Describe(Level.High)).IsEqualTo("high");
    }

    [Test]
    public async Task Code()
    {
        await Assert.That(Constants.Code("a")).IsEqualTo(1);
        await Assert.That(Constants.Code("b")).IsEqualTo(2);
        await Assert.That(Constants.Code("z")).IsEqualTo(0);
    }
}
