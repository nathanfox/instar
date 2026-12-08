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
        // Real-world trial: suites that take minutes need a longer baseline limit, and a seeded random sample of the
        // covered mutants measures per-mutant cost before a full run is attempted.
        var baselineTimeout = TimeSpan.FromSeconds(int.Parse(Arg("--baseline-timeout-s", "120")));
        int? sample = args.Contains("--sample") ? int.Parse(Arg("--sample")) : null;
        var seed = int.Parse(Arg("--seed", "1"));
        // Real-world trial: run exactly these mutants (e.g. survivors chosen for an audit); the rest are Ignored.
        HashSet<int>? onlyIds = args.Contains("--ids") ? Arg("--ids").Split(',').Select(int.Parse).ToHashSet() : null;
        // Real-world trial: run only the tests that reach each mutant, from a per-test coverage pass in the warm server.
        var selectTests = args.Contains("--select-tests");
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
        var baseline = await RunProcessAsync(tests, new(extraEnv) { ["INSTAR_COVERAGE_FILE"] = coverageFile }, baselineTimeout);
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
        var selected = covered;
        if (onlyIds is not null)
        {
            selected = covered.Where(onlyIds.Contains).ToHashSet();
            log.Write($"ids: {selected.Count} of {onlyIds.Count} given mutants are covered");
        }
        if (sample is { } n && n < covered.Count)
        {
            var rng = new Random(seed);
            selected = covered.Order().OrderBy(_ => rng.Next()).Take(n).ToHashSet();
            log.Write($"sample: {selected.Count} of {covered.Count} covered mutants (seed {seed})");
        }

        var coldTimeout = TimeSpan.FromMilliseconds(Math.Max(15_000, baseline.Ms * 5));
        var summary = new JsonObject { ["sampled"] = selected.Count, ["testProject"] = name, ["baselineColdMs"] = baseline.Ms, ["covered"] = covered.Count, ["once"] = new JsonArray(once.Order().Select(i => (JsonNode)i).ToArray()) };

        foreach (var mode in modes)
        {
            var outcomes = new List<Outcome>();
            var sw = Stopwatch.StartNew();

            if (mode == "warm")
            {
                var maxId = allMutants.Count == 0 ? 0 : allMutants.Max(m => m.Id);
                await using var warm = new WarmServer(tests, extraEnv, log, baselineTimeout, maxId + 1);
                var (testCount, warmBaselineMs) = await warm.StartAsync();
                summary["warmTests"] = testCount;
                summary["warmBaselineMs"] = warmBaselineMs;
                summary["multiRequestSupport"] = warm.MultiRequestSupport;

                // Per-test coverage: test uid -> mutant ids it reached, and the time each test took alone.
                Dictionary<int, List<string>>? testsFor = null;
                Dictionary<string, double>? testMs = null;
                Dictionary<string, WarmServer.SoloRun>? testMap = null;
                if (selectTests)
                {
                    var swMap = Stopwatch.StartNew();
                    var map = await warm.MapCoverageAsync();
                    testMap = map;
                    testMs = map.ToDictionary(kv => kv.Key, kv => kv.Value.Ms);
                    testsFor = new();
                    summary["selectedByName"] = map.Values.Count(v => v.Ms >= 0 && v.Selector != v.Uid);
                    foreach (var (uid, (ids, _, _, _)) in map.Select(kv => (kv.Key, (kv.Value.Ids, kv.Value.Ms, kv.Value.Selector, kv.Value.Uid))))
                        foreach (var id in ids)
                            (testsFor.TryGetValue(id, out var l) ? l : testsFor[id] = new()).Add(uid);
                    var unmapped = selected.Count(id => !once.Contains(id) && !testsFor.ContainsKey(id));
                    summary["testMapMs"] = swMap.Elapsed.TotalMilliseconds;
                    summary["coveredWithoutTest"] = unmapped;
                    log.Write($"per-test coverage: {map.Count} tests in {swMap.Elapsed.TotalSeconds:F1} s; {testsFor.Count} mutants reached by some test; {unmapped} covered but reached by no single test (run the full suite)");
                }

                foreach (var m in mutants.Where(m => selected.Contains(m.Id)))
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
                    else if (testsFor is not null && testsFor.TryGetValue(m.Id, out var uids) && uids.All(u => testMs![u] >= 0))
                    {
                        // Solo run times include ~40 ms of request overhead each, so their sum can exceed the whole suite's
                        // time; a subset never legitimately takes longer than the full baseline.
                        var expectedMs = Math.Min(uids.Sum(u => testMs![u]), warmBaselineMs);
                        // Select by what worked in the solo run (uid, or display name for Expecto); expect every test those
                        // selectors reported then.
                        var selectors = uids.Select(u => testMap![u].Selector).Distinct().ToList();
                        var expectedCount = uids.SelectMany(u => testMap![u].Results).Distinct().Count();
                        var o = await warm.RunMutantAsync(m.Id, selectors, TimeSpan.FromMilliseconds(Math.Max(3_000, Math.Min(expectedMs * 20, expectedMs * 3 + 30_000))), expectedCount);
                        outcomes.Add(o with { Note = $"{uids.Count} tests; {o.Note}" });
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
                foreach (var m in mutants.Where(m => selected.Contains(m.Id)))
                {
                    outcomes.Add(await RunColdAsync(tests, m.Id, extraEnv, coldTimeout));
                    log.Write($"cold  #{m.Id,3} {outcomes[^1].Status,-12} {outcomes[^1].Ms,7:F0} ms  {outcomes[^1].Note}");
                }
            }

            outcomes.AddRange(mutants.Where(m => !covered.Contains(m.Id)).Select(m => new Outcome(m.Id, "NoCoverage", 0, "")));
            outcomes.AddRange(mutants.Where(m => covered.Contains(m.Id) && !selected.Contains(m.Id)).Select(m => new Outcome(m.Id, "Ignored", 0, "not in sample")));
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
internal sealed class WarmServer(string tests, Dictionary<string, string?> extraEnv, Log log, TimeSpan baselineTimeout, int hitCapacity = 0) : IAsyncDisposable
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
    private List<string> _uids = [];
    private HashSet<string> _known = []; // the baseline's test uids
    private readonly Dictionary<string, string> _names = new(); // uid -> display name, from the updates

    /// <summary>One test run alone: the mutant ids it reached, its time (-1: unusable alone), the selector that ran
    /// it (its uid, or its display name when the framework ignores uids) and the uids reported back.</summary>
    public sealed record SoloRun(string Uid, HashSet<int> Ids, double Ms, string Selector, HashSet<string> Results);

    public async Task<(int Tests, double BaselineMs)> StartAsync()
    {
        WriteActive(-1);
        await LaunchAsync();
        var (finals, ms) = await RunAsync(null, baselineTimeout);
        var states = finals.Values.ToList();
        // Only tests that ran and passed: selecting a test the full suite skips can run it (NUnit runs an [Explicit]
        // test named in the request), which changes what the suite tests.
        _uids = finals.Where(kv => kv.Value == "passed").Select(kv => kv.Key).ToList();
        _known = finals.Keys.ToHashSet();
        _expectedTests = states.Count;
        var failed = states.Count(IsFailure);
        log.Write($"warm baseline: {states.Count} tests, {failed} failed, {ms:F0} ms; multiRequestSupport={MultiRequestSupport}");
        if (failed > 0 || states.Count == 0) throw new InvalidOperationException("warm baseline did not pass");
        // 20x the baseline, as in PoC 1, but at most 3x + 30 s: a 99 s suite would otherwise wait 33 min per hang.
        _timeout = TimeSpan.FromMilliseconds(Math.Max(3_000, Math.Min(ms * 20, ms * 3 + 30_000)));
        return (states.Count, ms);
    }

    /// <summary>
    /// Runs each test on its own with no mutant active and reads the hit map after it: test uid -> the mutant ids it
    /// reached, and its time. A test that fails alone or reports no result (order-dependent) gets time -1: the mutants
    /// it reached then run the full suite, since running it alone would fail with no mutant active.
    /// </summary>
    public async Task<Dictionary<string, SoloRun>> MapCoverageAsync()
    {
        var result = new Dictionary<string, SoloRun>();
        foreach (var uid in _uids)
        {
            ClearHits();
            var selector = uid;
            Dictionary<string, string> finals; double ms;
            try { (finals, ms) = await RunAsync([uid], _timeout); }
            catch (TimeoutException)
            {
                // Real-world trial: a test that hangs when run alone in this process (FSharpLint's FunctionalTest).
                // Its mutants run the full suite; restart so the next test starts from a clean server.
                var reached = ReadHits(); // before the restart, whose baseline writes hits of its own
                log.Write($"      per-test coverage: '{uid}' timed out alone after {_timeout.TotalSeconds:F0} s; {await RecoverAsync()}; the {reached.Count} mutants it reached run the full suite");
                ClearHits();
                result[uid] = new SoloRun(uid, reached, -1, uid, []);
                if (Broken) throw new FrameworkFailureException("per-test coverage: the server could not be restarted after a timeout");
                continue;
            }
            // Real-world trial: YoloDev's Expecto adapter, behind the VSTest bridge, can't evaluate the `Id=<guid>`
            // filter the bridge makes from a GUID uid, so a uid selects nothing. Any other string becomes
            // `FullyQualifiedName=<string>`, which it supports: retry with the display name.
            if (finals.Count == 0 && _names.TryGetValue(uid, out var name))
            {
                ClearHits();
                selector = name;
                (finals, ms) = await RunAsync([name], _timeout);
            }
            var ids = ReadHits();
            if (Foreign(finals) is { } node)
                throw new FrameworkFailureException($"per-test coverage: running '{uid}' alone, with no mutant active, failed outside any test (node '{node}'). The framework can't serve a second request in this process.");
            if (!finals.TryGetValue(uid, out var st) || IsFailure(st))
            {
                log.Write($"      per-test coverage: '{uid}' gave {(st ?? "no result")} alone; mutants it reaches run the full suite");
                ms = -1;
            }
            result[uid] = new SoloRun(uid, ids, ms, selector, finals.Keys.ToHashSet());
        }

        ClearHits();
        return result;
    }

    public async Task<Outcome> RunMutantAsync(int id, IReadOnlyCollection<string>? uids = null, TimeSpan? timeout = null, int? expectedCount = null)
    {
        WriteActive(id);
        var expected = expectedCount ?? uids?.Count ?? _expectedTests;
        var limit = timeout ?? _timeout;
        try
        {
            var (finals, ms) = await RunAsync(uids, limit);
            if (Foreign(finals) is { } node)
            {
                // A failure outside the baseline's tests: either this mutant broke test loading (a kill), or the
                // framework fails every request after the first (NUnit 3.14 with NUnit3TestAdapter's MTP runner) and
                // the verdict would be a false kill. Rerun with no mutant to tell them apart.
                WriteActive(-1);
                var (check, _) = await RunAsync(uids, limit);
                WriteActive(id);
                if (Foreign(check) is { } again)
                    throw new FrameworkFailureException($"mutant {id}: with no mutant active the run still failed outside any test (node '{again}'). The framework can't serve repeated requests in this process; warm verdicts would be false kills.");
            }
            var states = finals.Values.ToList();
            var killed = states.Any(IsFailure);
            if (!killed && states.Count < expected)
                return new Outcome(id, "RuntimeError", ms, $"only {states.Count}/{expected} results");
            return new Outcome(id, killed ? "Killed" : "Survived", ms, $"{states.Count(IsFailure)} failed");
        }
        catch (TimeoutException)
        {
            return new Outcome(id, "Timeout", limit.TotalMilliseconds, "host killed; " + await RecoverAsync());
        }
        catch (FrameworkFailureException)
        {
            throw;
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
            var (finals, _) = await RunAsync(null, _timeout);
            var states = finals.Values.ToList();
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

    /// <summary>A failed node that is not one of the baseline's tests, if any.</summary>
    private string? Foreign(Dictionary<string, string> finals) =>
        finals.FirstOrDefault(kv => !_known.Contains(kv.Key) && IsFailure(kv.Value)).Key;

    /// <summary>Runs the given tests (null: all) and returns each test's final state by uid.</summary>
    private async Task<(Dictionary<string, string> Finals, double Ms)> RunAsync(IReadOnlyCollection<string>? uids, TimeSpan timeout)
    {
        var final = new Dictionary<string, string>();
        void OnUpdate(object? _, MtpTestNodeUpdateEventArgs e)
        {
            foreach (var c in e.Changes)
            {
                if (c.Uid is { } uid && c.DisplayName is { } dn) lock (_names) _names[uid] = dn;
                if (c.Uid is { } uid2 && c.ExecutionState is { } s && s is not ("in-progress" or "discovered"))
                    lock (final) final[uid2] = s;
            }
        }

        _client!.TestNodesUpdated += OnUpdate;
        var sw = Stopwatch.StartNew();
        try
        {
            // On the thread pool, so a request that blocks before returning its task can't evade the timeout.
            var client = _client;
            var run = uids is null ? Task.Run(() => client.RunTestsAsync()) : Task.Run(() => client.RunTestsAsync(uids));
            if (await Task.WhenAny(run, Task.Delay(timeout)) != run) throw new TimeoutException();
            await run;
            lock (final) return (new Dictionary<string, string>(final), sw.Elapsed.TotalMilliseconds);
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
        // Rewritten in place, never recreated: the server process keeps the file mapped. The file is 4 bytes of active
        // id followed by the hit map (one byte per mutant id), sized before the server starts.
        using var fs = new FileStream(_mutantFile, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite);
        if (fs.Length < 4 + hitCapacity) fs.SetLength(4 + hitCapacity);
        fs.Write(BitConverter.GetBytes(id));
        fs.Flush(flushToDisk: false);
    }

    private void ClearHits()
    {
        if (hitCapacity == 0) return;
        using var fs = new FileStream(_mutantFile, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
        fs.Position = 4;
        fs.Write(new byte[hitCapacity]);
        fs.Flush(flushToDisk: false);
    }

    private HashSet<int> ReadHits()
    {
        var ids = new HashSet<int>();
        if (hitCapacity == 0) return ids;
        using var fs = new FileStream(_mutantFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var buffer = new byte[hitCapacity];
        fs.Position = 4;
        fs.ReadExactly(buffer);
        for (var i = 0; i < buffer.Length; i++) if (buffer[i] != 0) ids.Add(i);
        return ids;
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

/// <summary>The test framework failed outside any test with no mutant active: warm verdicts can't be trusted.</summary>
sealed class FrameworkFailureException(string message) : Exception(message);
