using System.Collections.Concurrent;
using System.Diagnostics;

namespace Instar.Host;

/// <summary>
/// One warm test process in Microsoft.Testing.Platform's server mode. The active mutant id lives in the control file,
/// which MutantControl reads on every check, so switching mutants needs no restart. The process is restarted only when
/// a mutant crashes it (a stack overflow) or hangs past its time limit, and then runs a baseline before the next
/// mutant, so values computed once per process are computed unmutated.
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
                options.Log($"  per-test coverage: '{uid}' {what}; {await RecoverAsync()}; the {reached.Count} mutants it reached run the full suite");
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
            options.Log($"  per-test coverage: a group of {uids.Count} tests failed together ({e.GetType().Name}); {await RecoverAsync()}; its tests run alone");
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
    /// Runs the tests (the given selectors, or all) with a mutant active, from a cleared hit map. A timeout or a crash
    /// restarts the process. <c>Executed</c> tells whether the mutant's site ran while it was active.
    /// </summary>
    /// <remarks>
    /// A crash is tried once more on the restarted process, and counts only if that crashes too: the process an earlier
    /// mutant left dying would otherwise blame the next one (M2 T6's VM comparison: a survivor reported crashed when
    /// another server ran the mutant before it). A hang isn't retried, as hangs are where the time goes (D3). A process
    /// killed with SIGKILL isn't retried here: <c>Killed</c> tells the caller, which runs it again with no other test
    /// process running, as the out-of-memory killer most likely sent it.
    /// </remarks>
    public async Task<(MutantOutcome Outcome, bool Executed, bool Killed)> RunMutantAsync(int id,
        IReadOnlyCollection<string>? selectors = null, TimeSpan? timeout = null, int? expectedCount = null,
        TimeSpan? longest = null)
    {
        var first = await TryMutantAsync(id, selectors, timeout, expectedCount, longest);
        if (first.Crash is not { } crash || first.Killed || Suspect) return (first.Outcome, first.Executed, first.Killed);

        var again = await TryMutantAsync(id, selectors, timeout, expectedCount, longest);
        // The retry decides, whether its site ran included: the first try is the one in doubt.
        return again.Crash is not null
            ? (again.Outcome with { Note = $"the test process crashed twice, the second time restarted first ({crash}; then {again.Outcome.Note})" }, again.Executed, again.Killed)
            : (again.Outcome with { Note = $"{again.Outcome.Note}, on a restarted process: the first try crashed it ({crash})" }, again.Executed, false);
    }

    /// <summary>
    /// One try of <see cref="RunMutantAsync" />: with the crash's description when the process crashed, and whether it
    /// was killed with SIGKILL.
    /// </summary>
    private async Task<(MutantOutcome Outcome, bool Executed, string? Crash, bool Killed)> TryMutantAsync(int id,
        IReadOnlyCollection<string>? selectors, TimeSpan? timeout, int? expectedCount, TimeSpan? longest)
    {
        control.ClearHits();
        control.SetActive(id);
        var expected = expectedCount ?? selectors?.Count ?? _expectedTests;
        var limit = timeout ?? _timeout;
        TimeSpan? stall = options.Stalls == Stalls.Ignore ? null : options.StallFor(longest ?? LongestSilence(null));
        SessionRun run;
        var watch = Stopwatch.StartNew();
        try
        {
            run = await RunAsync(selectors, limit, stall, firstFailure.Stop);
        }
        catch (RunStoppedException e)
        {
            // Read before recovering, whose baseline writes the hit map: a hang while the site never ran says nothing
            // about the mutant (M1's closing review), so the caller tries the full suite or withholds the verdict.
            var ran = control.ReadHits().Contains(id);
            return (new MutantOutcome(id, MutantStatus.Timeout, e.After, RunMode.Warm, $"{e.Why}; " + await RecoverAsync())
            { Limit = limit, StallLimit = stall, StalledAt = e.StalledAt }, ran, null, false);
        }
        catch (Exception e) when (!stop.IsCancellationRequested)
        {
            // The process died mid-run (stack overflow, crash) or the connection broke: the mutant changed behaviour,
            // if its site ran.
            var ran = control.ReadHits().Contains(id);
            var crashed = watch.Elapsed;
            var stalledAt = _session?.StalledAt;
            var (exit, code) = await DiedAsync($"mutant {id}");
            var crash = $"{e.GetType().Name}, {exit}";
            return (new MutantOutcome(id, MutantStatus.RuntimeError, crashed, RunMode.Warm,
                $"the test process crashed ({crash}); " + await RecoverAsync())
            { Limit = limit, StallLimit = stall, StalledAt = stalledAt }, ran, crash, MtpSession.KilledBySignal(code));
        }
        finally
        {
            control.SetActive(-1);
        }

        // Read before any other run: every run writes the hit map, whichever mutant is active.
        var executed = control.ReadHits().Contains(id);
        var (finals, elapsed) = run;
        var ended = run.CutShort && finals.Count < expected ? ", stopped at the first failure" : "";
        if (run.Unusable is { } why)
        {
            if (run.Error is { } error) options.Log(DiedLine($"mutant {id}, after its first failure", true, why, error));
            if (run.EndedOnCancel is { } cleanly && firstFailure.Ended(cleanly)) options.Log(FirstFailure.GivenUp);
            ended += $"; then {why}; {await RecoverAsync()}";
        }


        if (Foreign(finals) is not null)
        {
            // A failure outside the baseline's tests: either this mutant broke test loading (a kill), or the framework
            // fails every request after the first (NUnit 3.14 with NUnit3TestAdapter's MTP runner) and the verdict
            // would be a false kill. Rerun with no mutant to tell them apart. That run's own failure says nothing
            // about the mutant.
            Dictionary<string, string> check;
            try
            {
                (check, _) = await RunAsync(selectors, limit);
            }
            catch (Exception e) when (!stop.IsCancellationRequested)
            {
                return (new MutantOutcome(id, MutantStatus.Ignored, elapsed, RunMode.Warm,
                    $"a test failed outside any test, and the check with no mutant active failed too ({e.GetType().Name}; {await RecoverAsync()}), so no verdict")
                { Limit = limit }, true, null, false);
            }

            if (Foreign(check) is { } again)
                throw new FrameworkFailureException($"mutant {id}: with no mutant active the run still failed outside any test (node '{again}'). The test framework can't serve repeated requests in one process; warm verdicts would be false kills.");
        }

        var states = finals.Values.ToList();
        var failed = states.Count(IsFailure);
        if (failed == 0 && states.Count < expected)
            return (new MutantOutcome(id, MutantStatus.RuntimeError, elapsed, RunMode.Warm,
                $"only {states.Count}/{expected} results")
            { Tests = states.Count, Limit = limit, StallLimit = stall, Silence = run.Silence, StalledAt = run.StalledAt }, executed, null, false);
        return (new MutantOutcome(id, failed > 0 ? MutantStatus.Killed : MutantStatus.Survived, elapsed, RunMode.Warm,
            $"{states.Count} tests, {failed} failed{ended}")
        { KilledBy = Foreign(finals) is null ? run.FirstFailed : null, Tests = states.Count, Limit = limit, StallLimit = stall, Silence = run.Silence, StalledAt = run.StalledAt }, executed, null, false);
    }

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
    /// Restarts the process with no mutant active and runs one baseline in it. Throws only once the run is being
    /// stopped: a failure makes the server <see cref="Suspect" />.
    /// </summary>
    private async Task<string> RecoverAsync()
    {
        if (await RestartProblemAsync() is not { } problem) return "restarted";
        Suspect = true;
        options.Log($"  {problem}");
        return "restarted, but the tests then failed with no mutant active";
    }

    /// <summary>
    /// Restarts a <see cref="Suspect" /> server once more. A failure now marks it <see cref="Broken" />.
    /// </summary>
    public async Task RestartAgainAsync()
    {
        var problem = await RestartProblemAsync();
        Suspect = false;
        if (problem is null) return;
        Broken = true;
        options.Log($"  {problem}, again; the remaining mutants run cold");
    }

    /// <summary>Restarts the process and runs the baseline in it: what's wrong with that, if anything.</summary>
    private async Task<string?> RestartProblemAsync()
    {
        stop.ThrowIfCancellationRequested();
        control.SetActive(-1);
        try
        {
            await RestartAsync();
            var states = (await RunAsync(null, _timeout)).Finals.Values.ToList();
            return states.Any(IsFailure) || states.Count < _expectedTests
                ? $"baseline after restart: {states.Count(IsFailure)} failed, {states.Count}/{_expectedTests} results"
                : null;
        }
        catch (Exception e) when (!stop.IsCancellationRequested)
        {
            return $"restart failed ({(e is RunStoppedException r ? $"the baseline {r.Why}" : $"{e.GetType().Name}: {e.Message}")})";
        }
    }

    /// <summary>A failed node that is not one of the baseline's tests, if any.</summary>
    private string? Foreign(Dictionary<string, string> finals) => Foreign(finals, _known);

    /// <summary>A failed node that is not one of the <paramref name="known" /> tests, if any.</summary>
    internal static string? Foreign(Dictionary<string, string> finals, IReadOnlySet<string> known) =>
        finals.FirstOrDefault(kv => !known.Contains(kv.Key) && IsFailure(kv.Value)).Key;

    /// <summary>Runs the given tests (null: all) and returns each test's final state by uid.</summary>
    private Task<SessionRun> RunAsync(IReadOnlyCollection<string>? selectors, TimeSpan timeout, TimeSpan? stall = null,
        FirstFailureStop atFailure = FirstFailureStop.None) =>
        (_session ?? throw new InvalidOperationException("the test process isn't running"))
        .RunAsync(selectors, timeout, _names, stall, options.Stalls == Stalls.Stop, atFailure, stop);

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
        // A clean exit, unless the run is being stopped: its tests can be running still.
        if (_session is not null && !stop.IsCancellationRequested) await _session.ExitAsync(TimeSpan.FromSeconds(10));
        await StopAsync();
    }
}
