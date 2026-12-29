namespace Instar.Host;

/// <summary>Which tests a mutant that needs a fresh process runs (M2 decision D2).</summary>
public enum FreshTests
{
    /// <summary>The tests that reach it in the fresh-process coverage map, when building the map costs less than
    /// running the whole suite for each such mutant; otherwise the whole suite.</summary>
    Auto,

    /// <summary>The tests that reach it, always (the map is built whatever it costs).</summary>
    Selected,

    /// <summary>The whole suite, always: for checking selected runs against it (M2 exit criterion 2).</summary>
    All,

    /// <summary>
    /// Both, for checks (M2 exit criterion 2): the selected tests give the verdict, the whole suite runs too, and the
    /// project's result counts where the two disagree.
    /// </summary>
    Both,
}

/// <summary>What happens when a mutant's run goes silent: no test starts or finishes (M2 decision D3).</summary>
public enum Stalls
{
    /// <summary>The run is stopped and the mutant is a Timeout, well before the time limit.</summary>
    Stop,

    /// <summary>Nothing: only the time limit stops a run.</summary>
    Ignore,

    /// <summary>
    /// For checks: the stall is recorded and the run goes on to its end or its time limit, so a run that finishes after
    /// a stall shows a mutant that <see cref="Stop" /> would have called a Timeout wrongly.
    /// </summary>
    Check,
}

/// <summary>How the per-test map is built (M2 T8).</summary>
public enum TestMap
{
    /// <summary>When it pays; groups first when the warm mutants are few beside the tests (a changed-code run).</summary>
    Auto,

    /// <summary>Always, each test alone: for checking the class-first map against it.</summary>
    PerTest,

    /// <summary>Always, groups first: for checks.</summary>
    ClassFirst,
}

/// <summary>How a test project's mutants are run.</summary>
public sealed record HostOptions
{
    /// <summary>The longest the baseline (all tests, no mutant active) may take.</summary>
    public TimeSpan BaselineTimeout { get; init; } = TimeSpan.FromSeconds(600);

    /// <summary>
    /// Added to three times the expected time of a mutant's run: its limit is the smaller of 20 times and 3 times plus
    /// this (PoC 1, capped by the real-world trial: a 99 s suite would otherwise wait 33 minutes per hang), and at least a
    /// third of it, up to 30 s (<see cref="LimitFor" />).
    /// </summary>
    public TimeSpan ExtraTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Run only the tests that reach each mutant, from a per-test coverage pass (real-world trial).</summary>
    public bool SelectTests { get; init; } = true;

    /// <summary>
    /// For profiling (M2's cost profile): run at most this many of the covered mutants of each cost class, chosen at
    /// random from <see cref="Seed" />. The others get no outcome in this test project.
    /// </summary>
    public int? SamplePerClass { get; init; }

    /// <summary>
    /// With <see cref="SamplePerClass" />, only these classes are sampled; the others run no mutant (null: every class).
    /// </summary>
    public IReadOnlySet<CostClass>? SampleClasses { get; init; }

    /// <summary>The random seed for <see cref="SamplePerClass" />.</summary>
    public int Seed { get; init; }

    /// <summary>
    /// How many test processes this test project may run tests in at once (M2 decision D8): warm servers sharing its
    /// warm mutants, and fresh processes. 1 runs them one after another.
    /// </summary>
    public int Parallel { get; init; } = 1;

    /// <summary>
    /// Slots and memory shared by every test project of a run: each run of tests (a coverage run, a baseline, a
    /// mutant's request, a fresh or cold process) takes a slot while it runs, with its project's expected memory for a
    /// process of its own, so at most that many run at once and within the budget. Null: the project's own, with
    /// <see cref="Parallel" /> slots and no memory budget.
    /// </summary>
    public RunSlots? Slots { get; init; }

    /// <summary>
    /// Shared by every test project of a run, like <see cref="Slots" />: when each one's leftovers check moved files aside
    /// (M2 T7). Null: the project's own.
    /// </summary>
    public MovedAside? MovedAside { get; init; }

    /// <summary>Which tests a mutant that needs a fresh process runs.</summary>
    public FreshTests FreshTests { get; init; } = FreshTests.Auto;

    /// <summary>
    /// Stop a mutant's run at its first failing test (M2 decision D4), where the framework allows it: the verdict is the
    /// same, and one killing test is known instead of all.
    /// </summary>
    public bool StopAtFirstFailure { get; init; } = true;

    /// <summary>What happens when a mutant's run goes silent.</summary>
    public Stalls Stalls { get; init; } = Stalls.Stop;

