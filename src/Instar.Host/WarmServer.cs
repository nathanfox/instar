using System.Diagnostics;
using Microsoft.Testing.Platform.ServerMode.Client;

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
    HostOptions options) : IAsyncDisposable
{
    private MtpServerProcess? _process;
    private MtpServerClient? _client;
    private TimeSpan _timeout = TimeSpan.FromSeconds(10);
    private int _expectedTests;
    private List<string> _passing = [];
    private HashSet<string> _known = []; // the baseline's test uids
    private readonly Dictionary<string, string> _names = new(); // uid -> display name, from the updates

    /// <summary>How many times the process was restarted.</summary>
    public int Restarts { get; private set; }

    /// <summary>True once a restart has failed: the caller should finish the run cold.</summary>
    public bool Broken { get; private set; }

    /// <summary>The baseline's time, the reference for each mutant's time limit.</summary>
    public TimeSpan Baseline { get; private set; }

    /// <summary>How long the process took to start, before the baseline.</summary>
    public TimeSpan StartTime { get; private set; }

    /// <summary>The display name of each test, by uid.</summary>
    public IReadOnlyDictionary<string, string> Names => _names;

    // Skipped and other non-failing states don't count against a run.
    private static bool IsFailure(string state) => state is "failed" or "error" or "timed-out" or "cancelled";

    /// <summary>One test run alone: the mutant ids it reached, its time (null: unusable alone), the selector that ran
    /// it (its uid, or its display name when the framework ignores uids) and the uids reported back.</summary>
    public sealed record SoloRun(string Uid, HashSet<int> Ids, TimeSpan? Duration, string Selector, HashSet<string> Results);

    /// <summary>Starts the process and runs the baseline: every test must pass. Returns the number of tests.</summary>
    public async Task<int> StartAsync()
    {
        control.SetActive(-1);
        var start = Stopwatch.StartNew();
        await LaunchAsync();
        StartTime = start.Elapsed;
        var (finals, elapsed) = await RunAsync(null, options.BaselineTimeout);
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
                $"the warm baseline had {failed} failing tests{BaselineFailedException.Failing(failing)}");
        }
        Baseline = elapsed;
        _timeout = options.LimitFor(elapsed);
        return states.Count;
    }

    /// <summary>
    /// Runs each test on its own with no mutant active and reads the hit map after it: test uid -> the mutant ids it
    /// reached, and its time. A test that fails alone or reports no result (order-dependent) gets no time: the mutants
    /// it reached then run the full suite, since running it alone would fail with no mutant active.
    /// </summary>
    public async Task<Dictionary<string, SoloRun>> MapCoverageAsync()
    {
        var result = new Dictionary<string, SoloRun>();
        foreach (var uid in _passing)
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
            catch (Exception e) when (e is not FrameworkFailureException)
            {
                // Real-world trial: a test that hangs when run alone in this process (FSharpLint's FunctionalTest);
                // or one that crashes it. Its mutants run the full suite; restart so the next test starts from a
                // clean server.
                var reached = control.ReadHits(); // before the restart, whose baseline writes hits of its own
                var what = e is TimeoutException ? $"timed out alone after {_timeout.TotalSeconds:F0} s" : $"crashed the test process alone ({e.GetType().Name})";
                options.Log($"  per-test coverage: '{uid}' {what}; {await RecoverAsync()}; the {reached.Count} mutants it reached run the full suite");
                control.ClearHits();
                result[uid] = new SoloRun(uid, reached, null, selector, []);
                if (Broken)
                    throw new FrameworkFailureException($"per-test coverage: the test process could not be restarted after '{uid}' {what}");
                continue;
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

            result[uid] = new SoloRun(uid, ids, duration, selector, finals.Keys.ToHashSet());
        }

        control.ClearHits();
        return result;
    }

    /// <summary>
    /// Runs the tests (the given selectors, or all) with a mutant active, from a cleared hit map. A timeout or a crash
    /// restarts the process. <c>Executed</c> tells whether the mutant's site ran while it was active.
    /// </summary>
    public async Task<(MutantOutcome Outcome, bool Executed)> RunMutantAsync(int id,
        IReadOnlyCollection<string>? selectors = null, TimeSpan? timeout = null, int? expectedCount = null)
    {
        control.ClearHits();
        control.SetActive(id);
        var expected = expectedCount ?? selectors?.Count ?? _expectedTests;
        var limit = timeout ?? _timeout;
        Dictionary<string, string> finals;
        TimeSpan elapsed;
        try
        {
            (finals, elapsed) = await RunAsync(selectors, limit);
        }
        catch (TimeoutException)
        {
            // Read before recovering, whose baseline writes the hit map: a hang while the site never ran says nothing
            // about the mutant (M1's closing review), so the caller tries the full suite or withholds the verdict.
            var ran = control.ReadHits().Contains(id);
            return (new MutantOutcome(id, MutantStatus.Timeout, limit, RunMode.Warm,
                "stopped at the time limit; " + await RecoverAsync())
            { Limit = limit }, ran);
        }
        catch (Exception e)
        {
            // The process died mid-run (stack overflow, crash) or the connection broke: the mutant changed behaviour,
            // if its site ran.
            var ran = control.ReadHits().Contains(id);
            return (new MutantOutcome(id, MutantStatus.RuntimeError, TimeSpan.Zero, RunMode.Warm,
                $"the test process crashed ({e.GetType().Name}); " + await RecoverAsync())
            { Limit = limit }, ran);
        }
        finally
        {
            control.SetActive(-1);
        }

        // Read before any other run: every run writes the hit map, whichever mutant is active.
        var executed = control.ReadHits().Contains(id);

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
            catch (Exception e)
            {
                return (new MutantOutcome(id, MutantStatus.Ignored, elapsed, RunMode.Warm,
                    $"a test failed outside any test, and the check with no mutant active failed too ({e.GetType().Name}; {await RecoverAsync()}), so no verdict")
                { Limit = limit }, true);
            }

            if (Foreign(check) is { } again)
                throw new FrameworkFailureException($"mutant {id}: with no mutant active the run still failed outside any test (node '{again}'). The test framework can't serve repeated requests in one process; warm verdicts would be false kills.");
        }

        var states = finals.Values.ToList();
        var failed = states.Count(IsFailure);
        if (failed == 0 && states.Count < expected)
            return (new MutantOutcome(id, MutantStatus.RuntimeError, elapsed, RunMode.Warm,
                $"only {states.Count}/{expected} results")
            { Tests = states.Count, Limit = limit }, executed);
        return (new MutantOutcome(id, failed > 0 ? MutantStatus.Killed : MutantStatus.Survived, elapsed, RunMode.Warm,
            $"{states.Count} tests, {failed} failed")
        { Tests = states.Count, Limit = limit }, executed);
    }

    /// <summary>
    /// Restarts the process with no mutant active and runs one baseline in it. Never throws: a failure marks the
    /// server Broken.
    /// </summary>
    private async Task<string> RecoverAsync()
    {
        control.SetActive(-1);
        try
        {
            await RestartAsync();
            var (finals, _) = await RunAsync(null, _timeout);
            var states = finals.Values.ToList();
            if (states.Any(IsFailure) || states.Count < _expectedTests)
                throw new InvalidOperationException($"baseline after restart: {states.Count(IsFailure)} failed, {states.Count}/{_expectedTests} results");
            return "restarted";
        }
        catch (Exception e)
        {
            Broken = true;
            options.Log($"  restart failed ({e.GetType().Name}: {e.Message}); the remaining mutants run cold");
            return "restart failed";
        }
    }

    /// <summary>A failed node that is not one of the baseline's tests, if any.</summary>
    private string? Foreign(Dictionary<string, string> finals) =>
        finals.FirstOrDefault(kv => !_known.Contains(kv.Key) && IsFailure(kv.Value)).Key;

    /// <summary>Runs the given tests (null: all) and returns each test's final state by uid.</summary>
    private async Task<(Dictionary<string, string> Finals, TimeSpan Elapsed)> RunAsync(
        IReadOnlyCollection<string>? selectors, TimeSpan timeout)
    {
        var final = new Dictionary<string, string>();

        void OnUpdate(object? _, MtpTestNodeUpdateEventArgs e)
        {
            foreach (var c in e.Changes)
            {
                if (c.Uid is { } uid && c.DisplayName is { } name)
                    lock (_names) _names[uid] = name;
                if (c.Uid is { } uid2 && c.ExecutionState is { } s && s is not ("in-progress" or "discovered"))
                    lock (final) final[uid2] = s;
            }
        }

        var client = _client ?? throw new InvalidOperationException("the test process isn't running");
        client.TestNodesUpdated += OnUpdate;
        var watch = Stopwatch.StartNew();
        try
        {
            // On the thread pool, so a request that blocks before returning its task can't evade the timeout.
            var run = selectors is null
                ? Task.Run(() => client.RunTestsAsync())
                : Task.Run(() => client.RunTestsAsync(selectors));
            if (await Task.WhenAny(run, Task.Delay(timeout)) != run)
            {
                // The abandoned request faults once the process is stopped; observe that, so it isn't reported as
                // an unobserved task exception.
                _ = run.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                throw new TimeoutException();
            }

            await run;
            lock (final) return (new Dictionary<string, string>(final), watch.Elapsed);
        }
        finally
        {
            client.TestNodesUpdated -= OnUpdate;
        }
    }

    private async Task LaunchAsync()
    {
        var clientOptions = new MtpServerClientOptions { ClientName = "instar", IsStateful = true };
        clientOptions.EnvironmentVariables["INSTAR_MUTANT_FILE"] = control.Path;
        foreach (var (k, v) in options.Environment) clientOptions.EnvironmentVariables[k] = v;
        _process = await MtpServerProcess.StartAsync(testAssembly, clientOptions);
        _client = new MtpServerClient(_process.Connection, clientOptions);
        await _client.InitializeAsync();
    }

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
        // Never by process id. MtpServerProcess.ProcessId returns 0 once the server has exited, and a crashing server
        // can exit between any check and the read. Process.GetProcessById(0) succeeds on macOS (kernel_task), and
        // Kill(entireProcessTree: true) then sends kill(0, SIGSTOP): it stops every process in the host's own process
        // group, the host included. Dispose() kills through its own Process handle instead (bounded, 5 s).
        var client = _client;
        var process = _process;
        _client = null;
        _process = null;
        // Disposal waits for the transport and the process; off this thread so Bounded() can time it out.
        await Task.Run(() =>
        {
            client?.Dispose();
            process?.Dispose();
        });
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_client is not null) await _client.ExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
        }
        catch (Exception)
        {
            // Stopped below either way.
        }

        await StopAsync();
    }
}
