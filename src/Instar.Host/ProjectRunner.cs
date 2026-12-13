using System.Diagnostics;
using System.Reflection;

namespace Instar.Host;

/// <summary>A test project's run.</summary>
/// <param name="TestAssembly">The test application's path.</param>
/// <param name="Tests">How many tests the warm baseline ran (0 when no mutant was run here).</param>
/// <param name="ColdBaseline">The coverage run's time: all tests, in an ordinary process.</param>
/// <param name="Covered">The mutant ids any test reached.</param>
/// <param name="OncePerProcess">Covered ids reached from code that runs once per process: they run cold.</param>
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
}

/// <summary>Runs one test project's mutants (PoC 1's host, with the real-world trial's changes).</summary>
public static class ProjectRunner
{
    /// <summary>How much of a failed baseline's output the log keeps: a stack trace per failing test adds up.</summary>
    private const int LoggedOutputLines = 200;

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
    /// </summary>
    /// <exception cref="BaselineFailedException">A test failed with no mutant active.</exception>
    /// <exception cref="FrameworkFailureException">The framework can't run warm, or failed outside any test.</exception>
    public static async Task<ProjectResult> RunAsync(string testAssembly, IReadOnlyCollection<int> mutants,
        int hitCapacity, string workDirectory, HostOptions options, IReadOnlyCollection<int>? toRun = null)
    {
        if (WarmRefusal(testAssembly) is { } refusal) throw new FrameworkFailureException(refusal);
        var name = Path.GetFileNameWithoutExtension(testAssembly);
        Directory.CreateDirectory(workDirectory);

        // 1. Coverage.
        var coverageFile = Path.Combine(workDirectory, $"{name}.coverage.txt");
        File.Delete(coverageFile); // a file left by an earlier run must not pass for this run's coverage
        var baseline = await TestProcess.RunAsync(testAssembly,
            new Dictionary<string, string?>(options.Environment) { ["INSTAR_COVERAGE_FILE"] = coverageFile },
            options.BaselineTimeout);
        options.Log($"{name}: coverage run: exit {baseline.ExitCode}, {baseline.Duration.TotalMilliseconds:F0} ms");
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
        var covered = lines.Where(l => l.StartsWith("hit ", StringComparison.Ordinal)).Select(l => int.Parse(l[4..])).ToHashSet();
        var once = lines.Where(l => l.StartsWith("once ", StringComparison.Ordinal)).Select(l => int.Parse(l[5..])).ToHashSet();
        var wanted = mutants.ToHashSet();
        var running = toRun is null ? wanted : toRun.Where(wanted.Contains).ToHashSet();
        covered.IntersectWith(wanted);
        once.IntersectWith(covered);
        options.Log($"{name}: {covered.Count} of {wanted.Count} mutants covered, {once.Count} from once-per-process code");

        var outcomes = mutants.Where(id => running.Contains(id) && !covered.Contains(id))
            .Select(id => new MutantOutcome(id, MutantStatus.NoCoverage, TimeSpan.Zero, RunMode.None, "no test reaches it"))
            .ToList();
        var testsReaching = new Dictionary<int, IReadOnlyList<string>>();
        var planned = once.ToDictionary(id => id, _ => CostClass.Fresh);
        var toTest = mutants.Where(id => running.Contains(id) && covered.Contains(id)).ToList();
        // Nothing to run here (no mutant covered, or none of a sample's): no warm process, so the other covered
        // mutants' classes stay unknown.
        if (toTest.Count == 0)
            return new ProjectResult(testAssembly, 0, baseline.Duration, covered, once, testsReaching, outcomes, 0)
            { Planned = planned };

        var coldLimit = TimeSpan.FromMilliseconds(Math.Max(15_000, baseline.Duration.TotalMilliseconds * 5));

        async Task<MutantOutcome> Cold(int id, string why)
        {
            var r = await TestProcess.RunAsync(testAssembly,
                new Dictionary<string, string?>(options.Environment) { ["INSTAR_ACTIVE"] = id.ToString() }, coldLimit);
            return new MutantOutcome(id, TestProcess.StatusOf(r), r.Duration, RunMode.Cold,
                r.TimedOut ? $"{why}; stopped at the time limit"
                : r.ExitCode == 1 ? $"{why}; exit 1 (tests failed under the framework's own runner, or an unhandled failure)"
                : $"{why}; exit {r.ExitCode}")
            { Limit = coldLimit };
        }

        // 2. The warm process.
        using var control = new ControlFile(Path.Combine(workDirectory, $"{name}.control"), hitCapacity);
        await using var warm = new WarmServer(testAssembly, control, options);
        var tests = await warm.StartAsync();
        Dictionary<string, WarmServer.SoloRun>? map = null;
        Dictionary<int, List<string>>? uidsReaching = null;
        var watch = Stopwatch.StartNew();
        if (options.SelectTests)
        {
            map = await warm.MapCoverageAsync();
            uidsReaching = new Dictionary<int, List<string>>();
            foreach (var run in map.Values)
                foreach (var id in run.Ids.Where(covered.Contains))
                    (uidsReaching.TryGetValue(id, out var l) ? l : uidsReaching[id] = []).Add(run.Uid);
            foreach (var (id, uids) in uidsReaching)
                testsReaching[id] = uids.Select(u => warm.Names.GetValueOrDefault(u, u)).Order(StringComparer.Ordinal).ToList();
            options.Log($"{name}: per-test coverage of {map.Count} tests in {watch.Elapsed.TotalSeconds:F1} s");
        }

        var testMap = options.SelectTests ? watch.Elapsed : TimeSpan.Zero;

        // The tests that reach a mutant, when they can be run alone: null means the whole suite.
        List<string>? Selection(int id) =>
            uidsReaching is not null && uidsReaching.TryGetValue(id, out var uids) &&
            uids.All(u => map![u].Duration is not null)
                ? uids
                : null;

        foreach (var id in covered.Where(id => !once.Contains(id)))
            planned[id] = Selection(id) is { } s ? ClassOf(s.Count, tests) : CostClass.WarmWide;

        if (options.SamplePerClass is { } perClass)
        {
            toTest = SamplePerClass(toTest, planned, perClass, options.Seed);
            options.Log($"{name}: sampling at most {perClass} mutants per cost class: {toTest.Count} to run");
        }

        // 3. The mutants.
        async Task<MutantOutcome> Warm(int id)
        {
            (MutantOutcome Outcome, bool Executed) run;
            var selected = false;
            if (Selection(id) is { } uids)
            {
                // Solo times include request overhead, so their sum can exceed the whole suite's: a subset never
                // legitimately takes longer than the full baseline.
                var expected = TimeSpan.FromTicks(Math.Min(uids.Sum(u => map![u].Duration!.Value.Ticks), warm.Baseline.Ticks));
                // Select by what worked in the solo run (uid, or display name for Expecto); expect every test those
                // selectors reported then.
                var selectors = uids.Select(u => map![u].Selector).Distinct().ToList();
                var expectedCount = uids.SelectMany(u => map![u].Results).Distinct().Count();
                run = await warm.RunMutantAsync(id, selectors, options.LimitFor(expected), expectedCount);
                run.Outcome = run.Outcome with { Selected = uids.Count, Expected = expected };
                selected = true;
            }
            else
            {
                run = await warm.RunMutantAsync(id);
            }

            if (run.Executed) return run.Outcome;
            // A timeout or crash whose recovery failed: the warm process is gone, so the retry runs cold.
            if (warm.Broken) return await Cold(id, "fresh process: the warm process couldn't restart");

            // Its site never ran while it was active, so the verdict says nothing about it (M0's closing review: a bad
            // control file, or tests that don't reach it this time). The full suite gets one more try.
            if (selected)
            {
                var full = await warm.RunMutantAsync(id);
                if (full.Executed)
                    return full.Outcome with { Note = $"full suite, as the tests that reach it didn't run it: {full.Outcome.Note}" };
                if (warm.Broken) return await Cold(id, "fresh process: the warm process couldn't restart");
                run = full;
            }

            // A hang or crash before the site ran may still be the mutant's doing (in a child process, say, whose hits
            // the warm hit map doesn't see): a fresh process, judged as once-per-process mutants are, decides it.
            if (run.Outcome.Status is MutantStatus.Timeout or MutantStatus.RuntimeError)
                return await Cold(id, "fresh process: the warm run stopped before its site ran");

            return new MutantOutcome(id, MutantStatus.Ignored, run.Outcome.Duration, RunMode.Warm,
                selected
                    ? "its site never ran while it was active, with its tests or the full suite, so no verdict"
                    : "its site never ran while it was active, so no verdict");
        }

        foreach (var id in toTest)
        {
            var each = Stopwatch.StartNew();
            var outcome =
                once.Contains(id) ? await Cold(id, "fresh process: reached from once-per-process code")
                : warm.Broken ? await Cold(id, "fresh process: the warm process couldn't restart")
                : await Warm(id);
            outcome = outcome with { Elapsed = each.Elapsed };
            outcomes.Add(outcome);
            options.Log($"  #{id} {outcome.Status} {outcome.Duration.TotalMilliseconds:F0} ms ({outcome.Mode}): {outcome.Note}");
        }

        return new ProjectResult(testAssembly, tests, baseline.Duration, covered, once, testsReaching, outcomes,
            warm.Restarts)
        {
            WarmStart = warm.StartTime,
            WarmBaseline = warm.Baseline,
            TestMap = testMap,
            Planned = planned,
        };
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
    /// The cost class of a warm mutant that runs <paramref name="selected" /> of the suite's
    /// <paramref name="suite" /> tests: half or more is a wide selection.
    /// </summary>
    internal static CostClass ClassOf(int selected, int suite) =>
        selected * 2 >= suite ? CostClass.WarmWide : CostClass.Warm;
}
