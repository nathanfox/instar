namespace Instar.Host;

/// <summary>How a mutant's run is stopped once a test has failed.</summary>
internal enum FirstFailureStop
{
    /// <summary>It isn't: every selected test runs.</summary>
    None,

    /// <summary>The run request is cancelled; the server replies when the tests already running have finished.</summary>
    Cancel,

    /// <summary>The framework stops by itself, set up when its process starts.</summary>
    Framework,
}

/// <summary>
/// How a test project's runs stop at their first failing test, which is enough to kill the mutant (M2 decision D4;
/// spikes/run-cancellation). xUnit v3, MSTest and Expecto stop on <c>$/cancelRequest</c> and serve the next run in full.
/// NUnit's adapter ends the process on it, but has a setting of its own, <c>StopOnError</c>, which Microsoft's VSTest
/// bridge reads from an environment variable. Shared by the project's servers, so one that ends on a cancelled run
/// teaches the others not to cancel.
/// </summary>
internal sealed class FirstFailure
{
    public const string GivenUp =
        "  the test process ended when a run was cancelled at its first failure: runs go to their end from now on";

    private const string Settings = "TESTINGPLATFORM_EXPERIMENTAL_VSTEST_RUNSETTINGS";
    private const string SettingsFile = "TESTINGPLATFORM_VSTESTBRIDGE_RUNSETTINGS_FILE";
    private const int Tolerated = 3;
    private volatile FirstFailureStop _stop;
    private int _ended;

    public FirstFailure(string testAssembly, HostOptions options)
    {
        // The adapter, not the framework: a project on another framework can have NUnit's assertions (FsUnit).
        var nunit = File.Exists(Path.Combine(Path.GetDirectoryName(testAssembly)!, "NUnit3.TestAdapter.dll"));
        // Settings of the user's own stay as they are: replacing them could change what the tests do.
        var settled = new[] { Settings, SettingsFile }.Any(name =>
            options.Environment.GetValueOrDefault(name) is not null || Environment.GetEnvironmentVariable(name) is not null);
        _stop = !options.StopAtFirstFailure || (nunit && settled) ? FirstFailureStop.None
            : nunit ? FirstFailureStop.Framework
            : FirstFailureStop.Cancel;
    }

    /// <summary>How runs stop now.</summary>
    public FirstFailureStop Stop => _stop;

    /// <summary>
    /// Adds what a server process needs to be started with. Not for one that maps which tests reach what: a group that
    /// fails there must run to its end, or what its later tests reach goes unseen.
    /// </summary>
    public void AddTo(IDictionary<string, string?> environment)
    {
        if (_stop == FirstFailureStop.Framework)
            environment[Settings] = "<RunSettings><NUnit><StopOnError>true</StopOnError></NUnit></RunSettings>";
    }

    /// <summary>
    /// A process ended after a run in it was cancelled. Cleanly (exit code 0, as NUnit's does), the framework can't be
    /// cancelled, and runs go to their end from now on; otherwise it can be the mutant's doing, so only the third time.
    /// True when this decided it.
    /// </summary>
    public bool Ended(bool cleanly)
    {
        if (!cleanly && Interlocked.Increment(ref _ended) < Tolerated) return false;
        if (_stop == FirstFailureStop.None) return false;
        _stop = FirstFailureStop.None;
        return true;
    }
}
