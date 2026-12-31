using System.Diagnostics;
using Microsoft.Testing.Platform.ServerMode.Client;
using Microsoft.Testing.Platform.ServerMode.Client.Protocol.ServerMode;

namespace Instar.Host;

/// <summary>One run of tests in a session.</summary>
/// <param name="Finals">Each test's final state by uid.</param>
/// <param name="Elapsed">The run's time.</param>
internal sealed record SessionRun(Dictionary<string, string> Finals, TimeSpan Elapsed)
{
    /// <summary>Each test's time by uid: the framework's own, or from its start to its result as they arrived.</summary>
    public Dictionary<string, TimeSpan> Durations { get; init; } = [];

    /// <summary>The longest the run went without a test starting or finishing, its start and end included.</summary>
    public TimeSpan Silence { get; init; }

    /// <summary>When the run first went silent past its stall limit, with the limit only recorded.</summary>
    public TimeSpan? StalledAt { get; init; }

    /// <summary>The uid of the first test to fail.</summary>
    public string? FirstFailed { get; init; }

    /// <summary>The run was being stopped for that failure: <see cref="Finals" /> can lack tests that didn't run.</summary>
    public bool CutShort { get; init; }

    /// <summary>Why the process must be restarted after a run cut short: it ended, or tests still running hung.</summary>
    public string? Unusable { get; init; }

    /// <summary>The process ended after the run was cancelled: whether cleanly (exit code 0). Null when it didn't.</summary>
    public bool? EndedOnCancel { get; init; }

    /// <summary>The end of the standard error of a process that ended after the failure.</summary>
    public string? Error { get; init; }
}

/// <summary>A run past its time limit, or silent past its stall limit. The process is still running.</summary>
internal sealed class RunStoppedException(bool stalled, TimeSpan after, TimeSpan silence, TimeSpan? stalledAt,
    IReadOnlyList<string> running) : TimeoutException
{
    /// <summary>Stopped for its silence, not at its time limit.</summary>
    public bool Stalled => stalled;

    /// <summary>How long the run had taken.</summary>
    public TimeSpan After => after;

    /// <summary>When it went silent past its stall limit, whichever limit stopped it.</summary>
    public TimeSpan? StalledAt => stalledAt;

    /// <summary>Why the run was stopped, and which tests were running, for a mutant's note.</summary>
    public string Why =>
        (stalled ? $"stalled: no test started or finished for {silence.TotalSeconds:F0} s" : "stopped at the time limit")
        + (running.Count == 0 ? "" : $" (running: {string.Join(", ", running.Take(3))}"
                                     + (running.Count > 3 ? $" and {running.Count - 3} more)" : ")"));
}

/// <summary>
/// One test application process in Microsoft.Testing.Platform's server mode, and the client talking to it: the warm
/// server's process, or a fresh server's (M2 decision D2).
/// </summary>
internal sealed class MtpSession
{
    private readonly MtpServerProcess _process;
    private readonly MtpServerClient _client;
    private readonly PipeThreads _threads;
    private int _requests = 1; // sent so far: the connection numbers them from 1, and the first initializes the client

    private MtpSession(MtpServerProcess process, MtpServerClient client, PipeThreads threads)
    {
        _process = process;
        _client = client;
        _threads = threads;
    }

