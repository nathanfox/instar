namespace Instar.Host;

/// <summary>A mutant's verdict, named as in the mutation-testing report schema.</summary>
public enum MutantStatus
{
    /// <summary>At least one test failed with the mutant active.</summary>
    Killed,

    /// <summary>Every test passed with the mutant active.</summary>
    Survived,

    /// <summary>The tests ran past the time limit with the mutant active.</summary>
    Timeout,

    /// <summary>The test process crashed, or reported fewer results than expected, with the mutant active.</summary>
    RuntimeError,

    /// <summary>No test reaches the mutant.</summary>
    NoCoverage,

    /// <summary>Not run: no verdict could be trusted (see the note).</summary>
    Ignored,

    /// <summary>
    /// Not run yet, as the run was stopped or the test project can't give verdicts (see the note): another run could
    /// decide it (M2 decision D9).
    /// </summary>
    Pending,
}

/// <summary>How a mutant was run.</summary>
public enum RunMode
{
    /// <summary>Not run.</summary>
    None,

    /// <summary>In the warm server, switched through the control file.</summary>
    Warm,

    /// <summary>In a fresh process of its own, run as an ordinary process: its verdict comes from the exit code.</summary>
    Cold,

    /// <summary>
    /// In a fresh server-mode process of its own, with the mutant active from the start and its selected tests run
    /// through requests (M2 decision D2): its verdict comes from the tests' results.
    /// </summary>
    Fresh,
}

/// <summary>
/// What testing a covered mutant costs in a test project, from what's known before it runs (M2's cost profile, T2).
/// </summary>
public enum CostClass
{
    /// <summary>In the warm server, with the tests that reach it: fewer than half the suite.</summary>
    Warm,

    /// <summary>In the warm server with half the suite or more: a wide selection, or the whole suite when the tests
    /// that reach it can't be run alone.</summary>
    WarmWide,

    /// <summary>In a fresh process with the whole suite: reached from code that runs once per process.</summary>
    Fresh,
}

/// <summary>One mutant's outcome in one test project.</summary>
/// <param name="Id">The mutant id.</param>
/// <param name="Status">The verdict.</param>
/// <param name="Duration">How long the run that gave the verdict took.</param>
/// <param name="Mode">How it was run.</param>
/// <param name="Note">Why, in a few words: the tests run, the reason for a cold run or a withheld verdict.</param>
public sealed record MutantOutcome(int Id, MutantStatus Status, TimeSpan Duration, RunMode Mode, string Note)
{
    /// <summary>How many tests reported a result in the run that gave the verdict; null when unknown (a fresh
    /// process, or a run stopped by a timeout or a crash).</summary>
    public int? Tests { get; init; }

    /// <summary>The first test seen to fail, by display name (a server gives its uid); null when none did.</summary>
    public string? KilledBy { get; init; }

    /// <summary>How many tests that run selected; null for the whole suite.</summary>
    public int? Selected { get; init; }

    /// <summary>The selected tests' expected time, from their solo runs; null for the whole suite.</summary>
    public TimeSpan? Expected { get; init; }

    /// <summary>That run's time limit.</summary>
    public TimeSpan? Limit { get; init; }

    /// <summary>How long that run could go without a test starting or finishing; null when it had no such limit.</summary>
    public TimeSpan? StallLimit { get; init; }

    /// <summary>The longest that run went without one; null when it didn't finish.</summary>
    public TimeSpan? Silence { get; init; }

    /// <summary>
    /// When that run went silent past <see cref="StallLimit" />; null when it didn't. With <see cref="Stalls.Check" /> it
    /// went on, so any status but Timeout says the limit was too short for it.
    /// </summary>
    public TimeSpan? StalledAt { get; init; }

    /// <summary>
    /// How long it took to check that the tests pass with no mutant active where they failed with this one (M2 decision
    /// D14), part of <see cref="Elapsed" />; null when that wasn't checked.
    /// </summary>
    public TimeSpan? Checked { get; init; }

    /// <summary>All the time this mutant took in this test project: every attempt, the checks, and the restarts after a
    /// timeout or a crash. Zero for a mutant that wasn't run.</summary>
    public TimeSpan Elapsed { get; init; }
}

/// <summary>The baseline failed with no mutant active: verdicts would be meaningless.</summary>
public sealed class BaselineFailedException(string message) : Exception(message)
{
    private const int Named = 5;

    /// <summary>
    /// The failing tests for a message: "" when none are known, else "; failing: " and the first few names, with how
    /// many more.
    /// </summary>
    public static string Failing(IReadOnlyList<string> names) =>
        names.Count == 0 ? ""
        : "; failing: " + string.Join(", ", names.Take(Named))
          + (names.Count > Named ? $" and {names.Count - Named} more" : "");
}

/// <summary>
/// The test framework can't run warm, or failed outside any test with no mutant active: warm verdicts can't be
/// trusted.
/// </summary>
public sealed class FrameworkFailureException(string message) : Exception(message);
