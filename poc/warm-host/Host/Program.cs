// PoC 1 host: runs hand-instrumented mutants against a test project, either in one warm MTP server-mode
// process (mutant switched through a memory-mapped file) or one process per mutant (cold), and writes
// Stryker-schema JSON reports that tools/compare/compare.fsx can score.
//
// Usage:
//   Host --tests <test.dll> --manifest <mutants.json> --source <original source root> --out <dir>
//        [--modes warm,cold] [--load-tracer <LoadTracer.dll>]

using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Testing.Platform.ServerMode.Client;

namespace Instar.WarmHost;

// PoC 1 manifests locate a mutant by LineContains + Original; generated manifests (PoC 2) give exact positions
// (1-based, end column exclusive) and may carry a final Status, e.g. CompileError for mutants removed by rollback.
internal sealed record Mutant(int Id, string File, string? LineContains, string Original, string Replacement, string Mutator,
    int? Line = null, int? Column = null, int? EndLine = null, int? EndColumn = null, string? Status = null);

internal sealed record Outcome(int Id, string Status, double Ms, string Note);

internal static class Program
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true, WriteIndented = true };

    private static async Task<int> Main(string[] args)
    {
        string Arg(string name, string? fallback = null) =>
            args.SkipWhile(a => a != name).Skip(1).FirstOrDefault() ?? fallback ?? throw new ArgumentException($"{name} is required");

        var tests = Path.GetFullPath(Arg("--tests"));
        var allMutants = JsonSerializer.Deserialize<List<Mutant>>(File.ReadAllText(Arg("--manifest")), Json)!;
        var mutants = allMutants.Where(m => m.Status is null).ToList();
        var preset = allMutants.Where(m => m.Status is not null).Select(m => new Outcome(m.Id, m.Status!, 0, "set by generator")).ToList();
        var sourceRoot = Path.GetFullPath(Arg("--source"));
        var outDir = Directory.CreateDirectory(Arg("--out")).FullName;
        var modes = Arg("--modes", "warm,cold").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (modes.Length == 0 || modes.Any(m => m is not ("warm" or "cold")))
            throw new ArgumentException($"--modes takes warm and/or cold, got '{Arg("--modes")}'");
        var tracer = args.Contains("--load-tracer") ? Path.GetFullPath(Arg("--load-tracer")) : null;
        // Locate every mutant now, so a bad manifest fails before minutes of test runs rather than at report time.
        var locations = Locate(allMutants, sourceRoot);
        var name = Path.GetFileNameWithoutExtension(tests);
        var log = new Log(Path.Combine(outDir, $"{name}.log"));

        var extraEnv = new Dictionary<string, string?>();
        if (tracer is not null)
        {
            extraEnv["DOTNET_STARTUP_HOOKS"] = tracer;
            extraEnv["LOADTRACE_DIR"] = Directory.CreateDirectory(Path.Combine(outDir, "loads")).FullName;
        }

        // 1. Coverage run: one ordinary (non-server) process with no mutant active.
        var coverageFile = Path.Combine(outDir, $"{name}.coverage.txt");
        File.Delete(coverageFile); // a file left by an earlier run must not pass for this run's coverage
        var baseline = await RunProcessAsync(tests, new(extraEnv) { ["INSTAR_COVERAGE_FILE"] = coverageFile }, TimeSpan.FromMinutes(2));
        log.Write($"baseline (cold, with coverage): exit={baseline.ExitCode} ms={baseline.Ms:F0}");
        if (baseline.ExitCode != 0)
        {
            log.Write("Baseline failed; stopping.");
            return 1;
        }

        var lines = File.Exists(coverageFile) ? File.ReadAllLines(coverageFile) : [];
        var covered = lines.Where(l => l.StartsWith("hit ")).Select(l => int.Parse(l[4..])).ToHashSet();
        var once = lines.Where(l => l.StartsWith("once ")).Select(l => int.Parse(l[5..])).ToHashSet();
        log.Write($"covered: {covered.Count}/{mutants.Count}; once-per-process: [{string.Join(", ", once.Order())}]");

        var coldTimeout = TimeSpan.FromMilliseconds(Math.Max(15_000, baseline.Ms * 5));
        var summary = new JsonObject { ["testProject"] = name, ["baselineColdMs"] = baseline.Ms, ["covered"] = covered.Count, ["once"] = new JsonArray(once.Order().Select(i => (JsonNode)i).ToArray()) };

        foreach (var mode in modes)
        {
            var outcomes = new List<Outcome>();
            var sw = Stopwatch.StartNew();

            if (mode == "warm")
            {
                await using var warm = new WarmServer(tests, extraEnv, log);
                var (testCount, warmBaselineMs) = await warm.StartAsync();
                summary["warmTests"] = testCount;
                summary["warmBaselineMs"] = warmBaselineMs;
                summary["multiRequestSupport"] = warm.MultiRequestSupport;

                foreach (var m in mutants.Where(m => covered.Contains(m.Id)))
                {
                    if (once.Contains(m.Id))
                    {
                        // Code that ran once per process already ran unmutated in the warm process: use a fresh one.
                        var cold = await RunColdAsync(tests, m.Id, extraEnv, coldTimeout);
                        outcomes.Add(cold with { Note = "fresh process (once-per-process code)" });
                    }
                    else if (warm.Broken)
                    {
                        // The warm server couldn't be restarted: finish the run one process per mutant.
                        var cold = await RunColdAsync(tests, m.Id, extraEnv, coldTimeout);
                        outcomes.Add(cold with { Note = "fresh process (warm server could not restart)" });
                    }
                    else
                    {
                        outcomes.Add(await warm.RunMutantAsync(m.Id));
                    }

                    log.Write($"warm  #{m.Id,3} {outcomes[^1].Status,-12} {outcomes[^1].Ms,7:F0} ms  {outcomes[^1].Note}");
                }

                summary["warmRestarts"] = warm.Restarts;
            }
            else
            {
                foreach (var m in mutants.Where(m => covered.Contains(m.Id)))
                {
                    outcomes.Add(await RunColdAsync(tests, m.Id, extraEnv, coldTimeout));
                    log.Write($"cold  #{m.Id,3} {outcomes[^1].Status,-12} {outcomes[^1].Ms,7:F0} ms  {outcomes[^1].Note}");
                }
            }

            outcomes.AddRange(mutants.Where(m => !covered.Contains(m.Id)).Select(m => new Outcome(m.Id, "NoCoverage", 0, "")));
            outcomes.AddRange(preset);
            summary[$"{mode}TotalMs"] = sw.Elapsed.TotalMilliseconds;
            var run = outcomes.Where(o => o.Status is "Killed" or "Survived" && !o.Note.StartsWith("fresh")).ToList();
            summary[$"{mode}MeanMsPerMutant"] = run.Count == 0 ? 0 : run.Average(o => o.Ms);
            File.WriteAllText(Path.Combine(outDir, $"{name}.{mode}.json"), Report(allMutants, outcomes, sourceRoot, locations).ToJsonString(Json));
            // Real-world trial: every outcome with its time and note, for per-mutant timing and failure analysis.
            File.WriteAllText(Path.Combine(outDir, $"{name}.{mode}.outcomes.json"), JsonSerializer.Serialize(outcomes, Json));
        }

        File.WriteAllText(Path.Combine(outDir, $"{name}.summary.json"), summary.ToJsonString(Json));
        log.Write(summary.ToJsonString(Json));
        return 0;
    }

    private static async Task<Outcome> RunColdAsync(string tests, int id, Dictionary<string, string?> extraEnv, TimeSpan timeout)
    {
        var r = await RunProcessAsync(tests, new(extraEnv) { ["INSTAR_ACTIVE"] = id.ToString() }, timeout);
        // MTP exits with 2 when tests fail; xUnit v3 uses 1. Anything else (a crash, a stack overflow) is a runtime error.
        var status = r.TimedOut ? "Timeout" : r.ExitCode == 0 ? "Survived" : r.ExitCode is 1 or 2 ? "Killed" : "RuntimeError";
        return new Outcome(id, status, r.Ms, r.TimedOut ? "killed after timeout" : $"exit {r.ExitCode}");
    }

    private static async Task<(int ExitCode, double Ms, bool TimedOut)> RunProcessAsync(
        string tests, Dictionary<string, string?> env, TimeSpan timeout)
    {
        var psi = new ProcessStartInfo("dotnet", [tests])
        {
            WorkingDirectory = Path.GetDirectoryName(tests)!,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var (k, v) in env) psi.Environment[k] = v;

        var sw = Stopwatch.StartNew();
        using var p = Process.Start(psi)!;
        _ = p.StandardOutput.ReadToEndAsync();
        _ = p.StandardError.ReadToEndAsync();
        using var cts = new CancellationTokenSource(timeout);
        try
        {
            await p.WaitForExitAsync(cts.Token);
            return (p.ExitCode, sw.Elapsed.TotalMilliseconds, false);
        }
        catch (OperationCanceledException)
        {
            p.Kill(entireProcessTree: true);
            return (-1, sw.Elapsed.TotalMilliseconds, true);
        }
    }

    /// <summary>Resolves each mutant's position: exact fields from a generated manifest, or LineContains + Original.</summary>
    private static Dictionary<int, (int Line, int Col, int EndLine, int EndCol)> Locate(List<Mutant> mutants, string sourceRoot)
    {
        var result = new Dictionary<int, (int, int, int, int)>();
        foreach (var group in mutants.GroupBy(m => m.File))
        {
            var path = Path.Combine(sourceRoot, group.Key);
            if (!File.Exists(path)) throw new InvalidOperationException($"manifest file '{group.Key}' not found under {sourceRoot}");
            var lines = File.ReadAllText(path).Split('\n');
            foreach (var m in group)
            {
                if (m.Line is { } l)
                {
                    if (m.Column is not { } c || m.EndLine is not { } el || m.EndColumn is not { } ec)
                        throw new InvalidOperationException($"mutant {m.Id}: line is set but column, endLine or endColumn is missing");
                    result[m.Id] = (l, c, el, ec);
                    continue;
                }

                if (string.IsNullOrEmpty(m.LineContains)) throw new InvalidOperationException($"mutant {m.Id}: neither line nor lineContains is set");
                var matches = lines.Select((text, i) => (text, line: i + 1)).Where(x => x.text.Contains(m.LineContains)).ToList();
                if (matches.Count != 1) throw new InvalidOperationException($"mutant {m.Id}: '{m.LineContains}' matches {matches.Count} lines");
                var (text, line) = matches[0];
                var col = text.IndexOf(m.Original, StringComparison.Ordinal) + 1;
                if (col == 0) throw new InvalidOperationException($"mutant {m.Id}: '{m.Original}' not on line {line}");
                result[m.Id] = (line, col, line, col + m.Original.Length);
            }
        }

        return result;
    }

    /// <summary>Stryker mutation-testing-elements schema, only the fields compare.fsx reads.</summary>
    private static JsonObject Report(List<Mutant> mutants, List<Outcome> outcomes, string sourceRoot,
        Dictionary<int, (int Line, int Col, int EndLine, int EndCol)> locations)
    {
        var files = new JsonObject();
        foreach (var group in mutants.GroupBy(m => m.File))
        {
            var list = new JsonArray();
            foreach (var m in group)
            {
                var (l, c, el, ec) = locations[m.Id];
                list.Add(Entry(m, outcomes.Single(x => x.Id == m.Id), l, c, el, ec));
            }

            files[group.Key] = new JsonObject
            {
                ["language"] = group.Key.EndsWith(".cs") ? "csharp" : "fsharp",
                ["source"] = File.ReadAllText(Path.Combine(sourceRoot, group.Key)),
                ["mutants"] = list,
            };
        }

        static JsonObject Entry(Mutant m, Outcome o, int line, int col, int endLine, int endCol) => new()
        {
            ["id"] = m.Id.ToString(),
            ["mutatorName"] = m.Mutator,
            ["replacement"] = m.Replacement,
            ["status"] = o.Status,
            ["location"] = new JsonObject
            {
                ["start"] = new JsonObject { ["line"] = line, ["column"] = col },
                ["end"] = new JsonObject { ["line"] = endLine, ["column"] = endCol },
            },
        };

        return new JsonObject { ["schemaVersion"] = "2", ["thresholds"] = new JsonObject { ["high"] = 80, ["low"] = 60 }, ["files"] = files };
    }
}

