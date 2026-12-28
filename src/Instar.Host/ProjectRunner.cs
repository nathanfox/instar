using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;

namespace Instar.Host;

/// <summary>A test project's run.</summary>
/// <param name="TestAssembly">The test application's path.</param>
/// <param name="Tests">How many tests the warm baseline ran (0 when no mutant was run here).</param>
/// <param name="ColdBaseline">The coverage run's time: all tests, in an ordinary process.</param>
/// <param name="Covered">The mutant ids any test reached.</param>
/// <param name="OncePerProcess">Covered ids reached from code that runs once per process: they run in fresh
/// processes.</param>
/// <param name="TestsReaching">Each mutant id's tests, by display name, from per-test coverage.</param>
/// <param name="Outcomes">One per mutant asked for.</param>
/// <param name="Restarts">How many times the warm process was restarted.</param>
public sealed record ProjectResult(
    string TestAssembly,
    int Tests,
    TimeSpan ColdBaseline,
    IReadOnlySet<int> Covered,
    IReadOnlySet<int> OncePerProcess,
    IReadOnlyDictionary<int, IReadOnlyList<string>> TestsReaching,
    IReadOnlyList<MutantOutcome> Outcomes,
    int Restarts)
{
    /// <summary>How long the warm process took to start, before its baseline.</summary>
    public TimeSpan WarmStart { get; init; }

    /// <summary>The warm baseline's time: all tests, no mutant active.</summary>
    public TimeSpan WarmBaseline { get; init; }

    /// <summary>How long the per-test coverage map took.</summary>
    public TimeSpan TestMap { get; init; }

    /// <summary>Each covered mutant's cost class, run or not (a sample runs only some), as known before running it.
    /// Empty for mutants other than once-per-process ones when the warm process didn't start (no mutant to run).</summary>
    public IReadOnlyDictionary<int, CostClass> Planned { get; init; } = new Dictionary<int, CostClass>();

    /// <summary>How long the fresh-process coverage map took (zero when no mutant needed a fresh process).</summary>
    public TimeSpan FreshMap { get; init; }

    /// <summary>The fresh-process coverage map's units: one per test, or one per group (0: not built).</summary>
    public int FreshUnits { get; init; }

    /// <summary>When the coverage run ended (UTC): test projects run side by side, so the run's initial phase ends at the
    /// last of theirs.</summary>
    public DateTime CoverageDone { get; init; }

    /// <summary>How many warm servers shared the warm mutants (M2 decision D8).</summary>
    public int WarmServers { get; init; } = 1;

    /// <summary>How many groups of tests the per-test map ran first (0: each test alone, or no map).</summary>
    public int TestMapGroups { get; init; }

    /// <summary>The coverage run's peak memory in bytes, sampled (0: unknown): the expected size of a test process.</summary>
    public long PeakMemory { get; init; }

    /// <summary>With <see cref="FreshTests.Both" />: how many fresh runs were checked against the whole suite.</summary>
    public int FreshCompared { get; init; }

    /// <summary>
    /// With <see cref="FreshTests.Both" />: the mutants whose verdict with their selected tests is in another class
    /// (detected, survived, no verdict) than with the whole suite.
    /// </summary>
    public IReadOnlyList<int> FreshDiffering { get; init; } = [];

    /// <summary>
    /// False when the run was stopped before its coverage run ended, or the tests failed in it: which mutants the project
    /// reaches isn't known, so it may reach any.
    /// </summary>
    public bool CoverageKnown { get; init; } = true;

    /// <summary>
    /// Why some mutants have no verdict here (they're <see cref="MutantStatus.Pending" />); null when the run is complete.
    /// </summary>
    public string? Incomplete { get; init; }

    /// <summary>
    /// The run is incomplete because the project's tests can't give verdicts, or no longer can, not because it was stopped.
    /// </summary>
    public bool Failed { get; init; }

    /// <summary>
    /// For a run that was stopped: files that appeared among the sources meanwhile and are still there, which the tests
    /// cut off may have left.
    /// </summary>
    public IReadOnlyList<string> LeftInSources { get; init; } = [];

    /// <summary>
    /// The result of a project that gave no verdict at all, with the whole reason: every mutant is Pending, for the
    /// reason in a few words.
    /// </summary>
    public static ProjectResult WithoutVerdicts(string testAssembly, IEnumerable<int> mutants, string inShort, string why,
        bool failed, IReadOnlyList<string>? leftInSources = null) =>
        new(testAssembly, 0, TimeSpan.Zero, new HashSet<int>(), new HashSet<int>(), new Dictionary<int, IReadOnlyList<string>>(),
            mutants.Select(id => NotRun(id, inShort)).ToList(), 0)
        { CoverageKnown = false, Incomplete = why, Failed = failed, LeftInSources = leftInSources ?? [] };

    internal static MutantOutcome NotRun(int id, string why) =>
        new(id, MutantStatus.Pending, TimeSpan.Zero, RunMode.None, $"not run: {why}");
}

/// <summary>Runs one test project's mutants (PoC 1's host, with the real-world trial's changes).</summary>
public static class ProjectRunner
{
    /// <summary>How much of a failed baseline's output the log keeps: a stack trace per failing test adds up.</summary>
    private const int LoggedOutputLines = 200;

    /// <summary>
    /// The fresh-process coverage map runs each test alone when that many launches cost at most this (M2 decision D2's
    /// option A: the finest selection, for small or cheap-to-start suites); otherwise it runs each group (option B).
    /// Provisional until estimates (D6) can weigh the two.
    /// </summary>
    private static readonly TimeSpan PerTestBudget = TimeSpan.FromSeconds(30);

    /// <summary>One unit of the fresh-process coverage map: a test or a group, run alone in a new process.</summary>
    /// <param name="Uids">Its tests.</param>
    /// <param name="Selectors">What selects them (uids, or display names where uids select nothing).</param>
    /// <param name="Usable">It passed alone, so a selection may name it.</param>
    /// <param name="Results">The uids its run reported.</param>
    /// <param name="Elapsed">Launch to last result.</param>
    /// <param name="Hits">The sites it reached.</param>
    /// <param name="Silence">The longest it went without a test starting or finishing.</param>
    private sealed record FreshUnit(
        List<string> Uids,
        List<string> Selectors,
        bool Usable,
        HashSet<string> Results,
        TimeSpan Elapsed,
        HashSet<int> Hits,
        TimeSpan Silence);

    /// <summary>
    /// The per-test map runs groups first when the tests outnumber the warm mutants this many times over: a
    /// changed-code run's handful (FSharpx: 9 against 1,006 tests), not a full run (about as many mutants as tests).
    /// </summary>
    internal const int ClassFirstRatio = 4;

    /// <summary>
    /// How long an estimate waits for the fresh-process map once mutants run: its processes can be waiting for memory.
    /// </summary>
    private static readonly TimeSpan FreshMapPatience = TimeSpan.FromSeconds(60);

    /// <summary>A warm server's memory, reserved once its expected size is known.</summary>
    private sealed class LeaseHolder : IDisposable
    {
        public RunSlots.Lease? Lease { get; set; }

        public void Dispose() => Lease?.Dispose();
    }

    /// <summary>A project's warm servers after the first: stopped, and their starts ended, when it's done with.</summary>
    private sealed class ExtraServers(
        ConcurrentBag<(WarmServer Server, ControlFile Control, RunSlots.Lease Memory)> made,
        List<(Task<WarmServer?> Server, CancellationTokenSource Abort)> starting,
        List<Task> helping,
        CancellationTokenSource stop,
        Action<string> log) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            // A server still starting (given up, or the project left early by a failure) would outlive the project.
            var all = starting.Select(s => (Task)s.Server).Concat(helping).ToList();
            if (all.Exists(s => !s.IsCompleted)) await stop.CancelAsync();
            var watch = Stopwatch.StartNew();
            try
            {
                await Task.WhenAll(all);
            }
            catch (Exception)
            {
                // Reported where they were waited for, or stopped just now.
            }

            if (watch.Elapsed > TimeSpan.FromSeconds(1))
                log($"  the warm servers still starting, and their helpers, took {watch.Elapsed.TotalMilliseconds:F0} ms to end");