    /// <summary>How the per-test map is built (with <see cref="SelectTests" />).</summary>
    public TestMap TestMap { get; init; } = TestMap.Auto;

    /// <summary>
    /// The time budget's end (M2 decision D7): no mutant is run after it, and those running are stopped and count as not
    /// run. The coverage run is finished all the same, as nothing is known without it. With one, the mutants run in the
    /// order that gives the most verdicts: <see cref="First" />, then the cheapest.
    /// </summary>
    public CancellationToken OutOfTime { get; init; }

    /// <summary>With <see cref="OutOfTime" />, the mutants to run before the others: those of the changed code.</summary>
    public IReadOnlySet<int> First { get; init; } = new HashSet<int>();

    /// <summary>
    /// How many warm servers build the per-test map, for checks: the map then waits until they're ready, so they all
    /// take part however slow the machine is. Null: as many as pay, and the map doesn't wait for them.
    /// </summary>
    public int? MapServers { get; init; }

    /// <summary>
    /// Mutant ids whose sites sit inside a <c>lazy</c> evaluated per call or per object (the generator's
    /// <c>InstanceLazy</c>): when coverage finds them only through a Lazy factory, they run warm first, and fresh only if
    /// their site didn't run (M2 decision D2).
    /// </summary>
    public IReadOnlySet<int> InstanceLazy { get; init; } = new HashSet<int>();

    /// <summary>
    /// The folder of the user's sources, watched with the test application's own folder for files that tests cut off by a
    /// crash or a time limit leave behind (M2 T7). Null: only the test application's folder is watched.
    /// </summary>
    public string? SourceRoot { get; init; }

    /// <summary>Instar's own folder, left out of <see cref="SourceRoot" />.</summary>
    public string? OutputFolder { get; init; }

    /// <summary>Extra environment variables for the test processes.</summary>
    public IReadOnlyDictionary<string, string?> Environment { get; init; } = new Dictionary<string, string?>();

    /// <summary>Told how far the project has got, for an estimate of the time left (M2 decision D6). Null: nobody asks.</summary>
    public ProjectProgress? Progress { get; init; }

    /// <summary>Receives progress lines.</summary>
    public Action<string> Log { get; init; } = _ => { };

    /// <summary>
    /// The time limit for a run expected to take <paramref name="expected" />: at least what a pause may take, however
    /// short the run. With 3 s, a mutant that survived a test of 0.19 s in 3.04 s was 0.7 s from a false Timeout, and 16
    /// checks of FSharpLint's kills ran out of time (M5 T4).
    /// </summary>
    public TimeSpan LimitFor(TimeSpan expected) =>
        MtpSession.Longer(Pause, TimeSpan.FromMilliseconds(
            Math.Min(expected.TotalMilliseconds * 20, expected.TotalMilliseconds * 3 + ExtraTimeout.TotalMilliseconds)));

    /// <summary>
    /// How long a healthy test process may pause (a collection, paging, a busy machine), which doesn't shrink with the
    /// tests: a third of <see cref="ExtraTimeout" /> (10 s by default), at least 3 s, and at most 30 s, as each hang of a
    /// short test takes that long.
    /// </summary>
    private TimeSpan Pause => TimeSpan.FromSeconds(Math.Clamp(ExtraTimeout.TotalSeconds / 3, 3, 30));

    /// <summary>
    /// How long a mutant's run may go without a test starting or finishing, when <paramref name="longest" /> is the
    /// longest silence to expect (its slowest test, or the baseline's own longest silence): 5 times that plus a third of
    /// <see cref="ExtraTimeout" /> (10 s by default), and at least 3 s. Five times, as runs took up to 3 times as long
    /// beside seven others as alone (M2 T6, FSharpx); the constant holds even for the fastest tests, as a pause (a
    /// collection, paging) doesn't shrink with them. A run's time limit still applies, and is the shorter for short runs.
    /// </summary>
    public TimeSpan StallFor(TimeSpan longest) =>
        TimeSpan.FromMilliseconds(Math.Max(3_000,
            longest.TotalMilliseconds * 5 + ExtraTimeout.TotalMilliseconds / 3));

    /// <summary>
    /// The most added to the limits of a warm run with a test that hasn't run in its process yet, which also compiles the code it
    /// uses: a restarted process has run only a few (M2 decision D14). A third of <see cref="ExtraTimeout" />, and at
    /// least 10 s.
    /// </summary>
    public TimeSpan FirstRunExtra => MtpSession.Longer(ExtraTimeout / 3, TimeSpan.FromSeconds(10));
}
