using System.Diagnostics;

namespace Instar.Host;

/// <summary>
/// Test runs in a new server-mode process each (M2 decision D2): the process starts with the mutant already active,
/// so code that runs once per process (module values, static initializers, a static <c>lazy</c>) runs mutated, and the
/// selected tests run through the same requests as a warm run. Verdicts come from the tests' results, not from an exit
/// code. Each run gets a control file of its own in <paramref name="workDirectory" />, whose hit map shows which sites
/// the process reached, so a process that outlives its run can't write into the next one's.
/// </summary>
internal sealed class FreshServer(
    string testAssembly,
    string workDirectory,
    string name,
    int hitCapacity,
    HostOptions options,
    FirstFailure firstFailure,
    CancellationToken stop)
{
    private static readonly TimeSpan LaunchLimit = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan ExitWait = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan StopLimit = TimeSpan.FromSeconds(30);

    private readonly Dictionary<string, string> _names = new();
    private int _runs;

    /// <summary>
    /// One run: each test's final state by uid, the time from launch to the last result (or to the limit, or the
    /// failure), whether it hit its limit or the process failed (the exception's type and how it ended), the sites it
    /// reached, and the exit code of a process that failed (null when it didn't, or hadn't exited).
    /// </summary>
    public sealed record Run(
        Dictionary<string, string> Finals,
        TimeSpan Elapsed,
        bool TimedOut,
        string? Crash,
        HashSet<int> Hits,
        int? ExitCode = null)
    {
        /// <summary>The longest the tests went without one starting or finishing; null when they didn't finish.</summary>
        public TimeSpan? Silence { get; init; }

        /// <summary>When they went silent past the stall limit; null when they didn't.</summary>
        public TimeSpan? StalledAt { get; init; }

        /// <summary>The uid of the first test to fail.</summary>
        public string? FirstFailed { get; init; }

        /// <summary>The run was being stopped for that failure: <see cref="Finals" /> can lack tests that didn't run.</summary>
        public bool CutShort { get; init; }

        /// <summary>The process was stopped, or ended, in the middle of a test, which can have left files behind.</summary>
        public bool CutOff { get; init; }

        /// <summary>Why a run that <see cref="TimedOut" /> was stopped, for a mutant's note.</summary>
        public string Stopped { get; init; } = "";

        /// <summary>Killed with SIGKILL while running: most likely by the out-of-memory killer.</summary>
        public bool Killed => Crash is not null && MtpSession.KilledBySignal(ExitCode);
    }

    /// <summary>
    /// Starts a process with <paramref name="active" /> as the active mutant (-1: none), runs the tests (the selectors,
    /// or all) with at most <paramref name="limit" /> for the tests, and <paramref name="stall" /> (null: no such limit)
    /// without one starting or finishing, and stops it. Never throws for the test
    /// application's failures: a launch that fails or hangs is a crash. Stopping the run does throw.
    /// </summary>
    public async Task<Run> RunAsync(int active, IReadOnlyCollection<string>? selectors, TimeSpan limit,
        TimeSpan? stall = null)
    {
        SessionRun? run = null;
        RunStoppedException? stopped = null;
        TimeSpan? stalledAt = null;
        var elapsed = TimeSpan.Zero;
        string? crash = null;
        int? exitCode = null;
        using var control = new ControlFile(Path.Combine(workDirectory, $"{name}.fresh-{Interlocked.Increment(ref _runs)}.control"), hitCapacity);
        var watch = Stopwatch.StartNew();
        await WithSession(control, active, active >= 0 ? $"mutant {active}, fresh" : "a fresh run with no mutant", async session =>
        {
            var launched = watch.Elapsed;
            try
            {
                run = await session.RunAsync(selectors, limit, _names, stall, options.Stalls == Stalls.Stop,
                    active >= 0 ? firstFailure.Stop : FirstFailureStop.None, stop);
            }
            catch (RunStoppedException e)
            {
                stopped = e;
            }

            finally
            {
                // From the launch, as the run's time is; also for a run that then crashed.
                stalledAt = session.StalledAt + launched;
            }

            elapsed = watch.Elapsed;
            return stopped is null && run?.Unusable is null;
        }, (e, exit, code) =>
        {
            crash = $"{e.GetType().Name}, {exit}";
            exitCode = code;
            elapsed = watch.Elapsed;
        });

        if (run is { Error: { } error, Unusable: { } why })
            options.Log(WarmServer.DiedLine($"mutant {active}, fresh, after its first failure", true, why, error));
        if (run?.EndedOnCancel is { } cleanly && firstFailure.Ended(cleanly)) options.Log(FirstFailure.GivenUp);

        // Read after the process is gone: the hit map holds everything it reached, children included.
        return new Run(run?.Finals ?? [], elapsed, stopped is not null, crash, control.ReadHits(), exitCode)
        {
            Silence = run?.Silence,
            FirstFailed = run?.FirstFailed,
            CutShort = run?.CutShort ?? false,
            CutOff = stopped is not null || crash is not null || run?.Unusable is not null,
            StalledAt = stalledAt,
            Stopped = stopped?.Why ?? "",
        };
    }

    /// <summary>
    /// Each test's group (class, fixture or Expecto list) by uid, from discovery in a process of its own, so a slow or
    /// failed discovery can't leave the warm server busy. Throws when discovery fails or takes longer than
    /// <paramref name="limit" />.
    /// </summary>
    public async Task<Dictionary<string, string>> DiscoverGroupsAsync(TimeSpan limit)
    {
        Dictionary<string, string>? groups = null;
        Exception? failure = null;
        using var control = new ControlFile(Path.Combine(workDirectory, $"{name}.discovery.control"), hitCapacity);
        await WithSession(control, -1, "test discovery", async session =>
        {
            groups = await session.DiscoverGroupsAsync(limit, stop);
            return true;
        }, (e, _, _) => failure = e);
        return groups ?? throw new InvalidOperationException("test discovery failed", failure);
    }

    /// <summary>
    /// The exit code in the client's message for a process that exited before connecting back ("… exited with code N
    /// before connecting back"), if there is one.
    /// </summary>
    internal static int? LaunchExitCode(string message) =>
        System.Text.RegularExpressions.Regex.Match(message, @"exited with code (-?\d+) before connecting back") is
        { Success: true } m && int.TryParse(m.Groups[1].Value, out var code)
            ? code
            : null;

    /// <summary>
    /// Launches a process on <paramref name="control" /> with <paramref name="active" />, runs <paramref name="use" />
    /// (whose result says whether the process can exit cleanly), and stops it; a failure goes to
    /// <paramref name="failed" />, with how the process ended and its exit code (its standard error goes to the log, headed by
    /// <paramref name="what" />).
    /// </summary>
    private async Task WithSession(ControlFile control, int active, string what, Func<MtpSession, Task<bool>> use,
        Action<Exception, string, int?> failed)
    {
        control.SetActive(active);
        var environment = new Dictionary<string, string?>(options.Environment)
        {
            ["INSTAR_MUTANT_FILE"] = control.Path,
        };
        if (active >= 0) firstFailure.AddTo(environment);
        MtpSession? session = null;
        var clean = false;
        try
        {
            var launch = MtpSession.LaunchAsync(testAssembly, environment, stop);
            if (await Task.WhenAny(launch, Task.Delay(LaunchLimit)) != launch)
            {
                // Stopped whenever it finishes starting; its control file is its own, so it can't touch another run.
                _ = launch.ContinueWith(t => t.Result.StopAsync(), TaskContinuationOptions.OnlyOnRanToCompletion);
                _ = launch.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                throw new InvalidOperationException($"the test process didn't start within {LaunchLimit.TotalSeconds:F0} s");
            }

            session = await launch;
            clean = await use(session);
        }
        catch (Exception e) when (!stop.IsCancellationRequested)
        {
            clean = false;
            var exit = "it didn't start";
            int? exitCode = null;
            if (session is null)
            {
                // A process that exits before connecting back: the client's message has its exit code and standard
                // error (a static initializer's stack overflow, or the out-of-memory killer while many start at once).
                options.Log($"  {what}: the test process didn't start: {e.Message}");
                exitCode = LaunchExitCode(e.Message);
                if (exitCode is { } c) exit = $"it didn't start, {MtpSession.ExitText(c)}";
            }
            else if (e is TimeoutException)
            {
                exit = "it hung"; // still running, stopped below
            }
            else
            {
                var (code, text, error) = await session.DiedAsync(TimeSpan.FromSeconds(2));
                (exit, exitCode) = (text, code);
                if (error is not null) options.Log(WarmServer.DiedLine(what, code is not null, text, error));
            }

            failed(e, exit, exitCode);
        }
        finally
        {
            if (session is not null)
            {
                // A clean exit when the run finished; a hung or broken process is stopped at once.
                var watch = Stopwatch.StartNew();
                if (clean) await session.ExitAsync(ExitWait, stop);
                var exit = watch.Elapsed;
                var ending = session.StopAsync();
                if (await Task.WhenAny(ending, Task.Delay(StopLimit)) != ending)
                    options.Log($"  a fresh test process didn't stop within {StopLimit.TotalSeconds:F0} s");
                WarmServer.LogSlowStop(options.Log, "a fresh test process", exit, watch.Elapsed - exit,
                    stop.IsCancellationRequested);
            }
        }
    }
}
