using System.Diagnostics;
using Microsoft.Testing.Platform.ServerMode.Client;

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

    private MtpSession(MtpServerProcess process, MtpServerClient client)
    {
        _process = process;
        _client = client;
    }

    /// <summary>Starts the test application in server mode with the environment, and initialises the client.</summary>
    public static async Task<MtpSession> LaunchAsync(string testAssembly, IReadOnlyDictionary<string, string?> environment)
    {
        var options = new MtpServerClientOptions { ClientName = "instar", IsStateful = true };
        foreach (var (k, v) in environment) options.EnvironmentVariables[k] = v;
        var process = await MtpServerProcess.StartAsync(testAssembly, options);
        var client = new MtpServerClient(process.Connection, options);
        try
        {
            await client.InitializeAsync();
        }
        catch
        {
            client.Dispose();
            process.Dispose();
            throw;
        }

        return new MtpSession(process, client);
    }

    /// <summary>
    /// Runs the tests (the given selectors, or all), recording display names in <paramref name="names" />. Throws
    /// <see cref="RunStoppedException" /> past <paramref name="timeout" />, or once no test has started or finished for
    /// <paramref name="stall" /> (null: no such limit), unless <paramref name="stopStalled" /> is false and the stall is
    /// only recorded; the process is then still running, for the caller to stop. Every framework tried reports a test's
    /// start and result within about 0.2 s (spikes/result-streaming).
    /// </summary>
    public async Task<SessionRun> RunAsync(IReadOnlyCollection<string>? selectors, TimeSpan timeout,
        Dictionary<string, string> names, TimeSpan? stall = null, bool stopStalled = true)
    {
        var final = new Dictionary<string, string>();
        var durations = new Dictionary<string, TimeSpan>();
        var running = new Dictionary<string, TimeSpan>(); // the tests started and not finished: when they started
        var (last, silence) = (TimeSpan.Zero, TimeSpan.Zero); // the last update, and the longest wait for one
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

                    final[uid] = state;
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
        using var waits = new CancellationTokenSource();
        try
        {
            // On the thread pool, so a request that blocks before returning its task can't evade the timeout.
            var run = selectors is null
                ? Task.Run(() => _client.RunTestsAsync())
                : Task.Run(() => _client.RunTestsAsync(selectors));
            while (!run.IsCompleted)
            {
                TimeSpan wait;
                lock (final)
                {
                    var now = watch.Elapsed;
                    var quiet = now - last;
                    var stalled = stall is { } s && stalledAt is null && quiet >= s;
                    if (stalled) StalledAt = stalledAt = now;
                    if (now >= timeout || (stalled && stopStalled))
                    {
                        // The abandoned request faults once the process is stopped; observe that, so it isn't reported
                        // as an unobserved task exception.
                        _ = run.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                        List<string> stuck;
                        lock (names)
                            stuck = running.OrderBy(r => r.Value).Select(r => names.GetValueOrDefault(r.Key, r.Key)).ToList();
                        throw new RunStoppedException(now < timeout, now, quiet, stalledAt, stuck);
                    }

                    wait = timeout - now;
                    if (stall is { } limit && stalledAt is null && limit - quiet < wait) wait = limit - quiet;
                }

                // Rounded up, so it doesn't wake just short of a limit and spin.
                await Task.WhenAny(run, Task.Delay(wait + TimeSpan.FromMilliseconds(1), waits.Token));
            }

            await run;
            lock (final)
                return new SessionRun(new Dictionary<string, string>(final), watch.Elapsed)
                {
                    Durations = new Dictionary<string, TimeSpan>(durations),
                    Silence = Longer(silence, watch.Elapsed - last),
                    StalledAt = stalledAt,
                };
        }
        finally
        {
            _client.TestNodesUpdated -= OnUpdate;
            await waits.CancelAsync();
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
    public async Task<Dictionary<string, string>> DiscoverGroupsAsync(TimeSpan timeout)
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
            var discover = Task.Run(() => _client.DiscoverTestsAsync());
            if (await Task.WhenAny(discover, Task.Delay(timeout)) != discover)
            {
                _ = discover.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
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

    /// <summary>Asks the process to exit, waiting at most <paramref name="wait" />.</summary>
    public async Task ExitAsync(TimeSpan wait)
    {
        try
        {
            await _client.ExitAsync().WaitAsync(wait);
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
            _client.Dispose();
            _process.Dispose();
        });
}
