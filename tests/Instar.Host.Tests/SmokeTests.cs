using Xunit;

namespace Instar.Host.Tests;

public class SmokeTests
{
    [Fact]
    public void AssemblyLoads() =>
        Assert.Equal("Instar.Host", typeof(Instar.Host.Placeholder).Assembly.GetName().Name);
}