/// <summary>
/// One warm MTP server-mode test process. The active mutant id lives in a 4-byte memory-mapped file that the
/// injected MutantControl reads on every check, so switching mutants needs no restart. The process is restarted
/// only when a mutant crashes it (e.g. a stack overflow) or hangs past the timeout.
/// </summary>
internal sealed class WarmServer(string tests, Dictionary<string, string?> extraEnv, Log log) : IAsyncDisposable
{
    private readonly string _mutantFile = Path.Combine(Path.GetTempPath(), $"instar-{Guid.NewGuid():N}.mutant");
    private MtpServerProcess? _process;
    private MtpServerClient? _client;
    private TimeSpan _timeout = TimeSpan.FromSeconds(10);

    public int Restarts { get; private set; }

    /// <summary>True once a restart has failed: the caller should finish the run cold.</summary>
    public bool Broken { get; private set; }

    // Skipped and other non-failing states don't count against a run.
    private static bool IsFailure(string state) => state is "failed" or "error" or "timed-out" or "cancelled";
    public bool MultiRequestSupport { get; private set; }
    private int _expectedTests;

    public async Task<(int Tests, double BaselineMs)> StartAsync()
    {
        WriteActive(-1);
        await LaunchAsync();
        var (states, ms) = await RunAllAsync(TimeSpan.FromMinutes(2));
        _expectedTests = states.Count;
        var failed = states.Count(IsFailure);
        log.Write($"warm baseline: {states.Count} tests, {failed} failed, {ms:F0} ms; multiRequestSupport={MultiRequestSupport}");
        if (failed > 0 || states.Count == 0) throw new InvalidOperationException("warm baseline did not pass");
        _timeout = TimeSpan.FromMilliseconds(Math.Max(3_000, ms * 20));
        return (states.Count, ms);
    }