            await Task.WhenAll(made.Select(async m =>
            {
                await m.Server.DisposeAsync();
                m.Control.Dispose();
                m.Memory.Dispose();
            }));
            foreach (var (_, abort) in starting) abort.Dispose();
        }
    }

    /// <summary>The processors the warm server's start beside the coverage run needs, so they don't slow each other.</summary>
    internal const int EarlyStartProcessors = 4;

    /// <summary>
    /// The warm server's start, begun beside the coverage run (<see cref="Begin" />) or when claimed. Stopping it, or
    /// disposing it unclaimed, cancels the start and waits for it to end, whose failure then says nothing; claimed
    /// after a stop, it starts again.
    /// </summary>
    private sealed class EarlyStart(Func<CancellationToken, Task<int>> start) : IAsyncDisposable
    {
        private CancellationTokenSource? _abort;
        private Task<int>? _start;
        private bool _claimed;

        public void Begin()
        {
            _abort = new CancellationTokenSource();
            _start = start(_abort.Token);
        }

        public Task<int> ClaimAsync()
        {
            _claimed = true;
            if (_start is null) Begin();
            return _start!;
        }

        public async Task StopAsync()
        {
            if (_start is not { } running) return;
            await _abort!.CancelAsync();
            try
            {
                await running;
            }
            catch (Exception)
            {
                // Stopped on purpose, or failing beside a coverage run that failed first and is the one reported.
            }

            _abort.Dispose();
            (_abort, _start) = (null, null);
        }

        public async ValueTask DisposeAsync()
        {
            if (!_claimed) await StopAsync();
            else _abort?.Dispose();
        }
    }

    /// <summary>The margin over the coverage run's peak memory that a test process is expected to use.</summary>
    internal const double MemoryMargin = 1.25;

    /// <summary>Why a mutant wasn't run, for one left over when the run was stopped.</summary>
    internal const string Interrupted = "interrupted";

    /// <summary>The same, when the time budget ended first.</summary>
    internal const string BudgetReached = "budget reached";

    /// <summary>What's known so far, for the result of a run that stops early (M2 decision D9).</summary>
    private sealed class Progress(string testAssembly, IReadOnlyCollection<int> toRun)
    {
        /// <summary>The result's facts as they become known; its outcomes are those of the mutants no test reaches.</summary>
        public ProjectResult Known { get; set; } = new(testAssembly, 0, TimeSpan.Zero, new HashSet<int>(), new HashSet<int>(),
            new Dictionary<int, IReadOnlyList<string>>(), [], 0)
        { CoverageKnown = false };

        /// <summary>The mutants to test: all asked for, until coverage is known.</summary>
        public IReadOnlyCollection<int> ToTest { get; set; } = toRun;

        /// <summary>The verdicts so far.</summary>
        public VerdictLog Verdicts { get; } = new();

        /// <summary>What went wrong with the project itself, if anything.</summary>
        public Exception? Fault { get; set; }

        /// <summary>The files there when the run began, and when that was.</summary>
        public Leftovers? Leftovers { get; set; }

        public DateTime Started { get; } = DateTime.UtcNow;

        /// <summary>The result as it stands: the mutants without a verdict are Pending, for the reason given.</summary>
        public ProjectResult Stopped(string why, bool failed)
        {
            // A verdict missing is the only thing that makes a result incomplete.
            var outcomes = ToTest.Select(id => Verdicts[id] ?? ProjectResult.NotRun(id, why)).ToList();
            var incomplete = outcomes.Exists(o => o.Status == MutantStatus.Pending);
            return Known with
            {
                Outcomes = [.. Known.Outcomes, .. outcomes],
                CoverageDone = Known.CoverageKnown ? Known.CoverageDone : DateTime.UtcNow,
                Incomplete = incomplete ? why : null,
                Failed = failed && incomplete,
                LeftInSources = failed ? [] : Leftovers?.AmongSources(Started) ?? [],
            };
        }
    }

    /// <summary>A warm try that a retry follows, for the retry's note.</summary>
    private static string FirstTry(MutantOutcome o) => $"warm: {o.Status}, {o.Note}";

    /// <summary>What a fresh run selects: the tests (null: all), how many results to expect, its expected time, and the
    /// longest silence to expect.</summary>
    private sealed record FreshSelection(List<string>? Selectors, List<string>? Uids, int ExpectedResults, TimeSpan Expected,
        TimeSpan Longest);

    /// <summary>
    /// Why the test framework can't run warm, if it can't: NUnit 3 fails every request after the first under its MTP
    /// runner (real-world trial: its InternalTrace.Initialize throws on a second call, and NUnit3TestAdapter reloads
    /// the framework per request), so every verdict after the first would be a false kill.
    /// </summary>
    public static string? WarmRefusal(string testAssembly)
    {
        var nunit = Path.Combine(Path.GetDirectoryName(testAssembly)!, "nunit.framework.dll");
        if (!File.Exists(nunit)) return null;
        Version? version;
        try
        {
            version = AssemblyName.GetAssemblyName(nunit).Version;
        }
        catch (Exception e) when (e is BadImageFormatException or FileLoadException)
        {
            // Not readable as an assembly: the run goes ahead, and the foreign-failure guard still protects it.
            return null;
        }

        return version is { Major: < 4 }
            ? $"{Path.GetFileName(testAssembly)} uses NUnit {version.ToString(3)}, which serves only one test run per process under Microsoft.Testing.Platform, so Instar can't reuse a test process. Update NUnit to 4 or later (NUnit3TestAdapter 5 or later runs it)."
            : null;
    }

    /// <summary>
    /// Runs the mutants against the test application, which must be built with Instar's instrumentation:
    ///   1. A coverage run, in an ordinary process with no mutant active, which must pass: the mutants each test
    ///      reaches, and those reached from code that runs once per process.
    ///   2. One warm process in server mode, with a baseline that must pass, and (with SelectTests) each passing test
    ///      run alone to map which mutants it reaches.
    ///   3. Each covered mutant: in the warm process, with only the tests that reach it when they're known; cold, in a
    ///      fresh process, when it's reached from once-per-process code (a warm process already computed that code
    ///      unmutated), or when the warm process can't be restarted.
    /// A warm verdict counts only if the mutant's site ran while it was active (the hit map shows it); otherwise the
    /// full suite runs it, and if its site still didn't run, its verdict is withheld (Ignored). Uncovered mutants are
    /// NoCoverage. <paramref name="hitCapacity" /> must exceed every mutant id in the build. Files go in
    /// <paramref name="workDirectory" />. With <paramref name="toRun" />, only those of the mutants run and get an
    /// outcome (a sample); coverage, the tests that reach each and its cost class cover them all.
    /// <paramref name="cancel" /> ends the run early: the test processes are stopped, those running a mutant too, and the
    /// result has the verdicts so far, the other mutants being <see cref="MutantStatus.Pending" /> (M2 decision D9). So
    /// does one whose tests fail with no mutant active after a mutant's run was cut off, as later verdicts couldn't be
    /// trusted (<see cref="ProjectResult.Failed" />).
    /// </summary>
    /// <exception cref="BaselineFailedException">A test failed with no mutant active.</exception>
    /// <exception cref="FrameworkFailureException">The framework can't run warm, or failed outside any test.</exception>
    public static async Task<ProjectResult> RunAsync(string testAssembly, IReadOnlyCollection<int> mutants,
        int hitCapacity, string workDirectory, HostOptions options, IReadOnlyCollection<int>? toRun = null,
        CancellationToken cancel = default)
    {
        if (WarmRefusal(testAssembly) is { } refusal) throw new FrameworkFailureException(refusal);
        var progress = new Progress(testAssembly, toRun is null ? mutants : mutants.Where(toRun.ToHashSet().Contains).ToList());
        using var interrupted = cancel.Register(() => progress.Verdicts.Interrupted = DateTime.UtcNow);
        try
        {
            return await RunAsync(testAssembly, mutants, hitCapacity, workDirectory, options, toRun, progress, cancel);
        }
        catch (Exception e) when (e is not OperationCanceledException || cancel.IsCancellationRequested || OutOfTime())
        {
            if (e is BaselineFailedException or FrameworkFailureException) progress.Fault = e;
            // Stopping the test processes can fail what uses them in any way; and a terminal's Ctrl+C reaches them too,
            // perhaps before Instar has seen it.
            if (!cancel.IsCancellationRequested && !OutOfTime())
                await Task.WhenAny(Task.Delay(VerdictLog.InterruptWait, cancel));
            if (!cancel.IsCancellationRequested && !OutOfTime()) throw;
            if (e is not OperationCanceledException)
                options.Log($"{Path.GetFileNameWithoutExtension(testAssembly)}: stopped ({e.GetType().Name}: {e.Message})");
            // How long stopping took (M5 T3: an interrupted run on Windows CI took 12 to 62 s).
            if (progress.Verdicts.Interrupted is { } at)
                options.Log($"{Path.GetFileNameWithoutExtension(testAssembly)}: stopped " +
                            $"{(DateTime.UtcNow - at).TotalMilliseconds:F0} ms after the interrupt");
            return progress.Stopped(cancel.IsCancellationRequested ? Interrupted : BudgetReached, failed: false);
        }

        // The budget ends nothing before coverage is known. Nor does it excuse a project that can't give verdicts: stopping
        // the test processes for it only ever cancels.
        bool OutOfTime() => options.OutOfTime.IsCancellationRequested && progress is { Known.CoverageKnown: true, Fault: null };
    }

    private static async Task<ProjectResult> RunAsync(string testAssembly, IReadOnlyCollection<int> mutants,
        int hitCapacity, string workDirectory, HostOptions options, IReadOnlyCollection<int>? toRun, Progress progress,
        CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        var name = Path.GetFileNameWithoutExtension(testAssembly);
        Directory.CreateDirectory(workDirectory);

        // Each run of tests takes one of this project's places (options.Parallel) and one of the run's shared slots
        // while it runs (M2 decision D8): only the leaf calls that start or use a test process do, so neither is held
        // while waiting for another. Stopping (the run was interrupted, a worker here failed, or the tests no longer pass
        // with no mutant active) ends the waits, and the runs.
        using var projectGate = new SemaphoreSlim(Math.Max(1, options.Parallel));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var slots = options.Slots ?? new RunSlots(options.Parallel, long.MaxValue);

        // A run in a process of its own holds memory too: the project's expected peak for one test process, known after
        // the coverage run (M2 T6). Warm servers hold theirs while they live, so their runs take none.
        long perProcess = 0;

        async Task<T> Timed<T>(Func<Task<T>> run, MutantClock? busy)
        {
            using var timing = busy?.Start();
            return await run();
        }

        async Task<T> InSlot<T>(Func<Task<T>> run, MutantClock? busy = null, long memory = 0) =>
            (await InSlotSharing(run, busy, memory)).Result;

        // With whether another run held a slot meanwhile: a SIGKILL then may be the memory they used together.
        async Task<(T Result, bool Shared)> InSlotSharing<T>(Func<Task<T>> run, MutantClock? busy, long memory)
        {
            await projectGate.WaitAsync(stop.Token);
            try
            {
                using var lease = await slots.TakeAsync(memory, stop.Token);
                var result = await Timed(run, busy);
                return (result, lease.Shared);
            }
            finally
            {
                projectGate.Release();
            }
        }

        // With every slot of the run, so no other test process runs tests meanwhile: for a run the kernel killed while
        // others ran (SIGKILL, most likely out of memory), whose crash may say nothing about its mutant; one killed
        // with nothing else running is the mutant's doing, and isn't run again. Not under this project's gate, which
        // its other workers hold while they wait for a slot.
        async Task<T> Alone<T>(Func<Task<T>> run, MutantClock? busy, long memory)
        {
            using var lease = await slots.TakeAllAsync(memory, stop.Token);
            return await Timed(run, busy);
        }

        // The warm process starts beside the coverage run, which it doesn't depend on (M2 T8: one whole-suite run fewer
        // before the first mutant, 55 s on FSharpx), where there are processors for both: they'd otherwise slow each
        // other, and their times set the time limits. A serial project (one test process at a time) starts it after
        // anyway. If the coverage run fails or finds nothing to test here, the server is stopped, or never launched.
        // Its memory isn't known until the coverage run's is, so for that long it runs outside the budget, as the
        // coverage run does. A project's first warm server holds its memory while it lives (declared first, so given
        // back after the server has stopped).
        using var warmMemory = new LeaseHolder();
        using var besideWarm = new LeaseHolder(); // for fresh processes beside a serial project's warm server
        using var control = new ControlFile(Path.Combine(workDirectory, $"{name}.control"), hitCapacity);
        var firstFailure = new FirstFailure(testAssembly, options);
        // What's there before any test runs, to tell what tests cut off leave behind.
        var leftovers = new Leftovers(Path.GetDirectoryName(Path.GetFullPath(testAssembly))!, options.SourceRoot,
            options.OutputFolder, Path.Combine(workDirectory, "left-by-tests"), options.Log, options.MovedAside);
        progress.Leftovers = leftovers;
        await using var warm = new WarmServer(testAssembly, control, options, firstFailure, stop.Token);

        // 1. Coverage.
        var coverageFile = Path.Combine(workDirectory, $"{name}.coverage.txt");
        File.Delete(coverageFile); // a file left by an earlier run must not pass for this run's coverage
        Task<TestProcess.Result> CoverageRun() => TestProcess.RunAsync(testAssembly,
            new Dictionary<string, string?>(options.Environment) { ["INSTAR_COVERAGE_FILE"] = coverageFile },
            options.BaselineTimeout, stop.Token);
        // Its memory isn't known before it has run, so test projects' coverage runs can exhaust it together.
        var coverageTask = InSlotSharing(CoverageRun, null, 0);
        await using var warmStart = new EarlyStart(abort => InSlot(() => warm.StartAsync(abort)));
        if (Environment.ProcessorCount >= EarlyStartProcessors) warmStart.Begin();
        var (baseline, coverageShared) = await coverageTask;
        if (MtpSession.KilledBySignal(baseline.ExitCode) && coverageShared)
        {
            // Alone means without the warm server too, which is started again after.
            options.Log($"{name}: the coverage run was killed (SIGKILL) while other test processes ran; running it again alone");
            await warmStart.StopAsync();
            File.Delete(coverageFile);
            baseline = await Alone(CoverageRun, null, 0);
        }

        var coverageDone = DateTime.UtcNow;
        options.Log($"{name}: coverage run: exit {baseline.ExitCode}, {baseline.Duration.TotalMilliseconds:F0} ms"
                    + (baseline.PeakMemory > 0 ? $", {RunSlots.Size(baseline.PeakMemory)} at most" : ""));
        // A margin over the coverage run's peak: a mutant can use more, and sampling can miss a spike.
        perProcess = (long)(baseline.PeakMemory * MemoryMargin);
        if (perProcess > 0 && slots.Memory < long.MaxValue && slots.Memory / perProcess < options.Parallel)
            options.Log($"{name}: about {RunSlots.Size(perProcess)} a test process: at most {Math.Max(1, slots.Memory / perProcess)} "
                        + $"of its own at once in the run's {RunSlots.Size(slots.Memory)} of memory");
        if (baseline.TimedOut)
            throw new BaselineFailedException($"{name}: the tests took longer than {options.BaselineTimeout.TotalSeconds:F0} s with no mutant active");
        if (baseline.ExitCode != 0)
        {
            // The output says why: a suite can fail only under Instar (FSharpLint's functional tests looked for the
            // console where a build without an artifacts folder puts it).
            var tail = baseline.Output.TrimEnd().Split('\n').TakeLast(LoggedOutputLines);
            options.Log($"{name}: coverage run output (its last {LoggedOutputLines} lines at most):{Environment.NewLine}"
                        + string.Join('\n', tail));
            throw new BaselineFailedException(
                $"{name}: the tests failed with no mutant active (exit code {baseline.ExitCode}"
                + BaselineFailedException.Failing(TestProcess.FailedTests(baseline.Output))
                + "); the log has their output");
        }

        var lines = File.Exists(coverageFile) ? File.ReadAllLines(coverageFile) : [];
        HashSet<int> Ids(string prefix) => lines.Where(l => l.StartsWith(prefix, StringComparison.Ordinal))
            .Select(l => int.Parse(l[prefix.Length..])).ToHashSet();
        var covered = Ids("hit ");
        var wanted = mutants.ToHashSet();
        var running = toRun is null ? wanted : toRun.Where(wanted.Contains).ToHashSet();
        covered.IntersectWith(wanted);
        // Reached from a static initializer: once per process. Reached only through a Lazy factory: once per Lazy
        // value, which is once per process unless the generator places the site in a per-instance lazy; those run
        // warm first and move to a fresh process if their site didn't run (an object can hold its lazy for the whole
        // process: Argu keeps its parsers in a static let).
        var fromStatic = Ids("once ");
        fromStatic.IntersectWith(covered);
        var fromLazy = Ids("lazy ");
        fromLazy.IntersectWith(covered);
        fromLazy.ExceptWith(fromStatic);
        var lazyWarm = fromLazy.Where(options.InstanceLazy.Contains).ToHashSet();
        var once = fromStatic.Union(fromLazy.Except(lazyWarm)).ToHashSet();
        options.Log($"{name}: {covered.Count} of {wanted.Count} mutants covered, {once.Count} run in fresh processes "
                    + $"({fromStatic.Count} from static initializers, {fromLazy.Count - lazyWarm.Count} from lazy values), "
                    + $"{lazyWarm.Count} in per-instance lazy values tried warm first");

        var outcomes = mutants.Where(id => running.Contains(id) && !covered.Contains(id))
            .Select(id => new MutantOutcome(id, MutantStatus.NoCoverage, TimeSpan.Zero, RunMode.None, "no test reaches it"))
            .ToList();
        var testsReaching = new Dictionary<int, IReadOnlyList<string>>();
        var planned = once.ToDictionary(id => id, _ => CostClass.Fresh);
        var toTest = mutants.Where(id => running.Contains(id) && covered.Contains(id)).ToList();
        // The collections are the run's own, filled in as it goes.
        progress.Known = new ProjectResult(testAssembly, 0, baseline.Duration, covered, once, testsReaching, outcomes, 0)
        { Planned = planned, CoverageDone = coverageDone, PeakMemory = baseline.PeakMemory };
        progress.ToTest = toTest;
        // From here on the budget's end stops everything, even if it came before.
        using var outOfTime = options.OutOfTime.Register(() => stop.Cancel());
        // Nothing to run here (no mutant covered, or none of a sample's): no warm process, so the other covered
        // mutants' classes stay unknown.
        if (toTest.Count == 0) return progress.Known;

        var coldLimit = TimeSpan.FromMilliseconds(Math.Max(15_000, baseline.Duration.TotalMilliseconds * 5));

        async Task<MutantOutcome> Cold(int id, string why, MutantClock busy)
        {
            Task<TestProcess.Result> Run() => TestProcess.RunAsync(testAssembly,
                new Dictionary<string, string?>(options.Environment) { ["INSTAR_ACTIVE"] = id.ToString() }, coldLimit, stop.Token);
            var since = DateTime.UtcNow;
            var (r, shared) = await InSlotSharing(Run, busy, perProcess);
            if (MtpSession.KilledBySignal(r.ExitCode) && shared)
            {
                options.Log($"  {name} #{id}: killed (SIGKILL) while other test processes ran; running it again alone");
                r = await Alone(Run, busy, perProcess);
                why += "; run again alone, as the first run was killed (SIGKILL) while other test processes ran";
            }

            if (r.TimedOut || TestProcess.StatusOf(r) == MutantStatus.RuntimeError)
            {
                NoteCutOff(id, DateTime.UtcNow);
                await CheckTests(id, since, false, busy);
            }

            return new MutantOutcome(id, TestProcess.StatusOf(r), r.Duration, RunMode.Cold,
                r.TimedOut ? $"{why}; stopped at the time limit"
                : r.ExitCode == 1 ? $"{why}; exit 1 (tests failed under the framework's own runner, or an unhandled failure)"
                : $"{why}; exit {r.ExitCode}")
            { Limit = coldLimit };
        }

        // Whether the tests still pass with no mutant active, after a mutant's run was cut off and files were added or
        // changed since, or (suspect) the warm process's own baseline failed after it. If they don't without the files
        // added either, nothing later could be trusted (every mutant would look killed), and the project stops there
        // (M2 T7). With every slot of the run, so no other test process is using the files meanwhile. The mutants that
        // looked detected while the tests failed run again, but for the kills that were checked. True when nothing was
        // wrong.
        string? unsound = null;
        Action<int> runAgain = _ => { };
        // When the whole suite last began and then passed, and the mutants whose runs were cut off since: only their own
        // tests have run after them, so what else they left behind can show later (M2 decision D14).
        var passGate = new object();
        var lastPass = coverageDone;
        var cutOff = new List<(int Id, DateTime At)>();

        void NoteCutOff(int id, DateTime at)
        {
            lock (passGate) cutOff.Add((id, at));
        }

        void Passed(DateTime at)
        {
            lock (passGate)
            {
                if (at > lastPass) lastPass = at;
                cutOff.RemoveAll(c => c.At <= at);
            }
        }

        async Task<bool> CheckTests(int id, DateTime since, bool suspect, MutantClock busy)
        {
            if (!suspect && Untouched()) return true;
            using var lease = await slots.TakeAllAsync(perProcess, stop.Token);
            if (!suspect && Untouched()) return true; // another mutant's check dealt with them
            if (await Pass())
            {
                // Another test project's check moved files aside meanwhile, which may have been this one's: its tests may
                // have failed because of them since this run began.
                if (leftovers.MovedByOthersSince(since))
                {
                    options.Log($"{name}: the tests pass after #{id}, but another test project moved files aside since it began; the mutants detected meanwhile run again");
                    foreach (var other in progress.Verdicts.Disturbed(id, since, DateTime.UtcNow)) runAgain(other);
                    return false;
                }

                var files = leftovers.Since(since).Concat(leftovers.Changed()).ToList();
                if (files.Count > 0)
                    options.Log($"{name}: the tests pass with what was added or changed since #{id} began: {Leftovers.Names(files)}");
                leftovers.Accept();
                return true;
            }

            var moved = leftovers.MoveAside(since);
            var passes = await Pass();
            if (passes)
            {
                options.Log(moved.Count > 0
                    ? $"{name}: the tests failed with no mutant active after #{id} and pass without {Leftovers.Names(moved)}, left by its tests"
                    : $"{name}: the tests failed once with no mutant active after #{id}, then passed");
                foreach (var other in progress.Verdicts.Disturbed(id, since, DateTime.UtcNow)) runAgain(other);
                return false;
            }

            // Nothing more is moved: older files can be the user's. Unless this mutant's run changed a file, the tests may
            // have failed since they last passed as a whole, whichever mutant it was, this one's verdict included.
            DateTime last;
            List<int> earlier;
            lock (passGate) (last, earlier) = (lastPass, cutOff.Select(c => c.Id).Where(c => c != id).Distinct().ToList());
            var own = leftovers.ChangedSince(since);
            progress.Verdicts.Disturbed(own ? id : null, own || since < last ? since : last, DateTime.UtcNow);
            var changed = leftovers.Changed();
            unsound = $"the tests fail with no mutant active since the run of mutant #{id} was cut off"
                      + (earlier.Count == 0 ? "" : $", or one before it ({string.Join(", ", earlier.Take(3).Select(e => $"#{e}"))}{(earlier.Count > 3 ? $" and {earlier.Count - 3} more" : "")})")
                      + (changed.Count == 0 ? "" : $" (files changed since the start: {Leftovers.Names(changed)})")
                      + (own || leftovers.Since(last) is not { Count: > 0 } added ? "" : $" (files added since they last passed: {Leftovers.Names(added)})");
            options.Log($"{name}: {unsound}; no further mutant is run here{(changed.Count == 0 ? "" : $". Changed: {string.Join(", ", changed)}")}");
            await stop.CancelAsync();
            return false;

            bool Untouched() => leftovers.Since(since).Count == 0 && leftovers.Changed().Count == 0 && !leftovers.MovedByOthersSince(since);

            async Task<bool> Pass()
            {
                var at = DateTime.UtcNow;
                var passes = (await Timed(WholeSuite, busy)).ExitCode == 0;
                if (passes) Passed(at);
                return passes;
            }
        }

        Task<TestProcess.Result> WholeSuite() =>
            TestProcess.RunAsync(testAssembly, options.Environment, options.BaselineTimeout, stop.Token);

        // Once the warm mutants are done, and again once every mutant is, if a run was cut off since the whole suite last
        // passed: whether it still does. The kills in the warm processes were checked, but not those in fresh ones, nor
        // the hangs and crashes.
        async Task CheckAtTheEnd()
        {
            int last;
            lock (passGate)
            {
                if (cutOff.Count == 0) return;
                last = cutOff[^1].Id;
            }

            var (at, busy) = (DateTime.UtcNow, new MutantClock());
            var run = await InSlot(WholeSuite, busy, perProcess);
            options.Log($"{name}: the whole suite, after the runs that were cut off: exit {run.ExitCode}, {busy.Time.TotalMilliseconds:F0} ms");
            if (run.ExitCode == 0) Passed(at);
            // Nothing older than this check is moved aside: each cut-off run's own check dealt with what it left among the
            // watched folders, so what makes the suite fail now is elsewhere, or older files the tests passed with.
            else await CheckTests(last, at, true, busy);
        }

        // 2. The warm process, started beside the coverage run. Its memory is granted over the budget if need be, as the
        // project can't do without it.
        var tests = await warmStart.ClaimAsync();
        progress.Known = progress.Known with { Tests = tests, WarmStart = warm.StartTime, WarmBaseline = warm.Baseline };
        warmMemory.Lease = slots.Reserve(perProcess, force: true);

        // Fresh processes (M2 decision D2), each with a control file of its own; and the tests' groups (class, fixture
        // or Expecto list), from discovery in a process of its own, for the class-first per-test map and the
        // fresh-process map, whichever needs them first.
        var fresh = new FreshServer(testAssembly, workDirectory, name, hitCapacity, options, firstFailure, stop.Token);
        Task<Dictionary<string, string>?>? groupsTask = null;
        var groupsGate = new object();

        // Discovery's time counts toward the map that asked first.
        var discoveryBusy = new MutantClock();
        MutantClock? discoveryFor = null;

        Task<Dictionary<string, string>?> Groups(MutantClock busy)
        {
            lock (groupsGate)
            {
                discoveryFor ??= busy;
                return groupsTask ??= Discover();
            }
        }

        async Task<Dictionary<string, string>?> Discover()
        {
            try
            {
                return await InSlot(() => fresh.DiscoverGroupsAsync(options.LimitFor(baseline.Duration)), discoveryBusy, perProcess);
            }
            catch (Exception e) when (e is not (FrameworkFailureException or OperationCanceledException))
            {
                options.Log($"{name}: test discovery failed ({e.InnerException?.GetType().Name ?? e.GetType().Name})");
                return null;
            }
        }

        // More warm servers (M2 decision D8), each with a control file of its own, and holding its memory while it lives: one
        // that doesn't fit in the run's memory now isn't started (null), nor is one that fails to; its share goes to the
        // others. Registered as they're made, so they're stopped whatever happens to the others.
        var made = new ConcurrentBag<(WarmServer Server, ControlFile Control, RunSlots.Lease Memory)>();
        var starting = new List<(Task<WarmServer?> Server, CancellationTokenSource Abort)>();
        var helping = new List<Task>(); // helpers waiting to map, or mapping
        await using var extraServers = new ExtraServers(made, starting, helping, stop, options.Log);
        var noMemory = 0;
        var numbered = 0;

        void StartMore(int count, Action<Task<WarmServer?>>? then = null)
        {
            for (var i = 0; i < count; i++)
            {
                var abort = new CancellationTokenSource();
                var server = StartServer(abort.Token);
                starting.Add((server, abort));
                then?.Invoke(server);
            }
        }

        async Task<WarmServer?> StartServer(CancellationToken abort)
        {
            // Room is left for a fresh process when more than a few mutants need one: they'd otherwise all wait for the
            // warm servers to finish. (Another test project can still take it.)
            var spare = toTest.Count(id => once.Contains(id) || lazyWarm.Contains(id)) >= options.Parallel ? perProcess : 0;
            if (slots.Reserve(perProcess, force: false, spare) is not { } memory)
            {
                Interlocked.Increment(ref noMemory);
                return null;
            }

            var i = Interlocked.Increment(ref numbered);
            var c = new ControlFile(Path.Combine(workDirectory, $"{name}.control-{i}"), hitCapacity);
            var server = new WarmServer(testAssembly, c, options, firstFailure, stop.Token);
            made.Add((server, c, memory));
            try
            {
                await InSlot(() => server.StartAsync(abort));
                return server;
            }
            catch (Exception e) when (!stop.IsCancellationRequested)
            {
                if (!abort.IsCancellationRequested)
                    options.Log($"{name}: warm server {i + 1} didn't start ({e.Message}); its share goes to the others");
                await server.DisposeAsync(); // its process can be running still, when its baseline failed
                memory.Dispose();
                return null;
            }
        }

        // Phases' times are time running tests (M2 T6): with several test projects sharing the slots, the time waiting
        // for one isn't the phase's cost. The map's is the first server's, which is at it from start to end.
        var testMapBusy = new MutantClock();

        // Maps the tests with the first server, and with helpers where they pay: those join once their baselines are done,
        // and go on to the mutants. Ends with the last test: a helper still starting, or waiting for a slot, isn't waited for.
        async Task MapTests(IReadOnlyCollection<string> tests, ConcurrentDictionary<string, WarmServer.SoloRun> into)
        {
            var queue = new ConcurrentQueue<string>(tests);
            var mapping = new List<Task>(); // the helpers', under its own lock
            var over = false;

            async Task Help(Task<WarmServer?> starts)
            {
                if (await starts is not { } server || queue.IsEmpty) return;
                await InSlot(async () =>
                {
                    Task maps;
                    lock (mapping)
                    {
                        if (over) return false;
                        maps = server.MapTestsAsync(queue, into, helper: true);
                        mapping.Add(maps);
                    }

                    await maps;
                    return true;
                });
            }

            var starts = new List<Task<WarmServer?>>();

            void StartHelpers(int count) => StartMore(count, server =>
            {
                starts.Add(server);
                helping.Add(Help(server));
            });

            // A check of the shared map: every server takes part (a helper that isn't ready when the map ends doesn't).
            if (options.MapServers is { } asked)
            {
                StartHelpers(asked - 1);
                await Task.WhenAll(starts);
            }

            // The first server asks for its slot before the helpers do: it's ready, and they'd fill them with baselines.
            var first = InSlot(async () =>
            {
                await warm.MapTestsAsync(queue, into, helper: false);
                return true;
            }, testMapBusy);
            if (options.MapServers is null) StartHelpers(MapServers(options.Parallel, warm.Baseline, tests.Count) - 1);
            await first;
            List<Task> last;
            lock (mapping) (over, last) = (true, [.. mapping]);
            await Task.WhenAll(last);
            if (last.Count > 0) options.Log($"{name}: {last.Count + 1} warm servers shared the per-test coverage");
        }

        Dictionary<string, WarmServer.SoloRun>? map = null;
        Dictionary<int, List<string>>? uidsReaching = null;
        // The per-test map pays when the mutants it serves would otherwise cost more with the whole suite (M2 decision
        // D5): a changed-code run often has a handful, where mapping a large suite costs minutes. A per-class sample
        // needs it for the classes.
        // Only passing tests are mapped. Without the map, mutants have no tests listed as covering them (unknown, not
        // none) and no cost class.
        var warmMutants = toTest.Count(id => !once.Contains(id));
        var mapTests = options.SelectTests &&
                       (options.SamplePerClass is not null || options.TestMap != TestMap.Auto ||
                        MapPays(warmMutants, warm.Baseline, warm.Passing.Count));
        if (options.SelectTests && !mapTests)
            options.Log($"{name}: no per-test map: {warmMutants} warm mutant(s) with the whole suite (about "
                        + $"{warmMutants * warm.Baseline.TotalSeconds:F0} s) cost less than mapping {warm.Passing.Count} tests "
                        + $"(about {MapCost(warm.Baseline, warm.Passing.Count):F0} s)");
        if (mapTests)
        {
            // Class first when the mutants are few beside the tests (a changed-code run): most classes then reach none,
            // and their tests needn't run alone. Every covered mutant is a target, run or not (a sample's report classes
            // the ones it leaves out), once-per-process ones included, as the report lists their tests too.
            // Provisional until estimates (M2 decision D6).
            var warmTargets = covered;
            var classFirst = options.TestMap == TestMap.ClassFirst ||
                             (options.TestMap == TestMap.Auto && options.SamplePerClass is null &&
                              warmTargets.Count * ClassFirstRatio < warm.Passing.Count);
            var groups = classFirst ? await Groups(testMapBusy) : null;
            var solo = new ConcurrentDictionary<string, WarmServer.SoloRun>();
            await MapTests(groups is null
                ? warm.Passing
                : await InSlot(() => warm.MapGroupsAsync(groups, warmTargets, solo), testMapBusy), solo);
            map = warm.Passing.Where(solo.ContainsKey).ToDictionary(uid => uid, uid => solo[uid]);
            uidsReaching = new Dictionary<int, List<string>>();
            foreach (var run in map.Values)
                foreach (var id in run.Ids.Where(covered.Contains))
                    (uidsReaching.TryGetValue(id, out var l) ? l : uidsReaching[id] = []).Add(run.Uid);
            foreach (var (id, uids) in uidsReaching)
                testsReaching[id] = uids.Select(u => warm.Names.GetValueOrDefault(u, u)).Order(StringComparer.Ordinal).ToList();
            options.Log($"{name}: per-test coverage of {map.Count} tests in {testMapBusy.Time.TotalSeconds:F1} s");
        }

        // Test discovery counts toward the map that asked for it first (the fresh-process map uses it too).
        var testMap = testMapBusy.Time + (discoveryFor == testMapBusy ? discoveryBusy.Time : TimeSpan.Zero);

        progress.Known = progress.Known with { TestMap = testMap, TestMapGroups = warm.MapGroups };

        // The tests' display names as the first server knows them now: workers read them while that server, running
        // mutants, may still add to its own copy.
        var testNames = new Dictionary<string, string>(warm.Names);

        // The tests that reach a mutant, when they can be run alone: null means the whole suite.
        List<string>? Selection(int id) =>
            uidsReaching is not null && uidsReaching.TryGetValue(id, out var uids) &&
            uids.All(u => map![u].Duration is not null)
                ? uids
                : null;

        // A class needs the map: without it, how many tests a mutant would select isn't known.
        if (mapTests)
            foreach (var id in covered.Where(id => !once.Contains(id)))
                planned[id] = Selection(id) is { } s ? ClassOf(s.Count, tests) : CostClass.WarmWide;

        if (options.SamplePerClass is { } perClass)
        {
            toTest = SamplePerClass(toTest, planned, perClass, options.Seed);
            if (options.SampleClasses is { } only)
                toTest = toTest.Where(id => only.Contains(planned[id])).ToList();
            progress.ToTest = toTest;
            options.Log($"{name}: sampling at most {perClass} mutants per cost class: {toTest.Count} to run");
        }

        // A coverage map of which tests reach what when each runs in a new process, built the first time a mutant
        // needs one.
        List<FreshUnit>? freshUnits = null;
        Dictionary<int, List<FreshUnit>>? reachingUnits = null;
        // Summed over its units, which run at once: what the map would take with one process at a time.
        var freshMapBusy = new MutantClock();

        // The map pays only when it saves more than it costs: each unit is a launch and a process's start-up (about
        // twice the warm server's start), and the units run every test once between them; without it, each mutant
        // that needs a fresh process runs the whole suite in one. Decided once, from the mutants known to need one
        // or likely to (per-instance lazies go fresh unless killed warm).
        var freshPlanned = toTest.Count(id => once.Contains(id) || lazyWarm.Contains(id));
        bool? mapPays = null;

        // Built once, whichever worker asks first; the others wait for it.
        Task<List<FreshUnit>?>? freshMapTask = null;
        var freshGate = new object();

        // Tells the estimate what each mutant should cost; again, for good, once the fresh-process map is settled.
        Action<bool> publish = _ => { };

        Task<List<FreshUnit>?> FreshMap()
        {
            lock (freshGate) return freshMapTask ??= BuildFreshMapOnce();
        }

        async Task<List<FreshUnit>?> BuildFreshMapOnce()
        {
            try
            {
                var map = await BuildFreshMap();
                publish(true);
                return map;
            }
            catch (Exception e) when (e is not (FrameworkFailureException or OperationCanceledException))
            {
                // Built whole or not at all: whatever failed, the mutants run the whole suite.
                options.Log($"{name}: the fresh-process map failed ({e.GetType().Name}: {e.Message}); fresh runs use the whole suite");
                mapPays = false;
                publish(true);
                return null;
            }
        }

        async Task<List<FreshUnit>?> BuildFreshMap()
        {
            var passing = warm.Passing;
            var perTest = passing.Count * Math.Max(warm.StartTime.TotalSeconds, 0.05) <= PerTestBudget.TotalSeconds;
            var groups = new Dictionary<string, string>();
            if (!perTest)
            {
                if (await Groups(freshMapBusy) is not { } found)
                {
                    // Too many tests to run each alone: without groups, the whole suite is the cheaper choice.
                    options.Log($"{name}: without the tests' groups, fresh runs use the whole suite");
                    mapPays = false;
                    return null;
                }

                groups = found;
            }

            var units = passing
                .GroupBy(uid => perTest ? uid : groups.GetValueOrDefault(uid, $"test {uid}"))
                .Select(g => g.ToList())
                .ToList();
            var unitCost = 2 * Math.Max(warm.StartTime.TotalSeconds, 0.05);
            var mapCost = units.Count * unitCost + baseline.Duration.TotalSeconds;
            var wholeCost = freshPlanned * (baseline.Duration.TotalSeconds + unitCost);
            mapPays = options.FreshTests is FreshTests.Selected or FreshTests.Both || mapCost < wholeCost;
            if (mapPays == false)
            {
                options.Log($"{name}: no fresh-process map: {units.Count} {(perTest ? "tests" : "groups")} would cost about "
                            + $"{mapCost:F0} s, more than {freshPlanned} whole-suite runs (about {wholeCost:F0} s)");
                return null;
            }

            var unitLimit = options.LimitFor(baseline.Duration);
            // Without the per-test map, the first unit learns whether uids select anything (Expecto's don't), so the
            // others don't pay a second launch each to find out. Then the rest run at once, up to the project's limit.
            var byName = false;

            async Task<FreshUnit> Unit(List<string> uids)
            {
                List<string> ByName() => uids.Select(u => testNames.GetValueOrDefault(u, u)).Distinct().ToList();
                // Select as the per-test map found works (uid, or display name for Expecto); without it, by uid first.
                var selectors = map is null && byName
                    ? ByName()
                    : uids.Select(u => map?.GetValueOrDefault(u)?.Selector ?? u).Distinct().ToList();
                // A unit that fails (killed for memory included) just leaves its mutants to the whole suite.
                var r = await InSlot(() => fresh.RunAsync(-1, selectors, unitLimit), freshMapBusy, perProcess);
                if (r.Finals.Count == 0 && !r.TimedOut && r.Crash is null && !byName)
                {
                    selectors = ByName();
                    r = await InSlot(() => fresh.RunAsync(-1, selectors, unitLimit), freshMapBusy, perProcess);
                }

                var usable = !r.TimedOut && r.Crash is null && r.Finals.Count >= uids.Count &&
                             !r.Finals.Values.Any(WarmServer.IsFailure);
                if (!usable)
                    options.Log($"  fresh-process map: {uids.Count} test(s) from '{testNames.GetValueOrDefault(uids[0], uids[0])}' "
                                + (r.TimedOut ? "timed out" : r.Crash is { } c ? $"crashed ({c})" : $"gave {r.Finals.Count} results, {r.Finals.Values.Count(WarmServer.IsFailure)} failing")
                                + " alone; the mutants they reach run the whole suite");
                return new FreshUnit(uids, selectors, usable, r.Finals.Keys.ToHashSet(), r.Elapsed, r.Hits, r.Silence ?? TimeSpan.Zero);
            }

            if (units.Count == 0)
            {
                mapPays = false;
                return null;
            }

            var first = await Unit(units[0]);
            byName = map is null && first.Selectors.Count > 0 && !first.Selectors.SequenceEqual(units[0]) &&
                     first.Results.Count > 0;
            var built = new List<FreshUnit> { first };
            built.AddRange(await ForEachLimited(units.Skip(1).ToList(), options.Parallel, Unit));

            var reaching = new Dictionary<int, List<FreshUnit>>();
            foreach (var unit in built)
                foreach (var id in unit.Hits)
                    (reaching.TryGetValue(id, out var l) ? l : reaching[id] = []).Add(unit);
            lock (freshGate) (freshUnits, reachingUnits) = (built, reaching);
            options.Log($"{name}: fresh-process map of {built.Count} {(perTest ? "tests" : "groups")}");
            return built;
        }

        var wholeSuite = new FreshSelection(null, null, tests, baseline.Duration, warm.LongestSilence(null));

        async Task<FreshSelection> FreshTestsFor(int id)
        {
            if (!options.SelectTests || options.FreshTests == FreshTests.All || await FreshMap() is null)
                return wholeSuite;
            var selection = MappedFreshTests(id);
            if (selection.Uids is null) return selection;
            var names = selection.Uids.Select(u => testNames.GetValueOrDefault(u, u)).Order(StringComparer.Ordinal).ToList();
            lock (testsReaching) testsReaching[id] = names;
            return selection;
        }

        // As the fresh-process map has them now: the whole suite without it.
        FreshSelection MappedFreshTests(int id)
        {
            Dictionary<int, List<FreshUnit>>? reaching;
            lock (freshGate) reaching = reachingUnits;
            if (reaching is null || !reaching.TryGetValue(id, out var units) || units.Count == 0 || units.Any(u => !u.Usable))
                return wholeSuite;
            var uids = units.SelectMany(u => u.Uids).Distinct().ToList();
            var expected = TimeSpan.FromTicks(Math.Min(units.Sum(u => u.Elapsed.Ticks), baseline.Duration.Ticks));
            return new FreshSelection(units.SelectMany(u => u.Selectors).Distinct().ToList(), uids,
                units.SelectMany(u => u.Results).Distinct().Count(), expected,
                // What the baseline doesn't charge to these tests (an initializer another test ran first) shows in
                // their units' own runs.
                units.Select(u => u.Silence).Append(warm.LongestSilence(uids)).Max());
        }

        var freshCompared = 0;
        var freshDiffering = new List<int>();

        // With FreshTests.Both: the selected tests' verdict, checked against the whole suite's.
        async Task<MutantOutcome> Fresh(int id, string why, MutantClock busy)
        {
            var outcome = await FreshOnce(id, why, selectedTests: true, busy);
            if (options.FreshTests != FreshTests.Both || outcome.Selected is null) return outcome;
            var whole = await FreshOnce(id, why, selectedTests: false, busy);
            var agree = VerdictClass(outcome.Status) == VerdictClass(whole.Status);
            lock (freshDiffering)
            {
                freshCompared++;
                if (!agree) freshDiffering.Add(id);
            }

            options.Log($"  {name} #{id} both ways: selected {outcome.Status}, whole suite {whole.Status}{(agree ? "" : " (DIFFERENT)")}");
            return outcome with { Note = $"{outcome.Note}; the whole suite: {whole.Status}" };
        }

        async Task<MutantOutcome> FreshOnce(int id, string why, bool selectedTests, MutantClock busy)
        {
            var selection = selectedTests ? await FreshTestsFor(id) : wholeSuite;
            var limit = options.LimitFor(selection.Expected);
            TimeSpan? Stall() => options.Stalls == Stalls.Ignore ? null : options.StallFor(selection.Longest);
            // A run killed with SIGKILL while others ran runs again alone: the kernel's out-of-memory killer picks the
            // largest process, which says nothing about its mutant (M2 T6: FSharpx's survivors reported crashed).
            async Task<FreshServer.Run> Run(int active, IReadOnlyCollection<string>? selectors)
            {
                var (run, shared) = await InSlotSharing(() => fresh.RunAsync(active, selectors, limit, Stall()), busy, perProcess);
                if (!run.Killed || !shared) return run;
                options.Log($"  {name} #{id}: a fresh process was killed (SIGKILL) while other test processes ran; running it again alone");
                why += "; run again alone, as a process was killed (SIGKILL) while other test processes ran";
                return await Alone(() => fresh.RunAsync(active, selectors, limit, Stall()), busy, perProcess);
            }

            var since = DateTime.UtcNow;
            var r = await Run(id, selection.Selectors);
            if (!r.Hits.Contains(id) && !r.TimedOut && r.Crash is null && selection.Selectors is not null)
            {
                // The tests that reached it alone didn't reach it with the mutant active: the whole suite decides.
                selection = wholeSuite;
                limit = options.LimitFor(selection.Expected);
                r = await Run(id, null);
                why += "; the whole suite, as the tests that reach it didn't run it";
            }

            if (r.CutOff)
            {
                NoteCutOff(id, DateTime.UtcNow);
                await CheckTests(id, since, false, busy);
            }

            MutantOutcome Outcome(MutantStatus status, string note) =>
                new(id, status, r.Elapsed, RunMode.Fresh, $"{why}; {note}")
                {
                    KilledBy = status == MutantStatus.Killed && WarmServer.Foreign(r.Finals, warm.Known) is null ? r.FirstFailed : null,
                    Tests = r.Finals.Count,
                    Selected = selection.Uids?.Count,
                    Expected = selection.Expected,
                    Limit = limit,
                    StallLimit = Stall(),
                    Silence = r.Silence,
                    StalledAt = r.StalledAt,
                };

            var ran = r.Hits.Contains(id);
            // A hang or crash counts even when the hit map doesn't show the site (M1's cold runs, judged by exit code,
            // counted it too): a child process the tests start may not share the map.
            if (r.TimedOut)
                return Outcome(MutantStatus.Timeout, ran ? r.Stopped : $"{r.Stopped}, its site not seen to run");
            if (r.Crash is { } crash)
                return Outcome(MutantStatus.RuntimeError, $"the test process failed ({crash})" + (ran ? "" : ", its site not seen to run"));
            // Its site never ran while it was active: the tests' results say nothing about it.
            if (!ran) return Outcome(MutantStatus.Ignored, "its site never ran while it was active, so no verdict");

            if (WarmServer.Foreign(r.Finals, warm.Known) is { } node)
            {
                // A failure outside the baseline's tests: the mutant broke test loading (a kill), unless the same
                // selection fails that way with no mutant active too.
                var check = await Run(-1, selection.Selectors);
                return !check.TimedOut && check.Crash is null && WarmServer.Foreign(check.Finals, warm.Known) is null &&
                       !check.Finals.Values.Any(WarmServer.IsFailure)
                    ? Outcome(MutantStatus.Killed, $"a failure outside any test (node '{node}'), which the run with no mutant active didn't have")
                    : Outcome(MutantStatus.Ignored, $"a failure outside any test (node '{node}'), and the run with no mutant active failed too, so no verdict");
            }

            var failed = r.Finals.Values.Count(WarmServer.IsFailure);
            if (failed > 0) return Outcome(MutantStatus.Killed, $"{r.Finals.Count} tests, {failed} failed{(r.CutShort && r.Finals.Count < selection.ExpectedResults ? ", stopped at the first failure" : "")}");
            if (r.Finals.Count < selection.ExpectedResults)
                return Outcome(MutantStatus.RuntimeError, $"only {r.Finals.Count}/{selection.ExpectedResults} results");
            return Outcome(MutantStatus.Survived, $"{r.Finals.Count} tests, 0 failed");
        }

        // 3. The mutants.
        // A run whose process crashed or was stopped: what its tests left behind is dealt with before any other run, as
        // it could fail every one. A crash is tried once more, and counts only if that crashes too: the process an
        // earlier mutant left dying would otherwise blame the next one (M2 T6's VM comparison: a survivor reported
        // crashed when another server ran the mutant before it). A hang isn't, as hangs are where the time goes (D3).
        // A warm server killed with SIGKILL while others ran (restarted since): the mutant runs again on it with no
        // other test process running, as the out-of-memory killer most likely sent it; killed alone, it's the mutant's
        // doing.
        async Task<WarmServer.MutantRun> WarmTry(int id, WarmServer server, WarmServer.Tests? tests, MutantClock busy)
        {
            Task<WarmServer.MutantRun> Run() => server.RunMutantAsync(id, tests, uid => map?.GetValueOrDefault(uid));

            // With whether the tests failed afterwards with no mutant active.
            async Task<(WarmServer.MutantRun Run, bool Disturbed)> Try()
            {
                var (since, restarts) = (DateTime.UtcNow, server.Restarts);
                var (r, shared) = await InSlotSharing(Run, busy, 0);
                var disturbed = await Settle(since, restarts);
                if (!r.Killed || !shared || server.Broken || stop.IsCancellationRequested) return (r, disturbed);
                options.Log($"  {name} #{id}: the warm process was killed (SIGKILL) while other test processes ran; running it again alone");
                (since, restarts) = (DateTime.UtcNow, server.Restarts);
                r = await Alone(Run, busy, 0);
                disturbed = await Settle(since, restarts);
                return (r with
                {
                    Outcome = r.Outcome with { Note = $"{r.Outcome.Note}; run again alone, as the first try's process was killed (SIGKILL) while other test processes ran" },
                }, disturbed);
            }

            async Task<bool> Settle(DateTime since, int restarts)
            {
                if (server.Restarts == restarts) return false;
                NoteCutOff(id, server.CutOffAt);
                if (server.PassedAt is { } at) Passed(at);
                var suspect = server.Suspect;
                if (await CheckTests(id, since, suspect, busy) && !suspect) return false;
                // The process may have read what was there when it started.
                if (!stop.IsCancellationRequested)
                    await InSlot(async () =>
                    {
                        await server.RestartAgainAsync();
                        if (server.PassedAt is { } passed) Passed(passed);
                        return true;
                    }, busy);
                return true;
            }

            var (first, disturbed) = await Try();
            if (first.Crash is not { } crash || first.Killed || server.Broken || stop.IsCancellationRequested) return first;
            var (second, _) = await Try();
            var note = second.Outcome.Note;
            return second with
            {
                // The second try decides, whether its site ran included: the first is the one in doubt.
                Outcome = second.Outcome with
                {
                    Note = disturbed ? $"{note}; the second try, as the first's tests left the others failing ({first.Outcome.Note})"
                        : second.Crash is null ? $"{note}, on a restarted process: the first try crashed it ({crash})"
                        : $"the test process crashed twice, the second time restarted first ({crash}; then {note})",
                },
            };
        }

        // The outcome, or why a fresh process must decide it: that run goes to the queue, not to this server's worker,
        // which could wait for memory its own server holds.
        async Task<(MutantOutcome? Outcome, string Fresh)> Warm(int id, WarmServer warm, MutantClock busy)
        {
            WarmServer.Tests? tests = null;
            if (Selection(id) is { } uids)
                // Select by what worked in the solo run (uid, or display name for Expecto); expect every test those
                // selectors reported then. Solo times include request overhead, so their sum can exceed the whole
                // suite's: a subset never legitimately takes longer than the full baseline.
                tests = new WarmServer.Tests(uids.Select(u => map![u].Selector).Distinct().ToList(), uids,
                    uids.SelectMany(u => map![u].Results).Distinct().Count(), WarmRun(id),
                    uids.Select(u => map![u].Duration!.Value).Append(warm.LongestSilence(uids)).Max());
            var run = await WarmTry(id, warm, tests, busy);
            if (tests is not null)
                run = run with { Outcome = run.Outcome with { Selected = tests.Uids.Count, Expected = tests.Expected } };

            // The tests failed here for another reason than the mutant, or may have: what ran before it in this process
            // or on disk doesn't reach a fresh one.
            async Task<(MutantOutcome?, string)> Doubted(string doubt) =>
                warm.Broken ? (await Cold(id, $"fresh process: {doubt}", busy), "") : (null, $"fresh process: {doubt}");

            if (run.Doubt is { } why) return await Doubted(why);

            // A per-instance lazy: only a kill counts warm. Another object may hold a value computed earlier in this
            // process, unmutated, so anything else is decided in a fresh one.
            if (lazyWarm.Contains(id))
                return run.Executed && run.Outcome.Status == MutantStatus.Killed ? (run.Outcome, "")
                    : warm.Broken ? (await Cold(id, "fresh process: the warm process couldn't restart", busy), "")
                    : (null, "fresh process: in a lazy value the warm process may have computed already");

            if (run.Executed) return (run.Outcome, "");
            // A timeout or crash whose recovery failed: the warm process is gone, so the retry runs cold.
            if (warm.Broken) return (await Cold(id, "fresh process: the warm process couldn't restart", busy), "");

            // Its site never ran while it was active, so the verdict says nothing about it (M0's closing review: a bad
            // control file, or tests that don't reach it this time). The full suite gets one more try.
            if (tests is not null)
            {
                var full = await WarmTry(id, warm, null, busy);
                if (full.Doubt is { } doubt) return await Doubted(doubt);
                // The first try's outcome stays in the note: a hang or crash there restarted the process.
                if (full.Executed)
                    return (full.Outcome with { Note = $"full suite, as the tests that reach it didn't run it ({FirstTry(run.Outcome)}): {full.Outcome.Note}" }, "");
                if (warm.Broken) return (await Cold(id, "fresh process: the warm process couldn't restart", busy), "");
                return (null, $"fresh process: its site never ran in the warm process (selected tests, {FirstTry(run.Outcome)}; the full suite, {FirstTry(full.Outcome)})");
            }

            // Still not run warm: code that runs once per process without coverage seeing it so, a hang or crash
            // before the site ran (in a child process, say, whose hits the warm hit map doesn't see), or tests that
            // don't reach it this time. A fresh process, with the mutant active from the start, decides it.
            return (null, $"fresh process: its site never ran in the warm process ({FirstTry(run.Outcome)})");
        }

        // Warm servers (M2 decision D8): the first, which has the baseline and the per-test map, and as many more as the
        // warm work pays for, each with a control file of its own. A server that can't start is left out; its share
        // goes to the others.
        TimeSpan WarmRun(int id) =>
            Selection(id) is { } uids
                ? TimeSpan.FromTicks(Math.Min(uids.Sum(u => map![u].Duration!.Value.Ticks), warm.Baseline.Ticks))
                : warm.Baseline;

        var warmIds = toTest.Where(id => !once.Contains(id)).ToList();
        var serverCount = ServersFor(options.Parallel, warmIds.Select(WarmRun).ToList(), warm.Baseline);
        // Where the memory holds fewer processes than may run at once, the warm servers share it with the fresh processes
        // by the work each has, so neither kind waits for the other to end; a budget has the warm mutants go first.
        var room = perProcess > 0 ? (int)Math.Min(slots.Memory / perProcess, options.Parallel) : options.Parallel;
        var alwaysFresh = toTest.Count(once.Contains); // not the lazies, which the warm servers begin
        var most = !options.OutOfTime.CanBeCanceled && alwaysFresh > 0 && room < options.Parallel
            ? ServersBesideFresh(room, TimeSpan.FromSeconds(warmIds.Sum(id => WarmRun(id).TotalSeconds)), alwaysFresh, baseline.Duration)
            : Math.Max(1, options.Parallel);
        serverCount = Math.Min(serverCount, most);
        // Those that helped with the per-test map are there already, however many pay now. One that broke meanwhile, or
        // whose memory the fresh processes have more use for, gives it back; those still starting are given up where enough are ready, so no mutant waits for them; and more
        // are started for those missing.
        var ready = new List<WarmServer>();
        // Split now: one can finish starting while another is being stopped.
        var late = starting.Where(s => !s.Server.IsCompleted).ToList();
        foreach (var (server, _) in starting.Except(late).ToList())
        {
            if (await server is not { } s) continue;
            if (!s.Broken && ready.Count < most - 1)
            {
                ready.Add(s);
                continue;
            }


            await s.DisposeAsync();
            made.First(m => m.Server == s).Memory.Dispose();
        }

        var missing = Math.Max(0, serverCount - 1 - ready.Count);
        foreach (var (_, abort) in late.Skip(missing)) await abort.CancelAsync();
        late = late.Take(missing).ToList();
        noMemory = 0; // it's what fits now that counts
        var before = starting.Count;
        StartMore(missing - late.Count);
        var started = await Task.WhenAll(late.Concat(starting.Skip(before)).Select(s => s.Server));
        var servers = new List<WarmServer> { warm };
        servers.AddRange(ready);
        servers.AddRange(started.OfType<WarmServer>());
        if (noMemory > 0)
            options.Log($"{name}: {noMemory} more warm server(s) would have paid, but didn't fit in the run's memory");
        // A server that broke (its restart failed) has no process: its memory goes back at once.
        var memoryOf = made.ToDictionary(m => m.Server, m => (RunSlots.Lease?)m.Memory);
        memoryOf[warm] = warmMemory.Lease;
        if (servers.Count > 1)
            options.Log($"{name}: {servers.Count} warm servers share {warmIds.Count} warm mutants");

        // Workers: one per warm server, taking warm mutants first; and, while fresh-process mutants wait, more
        // without a server, up to the project's limit.
        // Planned costs, and the order that tells soonest how long the rest takes (M2 decision D6).

        PlannedMutant PlanOf(int id)
        {
            TimeSpan Stopped(TimeSpan expected, TimeSpan longest)
            {
                var (limit, stall) = (options.LimitFor(expected), options.StallFor(longest));
                return stall < limit && options.Stalls == Stalls.Stop ? stall : limit;
            }

            PlannedMutant Fresh(FreshSelection s) =>
                new(id, CostClass.Fresh, s.Expected, Stopped(s.Expected, s.Longest) + warm.StartTime);

            if (once.Contains(id)) return Fresh(MappedFreshTests(id));
            var expected = WarmRun(id);
            var inWarm = new PlannedMutant(id, planned.GetValueOrDefault(id, CostClass.WarmWide), expected,
                // A restarted process runs the mutant's own tests. One that has been restarted gives the next hang more time,
                // if its tests are new to it.
                Stopped(expected, warm.LongestSilence(Selection(id))) + warm.FirstRunExtra + warm.StartTime + expected);
            // Most per-instance lazies run again in a fresh process.
            return lazyWarm.Contains(id)
                ? inWarm with { Expected = expected + MappedFreshTests(id).Expected }
                : inWarm;
        }

        var plan = toTest.Select(PlanOf).ToList();
        // A project that runs one test process at a time has one worker, as its tests may share files: what a mutant's
        // run left behind is dealt with before the next begins. It takes both kinds in one order, so the estimate sees
        // both early, if the server and a fresh process beside it fit well within the run's memory, held for both from
        // here on. If not, the fresh ones follow once the server has stopped.
        var serial = options.Parallel <= 1 && slots.Memory / 4 >= perProcess;
        var fits = perProcess > 0 ? (int)Math.Clamp(slots.Memory / perProcess, 1, options.Parallel) : options.Parallel;
        if (serial && toTest.Any(once.Contains))
        {
            besideWarm.Lease = slots.Reserve(perProcess, force: true);
            perProcess = 0; // held: a run takes a slot only
        }

        // With a time budget, the order that gives the most verdicts instead (D7).
        var budgeted = options.OutOfTime.CanBeCanceled;
        List<int> InOrder(IEnumerable<PlannedMutant> mutants) =>
            budgeted ? BudgetOrder.Of(mutants, options.First) : CalibrationOrder.Of(mutants.ToList(), options.Seed);

        var warmOrder = InOrder(plan.Where(m => serial || !once.Contains(m.Id)));
        // The first in a fresh process settles what they all cost, so it goes first.
        if (!budgeted && warmOrder.FindIndex(once.Contains) is > 0 and var first)
        {
            warmOrder.Insert(0, warmOrder[first]);
            warmOrder.RemoveAt(first + 1);
        }

        var warmQueue = new ConcurrentQueue<int>(warmOrder);
        // With a budget, the changed code's mutants that need a fresh process wait for no others.
        var urgent = new ConcurrentQueue<int>(
            InOrder(plan.Where(m => budgeted && !serial && once.Contains(m.Id) && options.First.Contains(m.Id))));
        var freshQueue = new ConcurrentQueue<int>(
            InOrder(plan.Where(m => !serial && once.Contains(m.Id) && !urgent.Contains(m.Id))));
        // Mutants the warm run couldn't decide: why, and the time they've taken so far.
        var followUps = new ConcurrentDictionary<int, (string Why, MutantClock Busy)>();

        void EnqueueFresh(int id) => (budgeted && options.First.Contains(id) ? urgent : freshQueue).Enqueue(id);

        // In a fresh process: the warm servers can have stopped, as no warm mutant was left.
        void RunAgain(int id)
        {
            options.Log($"  {name} #{id} runs again: files another mutant's run left behind may have failed its tests");
            followUps[id] = ("fresh process: run again, as files another mutant's run left behind may have failed its tests", new MutantClock());
            EnqueueFresh(id);
            options.Progress?.Reopen(id);
        }

        runAgain = RunAgain;

        async Task RunMutant(int id, WarmServer? server)
        {
            var started = DateTime.UtcNow;
            try
            {
                await RunMutantFrom(started, id, server);
            }
            catch (Exception) when (stop.IsCancellationRequested)
            {
                // Stopped before its leftovers could be dealt with, if they're that: the mutants detected since it began
                // aren't known to be, and count as not run.
                // Files changed before it began aren't its doing; when one went isn't known, so a deletion counts.
                if (leftovers.Since(started).Count > 0 || leftovers.ChangedSince(started) || leftovers.Changed().Any(f => !File.Exists(f)))
                    progress.Verdicts.Disturbed(id, started, DateTime.UtcNow);
                throw;
            }
        }

        async Task RunMutantFrom(DateTime started, int id, WarmServer? server)
        {
            var busy = new MutantClock();
            MutantOutcome? outcome;
            var follows = followUps.TryRemove(id, out var earlier);
            options.Progress?.Begin(id, follows ? earlier.Busy : busy);
            if (follows)
            {
                busy = earlier.Busy;
                outcome = await Fresh(id, earlier.Why, busy);
            }
            else if (once.Contains(id))
            {
                outcome = await Fresh(id, "fresh process: reached from once-per-process code", busy);
            }
            else if (server is null || server.Broken)
            {
                outcome = await Cold(id, "fresh process: the warm process couldn't restart", busy);
            }
            else
            {
                (outcome, var why) = await Warm(id, server, busy);
                if (outcome is null)
                {
                    // This worker takes it, once no warm mutant is left, unless another does first.
                    followUps[id] = (why, busy);
                    EnqueueFresh(id);
                    return;
                }
            }

            cancel.ThrowIfCancellationRequested();

            // Its time running tests, not the time it waited for a slot or for the fresh-process map.
            // The killing test by the name the tests that reach it are listed by.
            outcome = outcome with
            {
                Elapsed = busy.Time,
                KilledBy = outcome.KilledBy is { } uid ? testNames.GetValueOrDefault(uid, uid) : null,
            };
            options.Progress?.Finish(id, outcome.Elapsed);
            if (!progress.Verdicts.Record(outcome, started, DateTime.UtcNow))
            {
                RunAgain(id);
                return;
            }

            options.Log($"  {name} #{id} {outcome.Status} {outcome.Duration.TotalMilliseconds:F0} ms ({outcome.Mode}): {outcome.Note}");
        }

        // A worker whose server broke leaves warm mutants to the healthy servers, unless none is left: then they
        // run cold. The first failure stops every worker (the others' results would be thrown away with it), and
        // is the one reported.
        Exception? fault = null;

        // Whether its process is gone: a failure here isn't the remaining mutants'. Its memory then stays held, and the
        // finally below tries again.
        async Task<bool> Stopped(WarmServer server)
        {
            try
            {
                await server.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(60));
                return true;
            }
            catch (Exception e)
            {
                options.Log($"{name}: a warm server didn't stop ({e.GetType().Name}: {e.Message})");
                return false;
            }
        }

        var warmLeft = servers.Count;

        async Task Worker(WarmServer? server)
        {
            var stopped = false;
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    // It broke, or no warm mutant is left to take (none is ever added): its process goes, and its
                    // memory with it, for the fresh processes to come. What they ask of the first server (its
                    // tests, names and times) outlives its process.
                    if (server is not null && !stopped && (server.Broken || warmQueue.IsEmpty))
                    {
                        stopped = true;
                        if (await Stopped(server)) memoryOf[server]?.Dispose();
                        if (Interlocked.Decrement(ref warmLeft) == 0) await CheckAtTheEnd();
                    }

                    if (server is null && urgent.TryDequeue(out var changed))
                    {
                        await RunMutant(changed, server);
                        continue;
                    }

                    // With a time budget the warm mutants, the cheap ones, go before those that need a fresh process, if
                    // their servers can fill every slot.
                    if (server is null && budgeted && servers.Count >= options.Parallel && !warmQueue.IsEmpty)
                    {
                        await Task.Delay(100, stop.Token);
                        continue;
                    }

                    var takesWarm = server is not null && (!server.Broken || servers.All(s => s.Broken));
                    if (takesWarm && warmQueue.TryDequeue(out var w)) await RunMutant(w, server);
                    else if (urgent.TryDequeue(out var u)) await RunMutant(u, server);
                    else if (freshQueue.TryDequeue(out var f)) await RunMutant(f, server);
                    else break;
                }
            }
            catch (Exception e) when (stop.IsCancellationRequested)
            {
                // Stopped, which can fail what uses a test process in any way.
                if (e is not OperationCanceledException) options.Log($"{name}: stopped ({e.GetType().Name}: {e.Message})");
            }
            catch (Exception e)
            {
                Interlocked.CompareExchange(ref fault, e, null);
                await stop.CancelAsync();
            }
        }

        // One at least, so the estimate sees what fresh processes cost before the warm mutants are done. Every worker
        // still waits for a place to run tests.
        var lazyFirst = budgeted && toTest.Exists(id => lazyWarm.Contains(id) && options.First.Contains(id));
        var serverless = options.Parallel <= 1 || (freshQueue.IsEmpty && urgent.IsEmpty && !lazyFirst)
            ? 0
            : Math.Max(1, options.Parallel - servers.Count);
        publish = settled => options.Progress?.Plan(toTest.Select(PlanOf).ToList(), Math.Min(servers.Count, fits),
            Math.Min(Math.Min(servers.Count + serverless, options.Parallel), fits), settled);
        // The first fresh mutant has the map built, and then they're known. Where none can start while the warm servers
        // hold the memory, they're priced at the whole suite until then.
        publish(!toTest.Any(once.Contains) || !options.SelectTests || options.FreshTests == FreshTests.All ||
                !(serial || (serverless > 0 && fits > 1)));
        _ = PublishAnyway();

        async Task PublishAnyway()
        {
            await Task.WhenAny(Task.Delay(FreshMapPatience, stop.Token));
            if (!stop.IsCancellationRequested) publish(true);
        }

        await Task.WhenAll(servers.Select(Worker).Concat(Enumerable.Range(0, serverless).Select(_ => Worker(null))));
        // The runs cut off after the warm mutants were done, or with no warm server: fresh processes go on after them. The
        // mutants the check sends back run again in fresh processes, and are checked in turn.
        while (fault is null && !stop.IsCancellationRequested)
        {
            try
            {
                await CheckAtTheEnd();
            }
            catch (Exception e) when (stop.IsCancellationRequested)
            {
                if (e is not OperationCanceledException) options.Log($"{name}: stopped ({e.GetType().Name}: {e.Message})");
                break;
            }
            catch (Exception e)
            {
                Interlocked.CompareExchange(ref fault, e, null);
                await stop.CancelAsync();
                break;
            }

            if (stop.IsCancellationRequested || (urgent.IsEmpty && freshQueue.IsEmpty)) break;
            await Task.WhenAll(Enumerable.Range(0, Math.Max(1, options.Parallel)).Select(_ => Worker(null)));
        }
        // Recorded before anything was stopped, so it isn't the budget's doing, whenever that ended.
        progress.Fault = fault;
        if (fault is not null && !cancel.IsCancellationRequested) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(fault).Throw();
        progress.Known = progress.Known with
        {
            Restarts = servers.Sum(server => server.Restarts),
            FreshMap = freshMapBusy.Time + (discoveryFor == freshMapBusy ? discoveryBusy.Time : TimeSpan.Zero),
            FreshUnits = freshUnits?.Count ?? 0,
            FreshCompared = freshCompared,
            FreshDiffering = freshDiffering,
            WarmServers = servers.Count,
        };
        // The last verdicts can be an interrupt's doing that Instar hasn't seen yet.
        if (cancel.CanBeCanceled) await Task.WhenAny(Task.Delay(VerdictLog.InterruptWait, cancel));
        cancel.ThrowIfCancellationRequested(); // the caller makes the result
        if (unsound is not null) return progress.Stopped(unsound, failed: true);
        if (toTest.Exists(id => progress.Verdicts[id] is null))
            options.OutOfTime.ThrowIfCancellationRequested(); // so does it
        if (toTest.Find(id => progress.Verdicts[id] is null) is var left and not 0)
            throw new InvalidOperationException($"{name}: mutant #{left} was left without a verdict");
        return progress.Stopped(Interrupted, failed: false) with { LeftInSources = [] };
    }

    /// <summary>
    /// How many warm servers pay for <paramref name="warmRuns" /> (each warm mutant's expected run), at most
    /// <paramref name="parallel" /> and one per mutant: each server after the first costs about a
    /// <paramref name="baseline" /> to start, so k servers take about work / k + baseline, and the square root of
    /// work / baseline balances the two. Provisional until estimates (M2 decision D6).
    /// </summary>
    internal static int ServersFor(int parallel, IReadOnlyList<TimeSpan> warmRuns, TimeSpan baseline)
    {
        var work = warmRuns.Sum(t => t.TotalSeconds);
        var k = (int)Math.Floor(Math.Sqrt(work / Math.Max(baseline.TotalSeconds, 0.05)));
        return Math.Clamp(k, 1, Math.Max(1, Math.Min(parallel, warmRuns.Count)));
    }

    /// <summary>
    /// How many of the <paramref name="room" /> processes that fit in memory are warm servers at most, when mutants that
    /// always need a fresh process have work too: their share of it. All of them when the fresh ones' is too small for a
    /// process of its own; they then follow the servers. What a fresh mutant runs isn't known before its map, so it's
    /// priced low, at <see cref="FreshShare" /> of the suite.
    /// </summary>
    internal static int ServersBesideFresh(int room, TimeSpan warmWork, int freshMutants, TimeSpan suite)
    {
        var (warm, fresh) = (CalibrationOrder.Ratio * warmWork.TotalSeconds, FreshShare * freshMutants * suite.TotalSeconds);
        return Math.Clamp((int)Math.Round(room * warm / Math.Max(0.001, warm + fresh)), 1, Math.Max(1, room));
    }

    /// <summary>Of a suite's time, what a fresh mutant takes: 15 to 50% on the acceptance repositories.</summary>
    private const double FreshShare = 0.15;

    /// <summary>Applies <paramref name="f" /> to each item, at most <paramref name="limit" /> at once, in order.</summary>
    private static async Task<List<TOut>> ForEachLimited<TIn, TOut>(IReadOnlyList<TIn> items, int limit,
        Func<TIn, Task<TOut>> f)
    {
        using var gate = new SemaphoreSlim(Math.Max(1, limit));
        return (await Task.WhenAll(items.Select(async item =>
        {
            await gate.WaitAsync();
            try
            {
                return await f(item);
            }
            finally
            {
                gate.Release();
            }
        }))).ToList();
    }

    /// <summary>
    /// At most <paramref name="perClass" /> of the mutants of each cost class, chosen at random from
    /// <paramref name="seed" /> (the same for the same seed and mutants), kept in their original order.
    /// </summary>
    internal static List<int> SamplePerClass(IReadOnlyList<int> mutants, IReadOnlyDictionary<int, CostClass> classes,
        int perClass, int seed)
    {
        var random = new Random(seed);
        var chosen = new HashSet<int>();
        foreach (var group in mutants.GroupBy(id => classes[id]).OrderBy(g => g.Key))
        {
            var ids = group.Order().ToArray();
            random.Shuffle(ids);
            chosen.UnionWith(ids.Take(perClass));
        }

        return mutants.Where(chosen.Contains).ToList();
    }

    /// <summary>
    /// The per-test map's estimated cost per test beyond the baseline: each test runs alone in its own request (M2's
    /// measurements: 0.05 s on FSharpLint's Core.Tests, 0.08 s on FsToolkit, 0.12 to 0.22 s on FSharpx).
    /// </summary>
    private static readonly TimeSpan MapCostPerTest = TimeSpan.FromSeconds(0.1);

    /// <summary>The per-test map's estimated cost in seconds: about the baseline again, plus a request per test.</summary>
    private static double MapCost(TimeSpan baseline, int tests) =>
        baseline.TotalSeconds + tests * MapCostPerTest.TotalSeconds;

    /// <summary>
    /// How many warm servers map the tests: as many more than the first as their baselines cost no more than the map
    /// itself, at most <paramref name="parallel" />. They're ready one baseline later, so the map must take well over
    /// that to gain by them (FSharpx's Experimental.Tests: 451 s and more for one server, with a baseline of 190 s).
    /// </summary>
    internal static int MapServers(int parallel, TimeSpan baseline, int tests)
    {
        var (map, start) = (MapCost(baseline, tests), Math.Max(baseline.TotalSeconds, 0.05));
        if (map < 1.5 * start || map - start < 10) return 1;
        return Math.Clamp(1 + (int)(map / start), 1, Math.Max(1, parallel));
    }

    /// <summary>
    /// Whether mapping each of <paramref name="tests" /> passing tests pays: <paramref name="warmMutants" /> runs of the
    /// whole suite (each about the <paramref name="baseline" />) against the map. Provisional until estimates (M2
    /// decision D6) can weigh it with the selection the map would give, and with what a hang costs: without selection
    /// it waits out the whole suite's limit.
    /// </summary>
    internal static bool MapPays(int warmMutants, TimeSpan baseline, int tests) =>
        warmMutants * baseline.TotalSeconds > MapCost(baseline, tests);

    /// <summary>A verdict's class, as the acceptance comparison groups them: detected, survived, or the status itself.</summary>
    internal static string VerdictClass(MutantStatus status) => status switch
    {
        MutantStatus.Killed or MutantStatus.Timeout or MutantStatus.RuntimeError => "detected",
        _ => status.ToString(),
    };

    /// <summary>
    /// The cost class of a warm mutant that runs <paramref name="selected" /> of the suite's
    /// <paramref name="suite" /> tests: half or more is a wide selection.
    /// </summary>
    internal static CostClass ClassOf(int selected, int suite) =>
        selected * 2 >= suite ? CostClass.WarmWide : CostClass.Warm;
}
