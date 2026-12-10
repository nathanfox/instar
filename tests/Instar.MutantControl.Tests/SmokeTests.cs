using Xunit;

namespace Instar.MutantControl.Tests;

public class SmokeTests
{
    [Fact]
    public void AssemblyLoads() =>
        Assert.Equal("Instar.MutantControl", typeof(Instar.Placeholder).Assembly.GetName().Name);
}