    public async Task<Outcome> RunMutantAsync(int id)
    {
        WriteActive(id);
        try
        {
            var (states, ms) = await RunAllAsync(_timeout);
            var killed = states.Any(IsFailure);
            if (!killed && states.Count < _expectedTests)
                return new Outcome(id, "RuntimeError", ms, $"only {states.Count}/{_expectedTests} results");
            return new Outcome(id, killed ? "Killed" : "Survived", ms, $"{states.Count(IsFailure)} failed");
        }
        catch (TimeoutException)
        {
            return new Outcome(id, "Timeout", _timeout.TotalMilliseconds, "host killed; " + await RecoverAsync());
        }
        catch (Exception e)
        {
            // The server process died mid-run (stack overflow, crash) or the connection broke: the mutant changed
            // behaviour.
            var exit = _process?.ExitCode;
            return new Outcome(id, "RuntimeError", 0, $"host crashed (exit {exit?.ToString() ?? "not yet known"}, {e.GetType().Name}); " + await RecoverAsync());
        }
        finally
        {
            WriteActive(-1);
        }
    }

    /// <summary>
    /// Restarts the server with no mutant active and runs one baseline in it, so static initialisers and lazy values
    /// in the new process are computed unmutated before the next mutant runs. Never throws: a failure marks the
    /// server Broken.
    /// </summary>
    private async Task<string> RecoverAsync()
    {
        WriteActive(-1);
        try
        {
            await RestartAsync();
            var (states, _) = await RunAllAsync(_timeout);
            if (states.Any(IsFailure) || states.Count < _expectedTests)
                throw new InvalidOperationException($"baseline after restart: {states.Count(IsFailure)} failed, {states.Count}/{_expectedTests} results");
            return "restarted";
        }
        catch (Exception e)
        {
            Broken = true;
            log.Write($"      restart failed ({e.GetType().Name}: {e.Message}); remaining mutants run cold");
            return "restart failed";
        }
    }

