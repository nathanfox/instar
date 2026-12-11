namespace Instar.MutantControlTests;

/// <summary>
/// Which assemblies' frames once-per-process detection skips as runtime or test framework code (M0's review, checked
/// in M1 T7 against every assembly beside the benchmark's test applications).
/// </summary>
public class FrameworkTests
{
    /// <summary>
    /// The runtime, test framework and runner assemblies beside the test applications of bench/EdgeCases (xUnit v3,
    /// NUnit, MSTest, Expecto, FsCheck through xUnit v3) and bench/EdgeCasesPaket (Expecto, NUnit), recorded in M1 T7.
    /// </summary>
    public static readonly TheoryData<string> BenchmarkFrameworks =
    [
        "Expecto", "expecto.visualstudio.dotnetcore.testadapter", "FSharp.Core", "FsCheck", "FsCheck.Xunit.v3",
        "MSTest.TestAdapter", "MSTest.TestFramework", "MSTest.TestFramework.Extensions",
        "MSTestAdapter.PlatformServices", "Microsoft.ApplicationInsights", "Microsoft.Bcl.AsyncInterfaces",
        "Microsoft.CodeCoverage.Core", "Microsoft.Extensions.DependencyModel", "Microsoft.TestPlatform.CrossPlatEngine",
        "Microsoft.Testing.Extensions.VSTestBridge", "Microsoft.Testing.Platform",
        "Microsoft.VisualStudio.TestPlatform.ObjectModel", "NUnit3.TestAdapter", "nunit.engine", "nunit.engine.api",
        "nunit.engine.core", "nunit.framework", "nunit.framework.legacy", "testcentric.engine.metadata", "testhost",
        "xunit.abstractions", "xunit.v3.assert", "xunit.v3.common", "xunit.v3.core", "xunit.v3.mtp-v2",
        "xunit.v3.runner.common", "xunit.v3.runner.inproc.console", "xunit.v3.runner.utility.netcore",
        "System.Private.CoreLib", "System.Text.Json", "System.Diagnostics.DiagnosticSource", "netstandard", "mscorlib",
    ];

    [Theory]
    [InlineData("NUnitLite")] // NUnit's self-hosted runner
    [InlineData("nunitlite")]
    public void Other_runners_are_skipped(string assembly) => Assert.True(MutantControl.IsFramework(assembly));

    /// <summary>
    /// The benchmark's own assemblies, and user assemblies whose names start like a framework's (M0's review), plus
    /// libraries that aren't test frameworks: they count as user code, which is harmless.
    /// </summary>
    public static readonly TheoryData<string> UserCode =
    [
        "EdgeCases.Core", "EdgeCases.Inline", "EdgeCases.Multi", "EdgeCases.Sig", "EdgeCases.Tests.Expecto",
        "EdgeCases.Tests.FsCheck", "EdgeCases.Tests.MSTest", "EdgeCases.Tests.NUnit", "EdgeCases.Tests.XunitV3",
        "Inventory", "Inventory.Tests", "Inventory.Tests.NUnit", "SystemMonitor.Core", "MicrosoftGraphHelpers",
        "NUnitHelpers", "XunitExtensions.Mine", "ExpectoPatronum", "FSharp.CoreExtras", "Mono.Cecil", "Azure.Core",
        "OpenTelemetry",
    ];

    [Theory]
    [MemberData(nameof(BenchmarkFrameworks))]
    public void Runtime_test_framework_and_runner_assemblies_are_skipped(string assembly) =>
        Assert.True(MutantControl.IsFramework(assembly));

    [Theory]
    [MemberData(nameof(UserCode))]
    public void User_assemblies_are_not_skipped(string assembly) => Assert.False(MutantControl.IsFramework(assembly));
}