    /// <summary>
    /// Starts the test application in server mode with the environment, and initializes the client.
    /// <paramref name="cancel" /> stops the launch, and the process with it.
    /// </summary>
    public static async Task<MtpSession> LaunchAsync(string testAssembly, IReadOnlyDictionary<string, string?> environment,
        CancellationToken cancel = default)
    {
        var options = new MtpServerClientOptions { ClientName = "instar", IsStateful = true };
        foreach (var (k, v) in environment) options.EnvironmentVariables[k] = v;
        var threads = PipeThreads.Reserve();
        try
        {
            var process = await MtpServerProcess.StartAsync(testAssembly, options, cancel);
            var client = new MtpServerClient(process.Connection, options);
            try
            {
                await client.InitializeAsync(cancel);
            }
            catch
            {
                client.Dispose();
                process.Dispose();
                throw;
            }

            return new MtpSession(process, client, threads);
        }
        catch
        {
            threads.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Runs the tests (the given selectors, or all), recording display names in <paramref name="names" />. Throws
    /// <see cref="RunStoppedException" /> past <paramref name="timeout" />, or once no test has started or finished for
    /// <paramref name="stall" /> (null: no such limit), unless <paramref name="stopStalled" /> is false and the stall is
    /// only recorded; the process is then still running, for the caller to stop. With <paramref name="atFailure" />, the
    /// run ends at its first failing test, once the tests already running have finished; if they hang, or the process
    /// ends, the run is returned all the same (<see cref="SessionRun.Unusable" />), as its failure is known. Every framework tried reports a test's
    /// start and result within about 0.2 s (spikes/result-streaming). <paramref name="cancel" /> gives the run up at
    /// once, throwing <see cref="OperationCanceledException" />: the process is then still running it.
    /// </summary>
    public async Task<SessionRun> RunAsync(IReadOnlyCollection<string>? selectors, TimeSpan timeout,
        Dictionary<string, string> names, TimeSpan? stall = null, bool stopStalled = true,
        FirstFailureStop atFailure = FirstFailureStop.None, CancellationToken cancel = default)
    {
        cancel.ThrowIfCancellationRequested();
        var final = new Dictionary<string, string>();
        var durations = new Dictionary<string, TimeSpan>();
        var running = new Dictionary<string, TimeSpan>(); // the tests started and not finished: when they started
        var (last, silence) = (TimeSpan.Zero, TimeSpan.Zero); // the last update, and the longest wait for one
        string? firstFailed = null;
        var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // What the process wrote before this run isn't this run's, should it crash (a warm process runs many).
        _errorBefore = StandardError();
        TimeSpan? stalledAt = StalledAt = null;
        var watch = Stopwatch.StartNew();

        void OnUpdate(object? _, MtpTestNodeUpdateEventArgs e)
        {
            foreach (var c in e.Changes)
            {
                if (c.Uid is not { } uid) continue;
                if (c.DisplayName is { } name)
                    lock (names) names[uid] = name;
                if (c.ExecutionState is not { } state || state == "discovered") continue;
                lock (final)
                {
                    var now = watch.Elapsed;
                    (last, silence) = (now, Longer(silence, now - last));
                    if (state == "in-progress")
                    {
                        running[uid] = now;
                        continue;
                    }

                    // A failure stays: a data-driven test can report each row under one uid.
                    if (!final.TryGetValue(uid, out var before) || !WarmServer.IsFailure(before)) final[uid] = state;
                    if (firstFailed is null && WarmServer.IsFailure(state))
                    {
                        firstFailed = uid;
                        failed.TrySetResult();
                    }

                    var invariant = System.Globalization.CultureInfo.InvariantCulture;
                    var own = c.Node.TryGetValue("time.duration-ms", out var d) &&
                              double.TryParse(Convert.ToString(d, invariant), invariant, out var ms)
                        ? TimeSpan.FromMilliseconds(ms)
                        : TimeSpan.Zero;
                    if (running.Remove(uid, out var started)) own = Longer(own, now - started);
                    // The longest, as a data-driven test can report each row under one uid.
                    durations[uid] = Longer(own, durations.GetValueOrDefault(uid));
                }
            }
        }

        _client.TestNodesUpdated += OnUpdate;
        using var waits = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        try
        {
            var request = ++_requests;
            // On the thread pool, so a request that blocks before returning its task can't evade the timeout.
            var run = selectors is null
                ? Task.Run(() => _client.RunTestsAsync())
                : Task.Run(() => _client.RunTestsAsync(selectors));
            var ending = false; // a test failed, and the run is being stopped for it
            var cancelSent = false;
            string? unusable = null;
            bool? endedOnCancel = null;
            string? error = null;
            while (!run.IsCompleted)
            {
                if (cancel.IsCancellationRequested)
                {
                    _ = run.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                    throw new OperationCanceledException(cancel);
                }

                if (!ending && atFailure != FirstFailureStop.None && failed.Task.IsCompleted)
                {
                    ending = true;
                    // Not the client's own cancellation, which gives up on the reply: that says when the tests already
                    // running have finished, so none runs on under the next mutant.
                    if (atFailure == FirstFailureStop.Cancel) cancelSent = await CancelAsync(request);

                    // The wait for them starts here.
                    lock (final) last = watch.Elapsed;
                    continue;
                }

                TimeSpan wait;
                lock (final)
                {
                    var now = watch.Elapsed;
                    var quiet = now - last;
                    // A recorded stall isn't recorded again.
                    var stalled = stall is { } s && (stalledAt is null || ending) && quiet >= s;
                    // Once a test has failed, a hang says nothing more about the mutant: it isn't recorded as a stall.
                    if (stalled && !ending) StalledAt = stalledAt = now;
                    if (now >= timeout || (stalled && (stopStalled || ending)))
                    {
                        // The abandoned request faults once the process is stopped; observe that, so it isn't reported
                        // as an unobserved task exception.
                        _ = run.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                        List<string> stuck;
                        lock (names)
                            stuck = running.OrderBy(r => r.Value).Select(r => names.GetValueOrDefault(r.Key, r.Key)).ToList();
                        var stopped = new RunStoppedException(now < timeout, now, quiet, stalledAt, stuck);
                        if (!ending) throw stopped;
                        unusable = stopped.Why;
                        break;
                    }

                    // Once a stall is recorded, only the time limit is left.
                    wait = NextLook(timeout - now, stalledAt is null || ending ? stall - quiet : null);
                }

                var pause = Task.Delay(wait, waits.Token);
                await (ending || atFailure == FirstFailureStop.None
                    ? Task.WhenAny(run, pause)
                    : Task.WhenAny(run, failed.Task, pause));
            }

            // The process can end right after its first failure, before the loop sees it (Windows nightly, 2026-12-19): the
            // client reads in order, so the failure was signaled before the connection closed, and it still stands.
            if (!ending && atFailure != FirstFailureStop.None && failed.Task.IsCompleted) ending = true;

            if (unusable is null)
                try
                {
                    await run;
                }
                catch (MtpServerErrorException) when (cancelSent)
                {
                    // The reply to a cancelled request.
                }
                catch (MtpServerClientException) when (ending)
                {
                    (var code, var exit, error) = await DiedAsync(TimeSpan.FromSeconds(2));
                    unusable = $"the test process ended ({exit})";
                    // Only after a cancel does the ending say whether the framework honors it: otherwise it's no
                    // evidence either way, and isn't counted (FirstFailure.Ended).
                    if (cancelSent) endedOnCancel = code == 0;
                }

            lock (final)
                return new SessionRun(new Dictionary<string, string>(final), watch.Elapsed)
                {
                    Durations = new Dictionary<string, TimeSpan>(durations),
                    Silence = Longer(silence, watch.Elapsed - last),
                    StalledAt = stalledAt,
                    FirstFailed = firstFailed,
                    CutShort = firstFailed is not null && atFailure != FirstFailureStop.None,
                    Error = error,
                    Unusable = unusable,
                    EndedOnCancel = endedOnCancel,
                };
        }
        finally
        {
            _client.TestNodesUpdated -= OnUpdate;
            await waits.CancelAsync();
        }
    }

    /// <summary>
    /// How long to wait before looking at a run's limits again, with this much left of its time limit and (null: not
    /// watched) its stall limit: until the nearer, rounded up so as not to wake just short of it and spin, and never
    /// less than that, as a limit can already be past when a timer wakes late (Windows' tick is about 15 ms).
    /// </summary>
    internal static TimeSpan NextLook(TimeSpan timeLeft, TimeSpan? stallLeft)
    {
        var left = stallLeft is { } s && s < timeLeft ? s : timeLeft;
        return Longer(left, TimeSpan.Zero) + TimeSpan.FromMilliseconds(1);
    }

    /// <summary>Asks the server to cancel the request. False when it couldn't be sent: the connection broke.</summary>
    private async Task<bool> CancelAsync(int request)
    {
        try
        {
            await _process.Connection.SendNotificationAsync(JsonRpcMethods.CancelRequest, new CancelRequestArgs(request),
                CancellationToken.None);
            return true;
        }
        catch (Exception)
        {
            // The connection broke: the run's own wait says so.
            return false;
        }
    }

    /// <summary>When the last run went silent past its stall limit, if it did: for one that then broke the connection.</summary>
    public TimeSpan? StalledAt { get; private set; }

    internal static TimeSpan Longer(TimeSpan a, TimeSpan b) => a > b ? a : b;

    /// <summary>
    /// Discovers the tests and returns each one's group: its class or fixture (<c>location.namespace</c> and
    /// <c>location.type</c>), or for Expecto its test list (spikes/test-groups: every framework tried reports them).
    /// A test without a location is a group of its own.
    /// </summary>
    public async Task<Dictionary<string, string>> DiscoverGroupsAsync(TimeSpan timeout, CancellationToken cancel = default)
    {
        var groups = new Dictionary<string, string>();

        void OnUpdate(object? _, MtpTestNodeUpdateEventArgs e)
        {
            foreach (var c in e.Changes)
            {
                if (c.Uid is not { } uid || c.NodeType is "group") continue;
                var type = c.Node.TryGetValue("location.type", out var t) ? t?.ToString() : null;
                var ns = c.Node.TryGetValue("location.namespace", out var n) ? n?.ToString() : null;
                lock (groups) groups[uid] = type is null ? $"test {uid}" : $"{ns}.{type}";
            }
        }

        _client.TestNodesUpdated += OnUpdate;
        try
        {
            _requests++;
            var discover = Task.Run(() => _client.DiscoverTestsAsync());
            if (await Task.WhenAny(discover, Task.Delay(timeout, cancel)) != discover)
            {
                _ = discover.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                cancel.ThrowIfCancellationRequested();
                throw new TimeoutException();
            }

            await discover;
            lock (groups) return new Dictionary<string, string>(groups);
        }
        finally
        {
            _client.TestNodesUpdated -= OnUpdate;
        }
    }

    /// <summary>
    /// What a process that broke the connection left: whether it exited (waiting at most <paramref name="wait" />), its
    /// exit code, with the signal that ended it on Unix, and the last lines of what it wrote to standard error since
    /// the last run began (null when nothing). For the note and the log, so a crash can be told from a kill (M2 T6).
    /// </summary>
    public async Task<(int? Code, string Exit, string? Error)> DiedAsync(TimeSpan wait)
    {
        var watch = Stopwatch.StartNew();
        while (_process.ExitCode is null && watch.Elapsed < wait) await Task.Delay(50);
        // Standard error arrives on its own reader, which can still be delivering after the exit (a stack overflow's
        // trace): wait until it stops growing, briefly.
        var error = StandardError();
        for (var settle = Stopwatch.StartNew(); settle.ElapsedMilliseconds < 500;)
        {
            await Task.Delay(100);
            var now = StandardError();
            if (now.Length == error.Length) break;
            error = now;
        }

        var own = Since(error, _errorBefore);
        var code = _process.ExitCode;
        return (code, ExitText(code), own.Length == 0 ? null : LastLines(own, 20));
    }

    private string _errorBefore = "";

    /// <summary>The process's standard error so far (the client keeps its last 64 KiB), without the client's label.</summary>
    private string StandardError()
    {
        const string label = "Standard error: ";
        var text = _process.GetStandardError();
        return text.StartsWith(label, StringComparison.Ordinal) ? text[label.Length..] : text;
    }

    /// <summary>
    /// What <paramref name="now" /> has after <paramref name="before" />: the client keeps only the last 64 KiB, so
    /// when the start has been dropped, what follows the end of <paramref name="before" /> (its last 200 characters),
    /// or all of it.
    /// </summary>
    internal static string Since(string now, string before)
    {
        if (now.StartsWith(before, StringComparison.Ordinal)) return now[before.Length..].Trim();
        var tail = before[Math.Max(0, before.Length - 200)..];
        var at = now.LastIndexOf(tail, StringComparison.Ordinal);
        return (at < 0 ? now : now[(at + tail.Length)..]).Trim();
    }

    /// <summary>
    /// Whether an exit code says the process was killed with SIGKILL, which Instar sends only after a run's time limit
    /// (and doesn't report as a crash): on Linux, most likely the out-of-memory killer.
    /// </summary>
    internal static bool KilledBySignal(int? code) => code == 137 && !OperatingSystem.IsWindows();

    /// <summary>An exit code as a note says it: a code over 128 on Unix is a signal's (128 plus its number).</summary>
    internal static string ExitText(int? code) =>
        code switch
        {
            null => "no exit code yet",
            -1073741571 => "exit code 0xC00000FD (stack overflow)",
            { } c when c > 128 && c < 160 && !OperatingSystem.IsWindows() => c switch
            {
                134 => "exit code 134 (SIGABRT: an abort, a stack overflow on .NET)",
                137 => "exit code 137 (SIGKILL: killed, the out-of-memory killer, say)",
                139 => "exit code 139 (SIGSEGV)",
                _ => $"exit code {c} (signal {c - 128})",
            },
            { } c => $"exit code {c}",
        };

    internal static string LastLines(string text, int count)
    {
        var lines = text.Split('\n');
        return string.Join('\n', lines.Skip(Math.Max(0, lines.Length - count)));
    }

    /// <summary>
    /// Asks the process to exit, waiting at most <paramref name="wait" />, and no longer once <paramref name="stop" />
    /// is set: a run being stopped doesn't wait for a clean exit.
    /// </summary>
    public async Task ExitAsync(TimeSpan wait, CancellationToken stop)
    {
        try
        {
            await _client.ExitAsync().WaitAsync(wait, stop);
        }
        catch (Exception)
        {
            // Stopped by StopAsync either way.
        }
    }

    /// <summary>
    /// Stops the process. Never by process id: MtpServerProcess.ProcessId returns 0 once the server has exited, and a
    /// crashing server can exit between any check and the read. Process.GetProcessById(0) succeeds on macOS
    /// (kernel_task), and Kill(entireProcessTree: true) then sends kill(0, SIGSTOP): it stops every process in the
    /// host's own process group, the host included. Dispose() kills through its own Process handle instead (bounded,
    /// 5 s). Disposal waits for the transport and the process, so it runs off the caller's thread, where a caller can
    /// bound it.
    /// </summary>
    public Task StopAsync() =>
        Task.Run(() =>
        {
            // Each whatever happens to the one before: nothing calls this again.
            try
            {
                _client.Dispose();
            }
            finally
            {
                try
                {
                    _process.Dispose();
                }
                finally
                {
                    // The client doesn't say when its reads end. A process the tests started can keep them waiting
                    // after a clean exit: then they hold their two threads without this reserve, as they did before it.
                    _threads.Dispose();
                }
            }
        });
}