    private async Task<(List<string> States, double Ms)> RunAllAsync(TimeSpan timeout)
    {
        var final = new Dictionary<string, string>();
        void OnUpdate(object? _, MtpTestNodeUpdateEventArgs e)
        {
            foreach (var c in e.Changes)
                if (c.Uid is { } uid && c.ExecutionState is { } s && s is not ("in-progress" or "discovered"))
                    lock (final) final[uid] = s;
        }

        _client!.TestNodesUpdated += OnUpdate;
        var sw = Stopwatch.StartNew();
        try
        {
            // On the thread pool, so a request that blocks before returning its task can't evade the timeout.
            var client = _client;
            var run = Task.Run(() => client.RunTestsAsync());
            if (await Task.WhenAny(run, Task.Delay(timeout)) != run) throw new TimeoutException();
            await run;
            lock (final) return (final.Values.ToList(), sw.Elapsed.TotalMilliseconds);
        }
        finally
        {
            _client.TestNodesUpdated -= OnUpdate;
        }
    }

    private async Task LaunchAsync()
    {
        var options = new MtpServerClientOptions { ClientName = "instar-poc", IsStateful = true };
        options.EnvironmentVariables["INSTAR_MUTANT_FILE"] = _mutantFile;
        foreach (var (k, v) in extraEnv) options.EnvironmentVariables[k] = v;
        _process = await MtpServerProcess.StartAsync(tests, options);
        _client = new MtpServerClient(_process.Connection, options);
        var caps = await _client.InitializeAsync();
        MultiRequestSupport = caps.MultiRequestSupport;
    }

