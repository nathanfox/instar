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
}

/// <summary>How a mutant was run.</summary>
public enum RunMode
{
    /// <summary>Not run.</summary>
    None,

    /// <summary>In the warm server, switched through the control file.</summary>
    Warm,

    /// <summary>In a fresh process of its own.</summary>
    Cold,
}

/// <summary>One mutant's outcome in one test project.</summary>
/// <param name="Id">The mutant id.</param>
/// <param name="Status">The verdict.</param>
/// <param name="Duration">How long its run took.</param>
/// <param name="Mode">How it was run.</param>
/// <param name="Note">Why, in a few words: the tests run, the reason for a cold run or a withheld verdict.</param>
public sealed record MutantOutcome(int Id, MutantStatus Status, TimeSpan Duration, RunMode Mode, string Note);

/// <summary>The baseline failed with no mutant active: verdicts would be meaningless.</summary>
public sealed class BaselineFailedException(string message) : Exception(message);

/// <summary>
/// The test framework can't run warm, or failed outside any test with no mutant active: warm verdicts can't be
/// trusted.
/// </summary>
public sealed class FrameworkFailureException(string message) : Exception(message);
