namespace Instar.Host;

/// <summary>How a test project's mutants are run.</summary>
public sealed record HostOptions
{
    /// <summary>The longest the baseline (all tests, no mutant active) may take.</summary>
    public TimeSpan BaselineTimeout { get; init; } = TimeSpan.FromSeconds(600);

    /// <summary>
    /// Added to three times the expected time of a mutant's run: its limit is the smaller of 20 times and 3 times plus
    /// this, and at least 3 seconds (PoC 1, capped by the real-world trial: a 99 s suite would otherwise wait 33 minutes
    /// per hang).
    /// </summary>
    public TimeSpan ExtraTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Run only the tests that reach each mutant, from a per-test coverage pass (real-world trial).</summary>
    public bool SelectTests { get; init; } = true;

    /// <summary>
    /// For profiling (M2's cost profile): run at most this many of the covered mutants of each cost class, chosen at
    /// random from <see cref="Seed" />. The others get no outcome in this test project.
    /// </summary>
    public int? SamplePerClass { get; init; }

    /// <summary>The random seed for <see cref="SamplePerClass" />.</summary>
    public int Seed { get; init; }

    /// <summary>Extra environment variables for the test processes.</summary>
    public IReadOnlyDictionary<string, string?> Environment { get; init; } = new Dictionary<string, string?>();

    /// <summary>Receives progress lines.</summary>
    public Action<string> Log { get; init; } = _ => { };

    /// <summary>The time limit for a run expected to take <paramref name="expected" />.</summary>
    public TimeSpan LimitFor(TimeSpan expected) =>
        TimeSpan.FromMilliseconds(Math.Max(3_000,
            Math.Min(expected.TotalMilliseconds * 20, expected.TotalMilliseconds * 3 + ExtraTimeout.TotalMilliseconds)));
}