    private async Task RestartAsync()
    {
        Restarts++;
        var sw = Stopwatch.StartNew();
        await Bounded("kill", KillAsync(), TimeSpan.FromSeconds(30));
        await Bounded("launch", LaunchAsync(), TimeSpan.FromSeconds(60));
        log.Write($"      restart #{Restarts} took {sw.ElapsedMilliseconds} ms");
    }

    private async Task Bounded(string step, Task task, TimeSpan limit)
    {
        if (await Task.WhenAny(task, Task.Delay(limit)) != task)
        {
            log.Write($"      {step} did not finish within {limit.TotalSeconds} s");
            throw new TimeoutException($"{step} hung");
        }

        await task;
    }

    private async Task KillAsync()
    {
        // No kill by pid here. MtpServerProcess.ProcessId returns 0 once the server has exited, and a crashing server
        // can exit between any check and the read. Process.GetProcessById(0) succeeds on macOS (kernel_task), and
        // Kill(entireProcessTree: true) then sends kill(0, SIGSTOP): it stops every process in the host's own
        // process group, including the host. Dispose() kills through its own Process handle instead (bounded, 5 s).
        var client = _client;
        var process = _process;
        _client = null;
        _process = null;
        // Disposal waits for the transport and the process; run it off this thread so Bounded() can time it out.
        await Task.Run(() =>
        {
            client?.Dispose();
            process?.Dispose();
        });
    }

    private void WriteActive(int id)
    {
        // Rewritten in place, never recreated: the server process keeps the file mapped.
        using var fs = new FileStream(_mutantFile, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite);
        fs.Write(BitConverter.GetBytes(id));
        fs.Flush(flushToDisk: false);
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_client is not null) await _client.ExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
        }
        catch (Exception) { }

        await KillAsync();
        File.Delete(_mutantFile);
    }
}

internal sealed class Log(string path)
{
    public void Write(string line)
    {
        Console.WriteLine(line);
        File.AppendAllText(path, line + Environment.NewLine);
    }
}
