using System.Collections.Concurrent;
using System.Diagnostics;

namespace Instar.Host;

/// <summary>
/// One warm test process in Microsoft.Testing.Platform's server mode. The active mutant id lives in the control file,
/// which MutantControl reads on every check, so switching mutants needs no restart. The process is restarted only when
/// a mutant crashes it (a stack overflow) or hangs past its time limit, and then runs that mutant's own tests with no
/// mutant active. Every kill is checked by running the test that failed again with no mutant active, so what a mutant
/// left in the process, or its tests on disk, doesn't pass for another's doing (M2 decision D14).
/// </summary>
internal sealed class WarmServer(
    string testAssembly,
    ControlFile control,
    HostOptions options,
    FirstFailure firstFailure,
    CancellationToken stop) : IAsyncDisposable
{
    private MtpSession? _session;
    private TimeSpan _timeout = TimeSpan.FromSeconds(10);
    private TimeSpan _silence; // the baseline's longest
    private Dictionary<string, TimeSpan> _durations = []; // the baseline's, by uid
    private int _expectedTests;
    private List<string> _passing = [];
    private HashSet<string> _known = []; // the baseline's test uids
    private readonly Dictionary<string, string> _names = new(); // uid -> display name, from the updates
    private HashSet<string>? _ran; // the tests that have passed in this process, by uid; null: all, in a baseline
    private readonly HashSet<string> _notAlone = []; // tests found not to pass alone where no map says so, by uid

    /// <summary>How many groups the per-test map ran first (0: each test alone).</summary>
    public int MapGroups { get; private set; }

    /// <summary>How many times the process was restarted.</summary>
    public int Restarts { get; private set; }

    /// <summary>
    /// True when the baseline of the last restart failed: the tests that were cut off may have left something behind that
    /// breaks the others, or the process is at fault. The caller finds out which, and calls
    /// <see cref="RestartAgainAsync" /> before any other run.
    /// </summary>
    public bool Suspect { get; private set; }

    /// <summary>True once a restart has failed: the caller should finish the run cold.</summary>
    public bool Broken { get; private set; }

    /// <summary>When the process was last found to need a restart (UTC): what it left behind was there by then.</summary>
    public DateTime CutOffAt { get; private set; }

    /// <summary>When the last run of the whole suite that passed after a restart began (UTC).</summary>
    public DateTime? PassedAt { get; private set; }

    /// <summary>The baseline's time, the reference for each mutant's time limit.</summary>
    public TimeSpan Baseline { get; private set; }

    /// <summary>How long the process took to start, before the baseline.</summary>
    public TimeSpan StartTime { get; private set; }

    /// <summary>The display name of each test, by uid.</summary>
    public IReadOnlyDictionary<string, string> Names => _names;

    /// <summary>The tests that passed in the baseline, by uid: the only ones a selection may name.</summary>
    public IReadOnlyList<string> Passing => _passing;

    /// <summary>Every test the baseline reported, by uid: a failure outside them is foreign.</summary>
    public IReadOnlySet<string> Known => _known;

    // Skipped and other non-failing states don't count against a run.
    internal static bool IsFailure(string state) => state is "failed" or "error" or "timed-out" or "cancelled";

    /// <summary>The tests a mutant runs, when they aren't the whole suite.</summary>
    /// <param name="Selectors">What selects them: their uids, or display names (see <see cref="SoloRun" />).</param>
    /// <param name="Uids">Their uids.</param>
    /// <param name="Results">How many results they give.</param>
    /// <param name="Expected">Their time with no mutant active.</param>
    /// <param name="Longest">The longest silence to expect from them.</param>
    public sealed record Tests(IReadOnlyCollection<string> Selectors, IReadOnlyCollection<string> Uids, int Results,
        TimeSpan Expected, TimeSpan Longest);

    /// <summary>One run of a mutant.</summary>
    /// <param name="Outcome">What it showed.</param>
    /// <param name="Executed">Whether the mutant's site ran while it was active.</param>
    public sealed record MutantRun(MutantOutcome Outcome, bool Executed)
    {
        /// <summary>How the process crashed, if it did.</summary>
        public string? Crash { get; init; }

        /// <summary>That was with SIGKILL, most likely from the out-of-memory killer.</summary>
        public bool Killed { get; init; }

        /// <summary>
        /// Why the outcome, a detection, can't be trusted: the tests fail here with no mutant active too, or that couldn't
        /// be checked. A fresh process decides the mutant.
        /// </summary>
        public string? Doubt { get; init; }
    }

    /// <summary>One test run alone: the mutant ids it reached, its time (null: unusable alone), the selector that ran
    /// it (its uid, or its display name when the framework ignores uids) and the uids reported back.</summary>
    public sealed record SoloRun(string Uid, HashSet<int> Ids, TimeSpan? Duration, string Selector, HashSet<string> Results);

    /// <summary>
    /// Starts the process and runs the baseline: every test must pass. Returns the number of tests. Cancelling
    /// <paramref name="abort" /> stops it (M2 T8: a server started beside the coverage run, which found nothing for it
    /// to test): before the launch, nothing starts; during the baseline, the process is stopped at once; either way it
    /// throws <see cref="OperationCanceledException" />, and the server can be started again.
    /// </summary>
    public async Task<int> StartAsync(CancellationToken abort = default)
    {
        abort.ThrowIfCancellationRequested();
        control.SetActive(-1);
        var start = Stopwatch.StartNew();
        await LaunchAsync();
        // Registered after the launch: when already cancelled, it stops the new process at once.
        using var stopOnAbort = abort.Register(() =>
        {
            MtpSession? session;
            lock (_sessionGate)
            {
                session = _session;
                _session = null;
            }

            if (session is not null) _ = session.StopAsync().ContinueWith(t => _ = t.Exception, TaskScheduler.Default);
        });
        StartTime = start.Elapsed;
        SessionRun baseline;
        try
        {
            baseline = await RunAsync(null, options.BaselineTimeout);
        }
        catch (Exception e) when (abort.IsCancellationRequested && !stop.IsCancellationRequested && e is not OperationCanceledException)
        {
            throw new OperationCanceledException("the warm server was stopped during its baseline", e, abort);
        }

        var (finals, elapsed) = baseline;
        (_silence, _durations) = (baseline.Silence, baseline.Durations);
        var states = finals.Values.ToList();
        // Only tests that ran and passed: selecting a test the full suite skips can run it (NUnit runs an [Explicit]
        // test named in the request), which changes what the suite tests.
        _passing = finals.Where(kv => kv.Value == "passed").Select(kv => kv.Key).ToList();
        _known = finals.Keys.ToHashSet();
        _expectedTests = states.Count;
        var failed = states.Count(IsFailure);
        options.Log($"warm baseline: {states.Count} tests, {failed} failed, {elapsed.TotalMilliseconds:F0} ms");
        if (states.Count == 0) throw new BaselineFailedException("the warm baseline reported no tests");
        if (failed > 0)
        {
            List<string> failing;
            lock (_names)
                failing = finals.Where(kv => IsFailure(kv.Value))
                    .Select(kv => _names.TryGetValue(kv.Key, out var n) ? n : kv.Key)
                    .Order(StringComparer.Ordinal)
                    .ToList();
            throw new BaselineFailedException(
                $"the warm baseline had {(firstFailure.Stop == FirstFailureStop.Framework ? "at least " : "")}{failed} failing tests{BaselineFailedException.Failing(failing)}");
        }
        Baseline = elapsed;
        _timeout = options.LimitFor(elapsed);
        return states.Count;
    }

    /// <summary>
    /// The longest silence to expect from a run of the tests (null: all): the slowest one's time in the baseline, as the
    /// others can end early under a mutant and leave it running alone, or the baseline's own longest silence, which
    /// holds what no test is charged for (start-up, fixtures).
    /// </summary>
    public TimeSpan LongestSilence(IEnumerable<string>? uids) =>
        (uids ?? _durations.Keys).Select(uid => _durations.GetValueOrDefault(uid)).Append(_silence).Max();

    /// <summary>
    /// Which tests to map one by one, with <paramref name="groups" /> (each test's class, fixture or Expecto list) and
    /// <paramref name="targets" /> (the mutants to be run): each group runs first as one request, and only the tests of
    /// groups that reach a target need to run alone (M2 T8: a changed-code run's handful of mutants, where mapping each of
    /// FSharpx's 1,006 tests took 163 s). The others go <paramref name="into" /> the map with no mutant reached and no
    /// time. A group that fails, hangs or reports fewer results has its tests run alone.
    /// </summary>
    public async Task<List<string>> MapGroupsAsync(IReadOnlyDictionary<string, string> groups, IReadOnlySet<int> targets,
        ConcurrentDictionary<string, SoloRun> into)
    {
        var units = _passing.GroupBy(uid => groups.GetValueOrDefault(uid, $"test {uid}")).Select(g => g.ToList()).ToList();
        var alone = new List<string>();
        var skipped = 0;
        foreach (var unit in units)
        {
            if (unit.Count == 1)
            {
                alone.Add(unit[0]);
                continue;
            }

            var group = await GroupHitsAsync(unit);
            if (group is not { } g || g.Hits.Overlaps(targets))
            {
                alone.AddRange(unit);
                continue;
            }

            skipped += unit.Count;
            foreach (var uid in unit)
                into[uid] = new SoloRun(uid, [], null, g.ByName ? _names.GetValueOrDefault(uid, uid) : uid, []);
        }

        MapGroups = units.Count;
        options.Log($"  per-test coverage: {units.Count} groups run first; {alone.Count} tests in those reaching the "
                    + $"{targets.Count} mutants run alone, {skipped} others not");
        return alone;
    }

    /// <summary>
    /// Takes tests from the queue, which other servers may share, and runs each on its own with no mutant active, reading
    /// the hit map after it: test uid -> the mutant ids it reached, and its time. A test that fails alone or reports no
    /// result (order-dependent) gets no time: the mutants it reached then run the full suite, since running it alone
    /// would fail with no mutant active. A server that can't be restarted after a test broke it leaves the rest to the
    /// others when it's a <paramref name="helper" />; the first one can't be done without.
    /// </summary>
    public async Task MapTestsAsync(ConcurrentQueue<string> tests, ConcurrentDictionary<string, SoloRun> into, bool helper)
    {
        while (tests.TryDequeue(out var uid))
        {
            control.ClearHits();
            var selector = uid;
            Dictionary<string, string> finals;
            TimeSpan elapsed;
            try
            {
                (finals, elapsed) = await RunAsync([uid], _timeout);

                // Real-world trial: YoloDev's Expecto adapter, behind the VSTest bridge, can't evaluate the `Id=<guid>`
                // filter the bridge makes from a GUID uid, so a uid selects nothing. Any other string becomes
                // `FullyQualifiedName=<string>`, which it supports: retry with the display name.
                if (finals.Count == 0 && _names.TryGetValue(uid, out var name))
                {
                    control.ClearHits();
                    selector = name;
                    (finals, elapsed) = await RunAsync([name], _timeout);
                }
            }
            catch (Exception e) when (e is not FrameworkFailureException && !stop.IsCancellationRequested)
            {
                // Real-world trial: a test that hangs when run alone in this process (FSharpLint's FunctionalTest);
                // or one that crashes it. Its mutants run the full suite; restart so the next test starts from a
                // clean server.
                var reached = control.ReadHits(); // before the restart, whose baseline writes hits of its own
                var what = e is TimeoutException ? $"timed out alone after {_timeout.TotalSeconds:F0} s"
                    : $"crashed the test process alone ({e.GetType().Name}, {(await DiedAsync($"per-test coverage of '{uid}'")).Exit})";
                options.Log($"  per-test coverage: '{uid}' {what}; {await RecoverAsync(null)}; the {reached.Count} mutants it reached run the full suite");
                into[uid] = new SoloRun(uid, reached, null, selector, []);
                if (Suspect) await RestartAgainAsync();
                control.ClearHits();
                if (!Broken) continue;
                if (helper) return;
                throw new FrameworkFailureException($"per-test coverage: the test process could not be restarted after '{uid}' {what}");
            }

            var ids = control.ReadHits();
            if (Foreign(finals) is { } node)
                throw new FrameworkFailureException($"per-test coverage: running '{uid}' alone, with no mutant active, failed outside any test (node '{node}'). The test framework can't serve a second request in one process.");
            TimeSpan? duration = elapsed;
            if (!finals.TryGetValue(uid, out var state) || IsFailure(state))
            {
                options.Log($"  per-test coverage: '{uid}' gave {state ?? "no result"} alone; the mutants it reaches run the full suite");
                duration = null;
            }

            into[uid] = new SoloRun(uid, ids, duration, selector, finals.Keys.ToHashSet());
        }

        control.ClearHits();
    }

    /// <summary>
    /// The sites one group of tests reaches, run as one request with no mutant active, and whether its tests had to be
    /// selected by display name (Expecto); null when the group can't stand for its tests (a failure, a hang, fewer
    /// results), and they run alone.
    /// </summary>
    private async Task<(HashSet<int> Hits, bool ByName)?> GroupHitsAsync(List<string> uids)
    {
        control.ClearHits();
        var byName = false;
        Dictionary<string, string> finals;
        try
        {
            (finals, _) = await RunAsync(uids, _timeout);
            if (finals.Count == 0)
            {
                // As in the solo runs: Expecto's adapter selects by display name only.
                control.ClearHits();
                byName = true;
                (finals, _) = await RunAsync(uids.Select(u => _names.GetValueOrDefault(u, u)).Distinct().ToList(), _timeout);
            }
        }
        catch (Exception e) when (e is not FrameworkFailureException && !stop.IsCancellationRequested)
        {
            options.Log($"  per-test coverage: a group of {uids.Count} tests failed together ({e.GetType().Name}); {await RecoverAsync(null)}; its tests run alone");
            if (Suspect) await RestartAgainAsync();
            if (Broken) throw new FrameworkFailureException("per-test coverage: the test process could not be restarted after a group of tests failed together");
            return null;
        }

        var hits = control.ReadHits();
        if (Foreign(finals) is { } node)
            throw new FrameworkFailureException($"per-test coverage: running a group of tests with no mutant active failed outside any test (node '{node}'). The test framework can't serve a second request in one process.");
        return finals.Count >= uids.Count && !finals.Values.Any(IsFailure) ? (hits, byName) : null;
    }

    /// <summary>
    /// Runs the tests (null: all) with a mutant active, from a cleared hit map. A timeout or a crash restarts the
    /// process. A kill is checked (<see cref="KillProblemAsync" />), with how each test ran alone, if it's known, from
    /// <paramref name="solo" />.
    /// </summary>
    public async Task<MutantRun> RunMutantAsync(int id, Tests? tests, Func<string, SoloRun?> solo)
    {
        control.ClearHits();
        control.SetActive(id);
        var expected = tests?.Results ?? _expectedTests;
        var firstRun = FirstRun(tests?.Uids);
        var limit = LimitFor(tests) + firstRun;
        TimeSpan? stall = options.Stalls == Stalls.Ignore ? null
            : options.StallFor(tests?.Longest ?? LongestSilence(null)) + firstRun;
        SessionRun run;
        var watch = Stopwatch.StartNew();
        try
        {
            run = await RunAsync(tests?.Selectors, limit, stall, firstFailure.Stop);
        }
        catch (RunStoppedException e)
        {
            // Read before recovering, whose tests write the hit map: a hang while the site never ran says nothing
            // about the mutant (M1's closing review), so the caller tries the full suite or withholds the verdict.
            var ran = control.ReadHits().Contains(id);
            return new MutantRun(new MutantOutcome(id, MutantStatus.Timeout, e.After, RunMode.Warm, $"{e.Why}; " + await RecoverAsync(tests))
            { Limit = limit, StallLimit = stall, StalledAt = e.StalledAt }, ran);
        }
        catch (Exception e) when (!stop.IsCancellationRequested)
        {
            // The process died mid-run (stack overflow, crash) or the connection broke: the mutant changed behavior,
            // if its site ran.
            var ran = control.ReadHits().Contains(id);
            var crashed = watch.Elapsed;
            var stalledAt = _session?.StalledAt;
            var (exit, code) = await DiedAsync($"mutant {id}");
            var crash = $"{e.GetType().Name}, {exit}";
            return new MutantRun(new MutantOutcome(id, MutantStatus.RuntimeError, crashed, RunMode.Warm,
                $"the test process crashed ({crash}); " + await RecoverAsync(tests))
            { Limit = limit, StallLimit = stall, StalledAt = stalledAt }, ran)
            { Crash = crash, Killed = MtpSession.KilledBySignal(code) };
        }
        finally
        {
            control.SetActive(-1);
        }

        // Read before any other run: every run writes the hit map, whichever mutant is active.
        var executed = control.ReadHits().Contains(id);
        var (finals, elapsed) = run;
        var states = finals.Values.ToList();
        var failed = states.Count(IsFailure);
        var foreign = Foreign(finals) is not null;
        var missing = failed == 0 && states.Count < expected;
        var outcome = new MutantOutcome(id,
            failed > 0 ? MutantStatus.Killed : missing ? MutantStatus.RuntimeError : MutantStatus.Survived, elapsed, RunMode.Warm,
            missing ? $"only {states.Count}/{expected} results"
                : $"{states.Count} tests, {failed} failed{(run.CutShort && finals.Count < expected ? ", stopped at the first failure" : "")}")
        {
            KilledBy = foreign ? null : run.FirstFailed,
            Tests = states.Count,
            Limit = limit,
            StallLimit = stall,
            Silence = run.Silence,
            StalledAt = run.StalledAt,
        };
        if (run.Unusable is { } why)
        {
            if (run.Error is { } error) options.Log(DiedLine($"mutant {id}, after its first failure", true, why, error));
            if (run.EndedOnCancel is { } cleanly && firstFailure.Ended(cleanly)) options.Log(FirstFailure.GivenUp);
            return new MutantRun(outcome with { Note = $"{outcome.Note}; then {why}; {await RecoverAsync(tests)}" }, executed)
            { Doubt = $"a test failed, but the test process didn't go on, so that couldn't be checked with no mutant active ({why})" };
        }

        if (failed == 0 && !missing) return new MutantRun(outcome, executed);

        // Is it the mutant's doing? A failure outside the baseline's tests can mean it broke test loading, and missing
        // results that it ended a fixture early: all its tests then run again, as no one test stands for that.
        watch.Restart();
        var problem = foreign || missing || run.FirstFailed is not { } killer
            ? await ProblemAsync(tests)
            : await KillProblemAsync(killer, tests, solo(killer));
        outcome = outcome with { Checked = watch.Elapsed };
        if (problem is null) return new MutantRun(outcome, executed);
        options.Log($"  mutant {id}: {outcome.Note}, but {problem.Why}");
        var restarted = await RecoverAsync(tests);
        // A framework that fails every request after a process's first (NUnit 3.14 with NUnit3TestAdapter's MTP runner)
        // would have every mutant look killed: then so does the second run in the new process.
        if (problem.Foreign && !Suspect && await ProblemAsync(tests) is { } again)
        {
            if (again.Foreign)
                throw new FrameworkFailureException($"mutant {id}: with no mutant active the run still failed outside any test ({again.Why}). The test framework can't serve repeated requests in one process; warm verdicts would be false kills.");
            options.Log($"  {again.Why}");
            restarted = await RecoverAsync(tests);
        }

        return new MutantRun(outcome with { Checked = null, Note = $"{outcome.Note}, but {problem.Why}; {restarted}" }, executed)
        { Doubt = $"its tests failed in the warm process, but {problem.Why}" };
    }

    /// <summary>What was wrong with a run that should have passed, and whether a failure was outside any test.</summary>
    private sealed record Problem(string Why, bool Foreign = false);

    /// <summary>
    /// Runs the test that failed under a mutant again with no mutant active: null when it passes, so the kill is the
    /// mutant's doing. Otherwise something else fails it here: what an earlier mutant left in the process, or the tests
    /// it cut off on disk. One that isn't known to pass alone is judged with the mutant's other tests.
    /// </summary>
    private async Task<Problem?> KillProblemAsync(string uid, Tests? tests, SoloRun? solo)
    {
        string name;
        lock (_names) name = _names.GetValueOrDefault(uid, uid);
        if (solo is { Duration: not null } || (solo is null && !_notAlone.Contains(uid)))
        {
            var limit = options.LimitFor(solo?.Duration ?? _durations.GetValueOrDefault(uid)) + FirstRun([uid]);
            Dictionary<string, string> finals;
            try
            {
                (finals, _) = await RunAsync([solo?.Selector ?? uid], limit);
                // As in the per-test map: Expecto's adapter selects by display name only.
                if (finals.Count == 0 && solo is null) (finals, _) = await RunAsync([name], limit);
            }
            catch (Exception e) when (!stop.IsCancellationRequested)
            {
                // The process can't be judged any more. The next kill by a test that wasn't known to do this can.
                _notAlone.Add(uid);
                return new Problem($"'{name}' {Broke(e)} with no mutant active");
            }

            // A run without the test's own result shows nothing.
            var state = finals.GetValueOrDefault(uid);
            if (state == "passed") return null;
            if (solo is not null) return new Problem($"'{name}' gave {state ?? "no result"} with no mutant active");
            _notAlone.Add(uid);
        }

        return await ProblemAsync(tests);
    }

    /// <summary>Runs the tests (null: all) with no mutant active: what's wrong with that, if anything.</summary>
    private async Task<Problem?> ProblemAsync(Tests? tests)
    {
        Dictionary<string, string> finals;
        try
        {
            (finals, _) = await RunAsync(tests?.Selectors, LimitFor(tests) + FirstRun(tests?.Uids));
        }
        catch (Exception e) when (!stop.IsCancellationRequested)
        {
            return new Problem($"{Which(tests)} {Broke(e)} with no mutant active");
        }

        var (failed, expected) = (finals.Values.Count(IsFailure), tests?.Results ?? _expectedTests);
        return failed == 0 && finals.Count >= expected ? null
            : new Problem($"{Which(tests)} gave {failed} failed, {finals.Count}/{expected} results with no mutant active"
                          + (Foreign(finals) is { } node ? $" (node '{node}')" : ""), Foreign(finals) is not null);
    }

    private static string Which(Tests? tests) => tests is null ? "the whole suite" : "its tests";

    private static string Broke(Exception e) =>
        e is RunStoppedException r ? r.Why : $"broke the test process ({e.GetType().Name}: {e.Message})";

    /// <summary>The time limit of a run of these tests (null: all) in a process they have run in.</summary>
    private TimeSpan LimitFor(Tests? tests) => tests is null ? _timeout : options.LimitFor(tests.Expected);

    /// <summary>
    /// What a run with tests that are new to the process may take beyond its limits. No more than twice the baseline, which
    /// ran every test in a new process: on a suite of fast tests each hang would otherwise cost far more than it does.
    /// </summary>
    public TimeSpan FirstRunExtra => options.FirstRunExtra < 2 * Baseline ? options.FirstRunExtra : 2 * Baseline;

    /// <summary>What to add to the limits of a run of these tests (null: all): nothing once all have run in this process.</summary>
    private TimeSpan FirstRun(IEnumerable<string>? uids) =>
        _ran is null || (uids ?? _known).All(_ran.Contains) ? TimeSpan.Zero : FirstRunExtra;

    /// <summary>
    /// The exit code of the process that broke the connection, for the note; its standard error goes to the log,
    /// headed by <paramref name="what" />.
    /// </summary>
    private async Task<(string Exit, int? Code)> DiedAsync(string what)
    {
        if (_session is null) return ("no process", null);
        var (code, exit, error) = await _session.DiedAsync(TimeSpan.FromSeconds(2));
        if (error is not null) options.Log(DiedLine(what, code is not null, exit, error));
        return (exit, code);
    }

    /// <summary>The log's lines for a test process that failed: how it ended and the end of its standard error.</summary>
    internal static string DiedLine(string what, bool exited, string exit, string error) =>
        $"  {what}: the test process {(exited ? $"ended ({exit})" : "broke the connection but hadn't exited")}; "
        + $"its standard error ends:\n    {error.Replace("\n", "\n    ")}";

    /// <summary>
    /// Restarts the process and runs these tests in it (null: all) with no mutant active: those of the mutant that broke
    /// it, so what they left behind shows, and the process has run them once. If they fail, the whole suite says whether
    /// the process can be used. Throws only once the run is being stopped: a failure makes the server
    /// <see cref="Suspect" />.
    /// </summary>
    private async Task<string> RecoverAsync(Tests? tests)
    {
        CutOffAt = DateTime.UtcNow;
        if (tests is not null)
        {
            if (await RestartProblemAsync(tests) is not { } own) return "restarted";
            options.Log($"  {own}; trying the whole suite");
        }

        if (await RestartProblemAsync(null) is not { } problem) return "restarted";
        Suspect = true;
        options.Log($"  {problem}");
        return "restarted, but the tests then failed with no mutant active";
    }

    /// <summary>
    /// Restarts a <see cref="Suspect" /> server once more, and runs the whole suite. A failure now marks it
    /// <see cref="Broken" />.
    /// </summary>
    public async Task RestartAgainAsync()
    {
        var problem = await RestartProblemAsync(null);
        Suspect = false;
        if (problem is null) return;
        Broken = true;
        options.Log($"  {problem}, again; the remaining mutants run cold");
    }

    /// <summary>Restarts the process and runs the tests (null: all) in it: what's wrong with that, if anything.</summary>
    private async Task<string?> RestartProblemAsync(Tests? tests)
    {
        stop.ThrowIfCancellationRequested();
        control.SetActive(-1);
        try
        {
            await RestartAsync();
        }
        catch (Exception e) when (!stop.IsCancellationRequested)
        {
            return $"restart failed ({e.GetType().Name}: {e.Message})";
        }

        _ran = [];
        var (began, watch) = (DateTime.UtcNow, Stopwatch.StartNew());
        if (await ProblemAsync(tests) is { } problem) return $"after a restart, {problem.Why}";
        options.Log($"  {Which(tests)} passed after restart #{Restarts} in {watch.ElapsedMilliseconds} ms");
        if (tests is null) (_ran, PassedAt) = (null, began);
        return null;
    }

    /// <summary>A failed node that is not one of the baseline's tests, if any.</summary>
    private string? Foreign(Dictionary<string, string> finals) => Foreign(finals, _known);

    /// <summary>A failed node that is not one of the <paramref name="known" /> tests, if any.</summary>
    internal static string? Foreign(Dictionary<string, string> finals, IReadOnlySet<string> known) =>
        finals.FirstOrDefault(kv => !known.Contains(kv.Key) && IsFailure(kv.Value)).Key;

    /// <summary>Runs the given tests (null: all) and returns each test's final state by uid.</summary>
    private async Task<SessionRun> RunAsync(IReadOnlyCollection<string>? selectors, TimeSpan timeout, TimeSpan? stall = null,
        FirstFailureStop atFailure = FirstFailureStop.None)
    {
        var run = await (_session ?? throw new InvalidOperationException("the test process isn't running"))
            .RunAsync(selectors, timeout, _names, stall, options.Stalls == Stalls.Stop, atFailure, stop);
        // One that failed may not have got far.
        _ran?.UnionWith(run.Finals.Where(f => !IsFailure(f.Value)).Select(f => f.Key));
        return run;
    }

    private async Task LaunchAsync()
    {
        var environment = new Dictionary<string, string?>(options.Environment)
        {
            ["INSTAR_MUTANT_FILE"] = control.Path,
        };
        firstFailure.AddTo(environment);
        var session = await MtpSession.LaunchAsync(testAssembly, environment, stop);
        lock (_sessionGate) _session = session;
    }

    private readonly object _sessionGate = new();

    private async Task RestartAsync()
    {
        Restarts++;
        var watch = Stopwatch.StartNew();
        await Bounded("stop", StopAsync(), TimeSpan.FromSeconds(30));
        await Bounded("launch", LaunchAsync(), TimeSpan.FromSeconds(60));
        options.Log($"  restart #{Restarts} took {watch.ElapsedMilliseconds} ms");
    }

    private async Task Bounded(string step, Task task, TimeSpan limit)
    {
        if (await Task.WhenAny(task, Task.Delay(limit)) != task)
        {
            options.Log($"  {step} did not finish within {limit.TotalSeconds} s");
            throw new TimeoutException($"{step} hung");
        }

        await task;
    }

    private async Task StopAsync()
    {
        MtpSession? session;
        lock (_sessionGate)
        {
            session = _session;
            _session = null;
        }

        if (session is not null) await session.StopAsync();
    }

    public async ValueTask DisposeAsync()
    {
        var watch = Stopwatch.StartNew();
        // A clean exit, unless the run is being stopped (before or during the wait): its tests can be running still.
        if (_session is not null && !stop.IsCancellationRequested)
            await _session.ExitAsync(TimeSpan.FromSeconds(10), stop);
        var exit = watch.Elapsed;
        await StopAsync();
        LogSlowStop(options.Log, "a warm server", exit, watch.Elapsed - exit, stop.IsCancellationRequested);
    }

    /// <summary>
    /// The time a test process's stop took, when it was long (over a second), for a log that says where a slow stop's
    /// time went (M5 T3: an interrupted run on Windows CI took 12 to 62 s to stop).
    /// </summary>
    internal static void LogSlowStop(Action<string> log, string what, TimeSpan exit, TimeSpan kill, bool stopping)
    {
        if (exit + kill <= TimeSpan.FromSeconds(1)) return;
        log($"  {what} took {(exit + kill).TotalMilliseconds:F0} ms to stop: {exit.TotalMilliseconds:F0} ms asking it to " +
            $"exit, {kill.TotalMilliseconds:F0} ms ending its process" + (stopping ? " (the run is stopping)" : ""));
    }
}
