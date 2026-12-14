using System.Diagnostics;
using Microsoft.Testing.Platform.ServerMode.Client;

namespace Instar.Host;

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
    /// Runs the tests (the given selectors, or all) and returns each test's final state by uid, recording display names
    /// in <paramref name="names" />. Throws <see cref="TimeoutException" /> past <paramref name="timeout" />; the
    /// process is then still running, for the caller to stop.
    /// </summary>
    public async Task<(Dictionary<string, string> Finals, TimeSpan Elapsed)> RunAsync(
        IReadOnlyCollection<string>? selectors, TimeSpan timeout, Dictionary<string, string> names)
    {
        var final = new Dictionary<string, string>();

        void OnUpdate(object? _, MtpTestNodeUpdateEventArgs e)
        {
            foreach (var c in e.Changes)
            {
                if (c.Uid is { } uid && c.DisplayName is { } name)
                    lock (names) names[uid] = name;
                if (c.Uid is { } uid2 && c.ExecutionState is { } s && s is not ("in-progress" or "discovered"))
                    lock (final) final[uid2] = s;
            }
        }

        _client.TestNodesUpdated += OnUpdate;
        var watch = Stopwatch.StartNew();
        try
        {
            // On the thread pool, so a request that blocks before returning its task can't evade the timeout.
            var run = selectors is null
                ? Task.Run(() => _client.RunTestsAsync())
                : Task.Run(() => _client.RunTestsAsync(selectors));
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
            _client.TestNodesUpdated -= OnUpdate;
        }
    }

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
