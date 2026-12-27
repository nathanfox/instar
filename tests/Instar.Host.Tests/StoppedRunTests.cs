using System.Diagnostics;

namespace Instar.Host.Tests;

/// <summary>
/// M2 T7 (decision D9): a run that stops early keeps its verdicts and reports the rest as not run, and what a test that
/// was cut off leaves behind doesn't reach later runs. The test application is tests/Instar.Host.Subject, which no other
/// class may run meanwhile.
/// </summary>
[Collection("subject")]
public sealed class StoppedRunTests : IDisposable
{
    private const int Killed = 1, Survivor = 2, CrashLeavesFile = 3, CrashChangesFile = 4, OnceCrashLeavesFile = 5, Hang = 6,
        OnceCrashChangesFile = 7;

    private readonly string _folder = Directory.CreateTempSubdirectory("instar-stopped-").FullName;
    private readonly List<string> _log = [];
    private readonly Stopwatch _since = Stopwatch.StartNew();

    public StoppedRunTests()
    {
        Directory.CreateDirectory(Sources);
        File.WriteAllText(Path.Combine(Sources, "settings.json"), "fine");
    }

    private string Sources => Path.Combine(_folder, "sources");

    private static string Subject =>
        Path.Combine(AppContext.BaseDirectory.Replace("Instar.Host.Tests", "Instar.Host.Subject"), "Instar.Host.Subject.dll");

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, true);
        }
        catch (IOException)
        {
            // Windows: a file a stopped process still holds.
        }
    }

    private Task<ProjectResult> Run(int[] mutants, CancellationToken cancel, Action<string>? onLog = null,
        ProjectProgress? progress = null, int seed = 0, CancellationToken outOfTime = default, params int[] first) =>
        ProjectRunner.RunAsync(Subject, mutants, 8, Path.Combine(_folder, "work"), new HostOptions
        {
            Progress = progress,
            Seed = seed,
            OutOfTime = outOfTime,
            First = first.ToHashSet(),
            SourceRoot = Sources,
            OutputFolder = Path.Combine(_folder, "work"),
            Environment = new Dictionary<string, string?> { ["INSTAR_SUBJECT_SOURCES"] = Sources },
            Log = line =>
            {
                // When, for a failure's message: where a slow stop spent its time.
                lock (_log) _log.Add($"[{_since.Elapsed.TotalSeconds:F2} s] {line}");
                onLog?.Invoke(line);
            },
        }, null, cancel);

    /// <summary>The seed that has these mutants, all of one kind, run in this order.</summary>
    private static int SeedFor(params int[] order) =>
        Enumerable.Range(0, 10_000).First(seed => CalibrationOrder.Of(order.Select(id =>
            new PlannedMutant(id, CostClass.WarmWide, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5))).ToList(), seed).SequenceEqual(order));

    /// <summary>The run ended within <paramref name="limit" /> of the stop, or the failure says where its time went.</summary>
    private void StoppedWithin(Stopwatch since, TimeSpan limit) =>
        Assert.True(since.Elapsed <= limit,
            $"{since.Elapsed} after the stop, at {_since.Elapsed.TotalSeconds:F2} s; {MachineLoad.Describe()}\n{Log}");

    private string Log
    {
        get
        {
            lock (_log) return string.Join('\n', _log);
        }
    }

    [Fact]
    public async Task Several_servers_map_the_tests_as_one_does()
    {
        async Task<ProjectResult> Mapped(int servers) => await ProjectRunner.RunAsync(Subject, [Killed, Survivor, Hang], 8,
            Path.Combine(_folder, $"work-{servers}"), new HostOptions
            {
                // Without the sources' folder the tests write no files, so they can run side by side.
                Parallel = 3,
                TestMap = TestMap.PerTest,
                MapServers = servers,
                // So no server has mapped every test before the others begin.
                Environment = new Dictionary<string, string?> { ["INSTAR_SUBJECT_SLOW_MS"] = "300" },
                Log = line =>
                {
                    lock (_log) _log.Add(line);
                },
            }, [Killed, Survivor], TestContext.Current.CancellationToken);

        static string[] Map(ProjectResult r) =>
            r.TestsReaching.OrderBy(t => t.Key).Select(t => $"{t.Key}: {string.Join(", ", t.Value)}").ToArray();

        var one = await Mapped(1);
        var three = await Mapped(3);
        Assert.Equal(3, one.TestsReaching.Count); // each mutant is reached by one test
        Assert.Equal(Map(one), Map(three));
        Assert.Equal(Verdicts(one), Verdicts(three));
        Assert.Equal(MutantStatus.Survived, Verdicts(three)[Survivor]);
        Assert.Contains("warm servers shared the per-test coverage", Log);
        Assert.Equal(1, one.WarmServers);
        // They go on to the mutants.
        Assert.InRange(three.WarmServers, 2, 3);
    }

    private static Dictionary<int, MutantStatus> Verdicts(ProjectResult r) => r.Outcomes.ToDictionary(o => o.Id, o => o.Status);

    [Fact]
    public async Task An_interrupted_run_keeps_its_verdicts_and_the_rest_are_not_run()
    {
        using var interrupt = new CancellationTokenSource();
        var since = Stopwatch.StartNew();
        // The hang follows the survivor: it's running when the interrupt comes.
        var result = await Run([Killed, Survivor, Hang, CrashLeavesFile], interrupt.Token, line =>
        {
            if (!line.Contains($"#{Survivor} Survived", StringComparison.Ordinal)) return;
            since.Restart();
            interrupt.CancelAfter(TimeSpan.FromMilliseconds(500));
        }, seed: SeedFor(Killed, Survivor, Hang, CrashLeavesFile));

        StoppedWithin(since, TimeSpan.FromSeconds(10));
        Assert.Equal(new Dictionary<int, MutantStatus>
        {
            [Killed] = MutantStatus.Killed,
            [Survivor] = MutantStatus.Survived,
            [Hang] = MutantStatus.Pending,
            [CrashLeavesFile] = MutantStatus.Pending,
        }, Verdicts(result));
        Assert.Equal("not run: interrupted", result.Outcomes.Single(o => o.Id == Hang).Note);
        Assert.Equal("interrupted", result.Incomplete);
        Assert.False(result.Failed);
        Assert.True(result.CoverageKnown);
        Assert.Contains(Hang, result.Covered);
        // The tests of this class run one after another, and no other class runs the subject.
        Assert.Empty(Process.GetProcessesByName("Instar.Host.Subject"));
    }

    [Fact]
    public async Task At_the_budget_s_end_the_mutant_running_counts_as_not_run_and_the_verdicts_so_far_stand()
    {
        using var budget = new CancellationTokenSource();
        var verdicts = 0;
        var since = Stopwatch.StartNew();
        var result = await Run([Killed, Survivor, Hang], TestContext.Current.CancellationToken, line =>
        {
            // Once, when the last of the two before the hang has its verdict: which of them is dearer depends on the machine.
            if (!line.Contains($"#{Killed} Killed", StringComparison.Ordinal) &&
                !line.Contains($"#{Survivor} Survived", StringComparison.Ordinal)) return;
            if (++verdicts < 2) return;
            since.Restart();
            budget.CancelAfter(TimeSpan.FromMilliseconds(500));
        }, outOfTime: budget.Token, first: [Killed, Survivor]);

        StoppedWithin(since, TimeSpan.FromSeconds(10));
        Assert.Equal("not run: budget reached", result.Outcomes.Single(o => o.Id == Hang).Note);
        Assert.Equal([MutantStatus.Killed, MutantStatus.Survived, MutantStatus.Pending],
            new[] { Killed, Survivor, Hang }.Select(id => Verdicts(result)[id]));
        Assert.Equal("budget reached", result.Incomplete);
        Assert.False(result.Failed);
        Assert.Empty(Process.GetProcessesByName("Instar.Host.Subject"));
    }

    [Fact]
    public async Task A_budget_used_up_before_the_tests_still_gets_their_coverage()
    {
        using var budget = new CancellationTokenSource();
        await budget.CancelAsync();
        // 0 is a mutant no test reaches.
        var result = await Run([0, Killed, Survivor], TestContext.Current.CancellationToken, outOfTime: budget.Token);
        Assert.True(result.CoverageKnown);
        Assert.Equal([Killed, Survivor], result.Covered.Order());
        Assert.Equal([MutantStatus.NoCoverage, MutantStatus.Pending, MutantStatus.Pending],
            result.Outcomes.OrderBy(o => o.Id).Select(o => o.Status));
    }

    [Fact]
    public async Task With_time_enough_a_budget_changes_no_verdict_and_changed_code_goes_first()
    {
        using var budget = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        var result = await Run([Killed, Survivor, OnceCrashLeavesFile], TestContext.Current.CancellationToken,
            outOfTime: budget.Token, first: [OnceCrashLeavesFile]);
        Assert.Null(result.Incomplete);
        Assert.Equal([MutantStatus.Killed, MutantStatus.Survived, MutantStatus.RuntimeError],
            new[] { Killed, Survivor, OnceCrashLeavesFile }.Select(id => Verdicts(result)[id]));
        // Though it needs a process of its own, which costs more.
        Assert.True(Log.IndexOf($"#{OnceCrashLeavesFile} RuntimeError", StringComparison.Ordinal) <
                    Log.IndexOf($"#{Killed} Killed", StringComparison.Ordinal), Log);
    }

    [Fact]
    public async Task A_budget_s_end_doesn_t_excuse_a_project_whose_tests_fail()
    {
        using var budget = new CancellationTokenSource();
        await budget.CancelAsync();
        // Broken from the start: the coverage run fails, budget or not.
        await File.WriteAllTextAsync(Path.Combine(Sources, "settings.json"), "broken", TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<BaselineFailedException>(() =>
            Run([Killed], TestContext.Current.CancellationToken, outOfTime: budget.Token));
    }

    [Fact]
    public async Task A_project_tells_its_mutants_costs_and_how_far_it_is()
    {
        var progress = new ProjectProgress();
        Assert.Null(progress.Snapshot().PlannedAt);
        ProjectSnapshot? atHang = null;
        using var interrupt = new CancellationTokenSource();
        var watching = Task.Run(async () =>
        {
            while (progress.Snapshot() is var s && !(s.Running.TryGetValue(Hang, out var ran) && ran.TotalSeconds > 0.3))
                await Task.Delay(20, TestContext.Current.CancellationToken);
            atHang = progress.Snapshot();
            await interrupt.CancelAsync();
        }, TestContext.Current.CancellationToken);

        await Run([Killed, Survivor, Hang, OnceCrashLeavesFile], interrupt.Token, null, progress,
            SeedFor(Killed, Survivor, Hang));
        await watching.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

        Assert.NotNull(atHang);
        Assert.NotNull(atHang.PlannedAt);
        Assert.Equal([Killed, Survivor, Hang, OnceCrashLeavesFile], atHang.Mutants.Select(m => m.Id));
        Assert.Equal(CostClass.Fresh, atHang.Mutants.Single(m => m.Id == OnceCrashLeavesFile).Class);
        Assert.All(atHang.Mutants, m => Assert.True(m.Expected > TimeSpan.Zero && m.Incident >= TimeSpan.FromSeconds(3), $"{m}"));
        Assert.Equal([Hang], atHang.Running.Keys);
        Assert.DoesNotContain(Hang, atHang.Finished.Keys);
        Assert.InRange(atHang.Running[Hang].TotalSeconds, 0.2, 10);
    }

    [Fact]
    public async Task A_run_interrupted_before_its_coverage_is_known_reports_every_mutant_as_not_run()
    {
        using var interrupt = new CancellationTokenSource();
        await interrupt.CancelAsync();
        var result = await Run([Killed, Survivor], interrupt.Token);
        Assert.All(result.Outcomes, o => Assert.Equal(MutantStatus.Pending, o.Status));
        Assert.Equal(2, result.Outcomes.Count);
        Assert.False(result.CoverageKnown);
        Assert.Empty(result.Covered);
    }

    [Fact]
    public async Task A_file_left_by_a_crashed_test_is_moved_aside_and_later_verdicts_stand()
    {
        var result = await Run([CrashLeavesFile, Killed, Survivor], TestContext.Current.CancellationToken);
        Assert.Equal(new Dictionary<int, MutantStatus>
        {
            [CrashLeavesFile] = MutantStatus.RuntimeError,
            [Killed] = MutantStatus.Killed,
            [Survivor] = MutantStatus.Survived,
        }, Verdicts(result));
        Assert.Null(result.Incomplete);
        Assert.Contains("pass without broken.json", Log);
        Assert.False(File.Exists(Path.Combine(Sources, "config", "broken.json")));
        Assert.Contains(Directory.GetFiles(Path.Combine(_folder, "work"), "broken.json", SearchOption.AllDirectories),
            f => f.Contains("left-by-tests", StringComparison.Ordinal));
    }

    [Fact]
    public async Task So_is_one_left_by_a_fresh_process()
    {
        var result = await Run([OnceCrashLeavesFile, Killed, Survivor], TestContext.Current.CancellationToken);
        Assert.Equal(new Dictionary<int, MutantStatus>
        {
            [OnceCrashLeavesFile] = MutantStatus.RuntimeError,
            [Killed] = MutantStatus.Killed,
            [Survivor] = MutantStatus.Survived,
        }, Verdicts(result));
        Assert.Equal(RunMode.Fresh, result.Outcomes[0].Mode);
        Assert.False(File.Exists(Path.Combine(Sources, "config", "broken.json")));
        Assert.Contains("pass without broken.json", Log);
    }

    [Theory]
    [InlineData(CrashChangesFile, Killed, Survivor)]
    [InlineData(OnceCrashChangesFile, OnceCrashLeavesFile, OnceCrashLeavesFile)] // fresh processes, which run no baseline
    public async Task A_file_changed_by_a_crashed_test_stops_the_project_rather_than_kill_every_later_mutant(int crash,
        int next, int last)
    {
        var result = await Run(new[] { crash, next, last }.Distinct().ToArray(), TestContext.Current.CancellationToken);
        Assert.Equal(MutantStatus.RuntimeError, result.Outcomes[0].Status);
        Assert.All(result.Outcomes.Skip(1), o => Assert.Equal(MutantStatus.Pending, o.Status));
        Assert.True(result.Failed);
        Assert.Contains($"mutant #{crash}", result.Incomplete);
        Assert.Contains("settings.json", result.Incomplete);
        // The user's own file isn't touched.
        Assert.Equal("broken", File.ReadAllText(Path.Combine(Sources, "settings.json")));
    }

    [Fact]
    public void Only_files_added_since_are_moved_and_the_folders_they_leave_empty_go_too()
    {
        var tests = Directory.CreateDirectory(Path.Combine(Sources, "out", "bin", "Tests")).FullName;
        File.WriteAllText(Path.Combine(Sources, "user.txt"), "mine");
        Directory.CreateDirectory(Path.Combine(Sources, "kept"));
        var left = new Leftovers(tests, Sources, Path.Combine(Sources, "out"), Path.Combine(_folder, "aside"), _log.Add);
        var start = DateTime.UtcNow;

        foreach (var file in new[] { "a/b/new.txt", "kept/.hidden", "obj/x.txt", ".git/y", "out/z.txt", "out/bin/Tests/log.txt" })
        {
            var path = Path.Combine(Sources, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, file);
        }

        File.WriteAllText(Path.Combine(Sources, "user.txt"), "changed");
        Assert.Equal(["a/b/new.txt", "kept/.hidden"], left.AmongSources(start));
        Assert.Equal([Path.Combine(Sources, "user.txt")], left.Changed());
        Assert.Empty(left.Since(start.AddMinutes(1)));

        Assert.Equal(["new.txt", ".hidden", "log.txt"], left.MoveAside(start).Select(f => Path.GetFileName(f)));
        Assert.False(Directory.Exists(Path.Combine(Sources, "a")));
        Assert.True(Directory.Exists(Path.Combine(Sources, "kept")));
        Assert.True(File.Exists(Path.Combine(Sources, "obj", "x.txt")));
        Assert.Equal("changed", File.ReadAllText(Path.Combine(Sources, "user.txt")));
        Assert.Equal("a/b/new.txt", File.ReadAllText(Path.Combine(_folder, "aside", "1", "sources", "a", "b", "new.txt")));
        Assert.True(File.Exists(Path.Combine(_folder, "aside", "1", "tests", "log.txt")));
        Assert.Empty(left.MoveAside(start));
    }

    [Fact]
    public void A_test_project_learns_that_another_moved_files_aside_since_its_run_began()
    {
        // Two test projects watching the same sources (M2's closing review): one's check can move what the other's run left.
        var moved = new MovedAside();
        Leftovers Project(string name) => new(Directory.CreateDirectory(Path.Combine(_folder, name)).FullName, Sources, null,
            Path.Combine(_folder, $"aside-{name}"), _log.Add, moved);
        var (first, second) = (Project("first"), Project("second"));
        var start = DateTime.UtcNow;
        File.WriteAllText(Path.Combine(Sources, "settings.json"), "changed before");
        File.WriteAllText(Path.Combine(Sources, "left.json"), "left by the first project's tests");
        Assert.False(first.MovedByOthersSince(start));

        Assert.Single(second.MoveAside(start));
        Assert.True(first.MovedByOthersSince(start));
        Assert.False(second.MovedByOthersSince(start));
        Assert.False(first.MovedByOthersSince(DateTime.UtcNow.AddSeconds(1)));
        // And a file changed before a mutant's run began isn't that run's doing.
        Assert.Single(first.Changed());
        Assert.False(first.ChangedSince(DateTime.UtcNow.AddSeconds(5)));
    }

    [Fact]
    public void Files_the_tests_pass_with_are_left_be_and_so_are_later_ones_like_them()
    {
        var tests = Directory.CreateDirectory(Path.Combine(_folder, "tests")).FullName;
        var left = new Leftovers(tests, Sources, null, Path.Combine(_folder, "aside"), _log.Add);
        var start = DateTime.UtcNow;
        void Write(string file)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(Sources, file))!);
            File.WriteAllText(Path.Combine(Sources, file), file);
        }

        Write("logs/1/run.log");
        Write("settings.json");
        Assert.Single(left.Since(start));
        Assert.Single(left.Changed());
        left.Accept();
        Write("logs/2/run-2.log"); // a new name each run
        Assert.Empty(left.Since(start));
        Assert.Empty(left.Changed());
        Write("config.json");
        Assert.Equal(["config.json"], left.AmongSources(start));
        // One they write each time is no longer watched, but not from the first time.
        foreach (var again in new[] { "second", "third" })
        {
            File.WriteAllText(Path.Combine(Sources, "settings.json"), again);
            Assert.Single(left.Changed());
            Assert.True(left.ChangedSince(start));
            left.Accept();
        }

        File.WriteAllText(Path.Combine(Sources, "settings.json"), "the fourth");
        Assert.Empty(left.Changed());
    }

    private static MutantOutcome Outcome(int id, MutantStatus status) => new(id, status, TimeSpan.Zero, RunMode.Warm, "");

    [Fact]
    public void Mutants_detected_while_the_tests_failed_anyway_are_withdrawn()
    {
        var at = DateTime.UtcNow;
        DateTime After(int seconds) => at.AddSeconds(seconds);
        var log = new VerdictLog();
        log.Record(Outcome(1, MutantStatus.Killed), After(0), After(5)); // before
        log.Record(Outcome(2, MutantStatus.RuntimeError), After(10), After(12)); // the cause
        log.Record(Outcome(3, MutantStatus.Killed), After(8), After(11)); // beside it
        log.Record(Outcome(4, MutantStatus.Survived), After(11), After(13)); // passed all the same

        Assert.Equal([3], log.Disturbed(2, After(10), After(20)));
        Assert.Equal([true, true, false, true], new[] { 1, 2, 3, 4 }.Select(id => log[id] is not null));

        // One that was running then, and ends later.
        Assert.False(log.Record(Outcome(5, MutantStatus.Killed), After(19), After(21)));
        Assert.True(log.Record(Outcome(5, MutantStatus.Killed), After(21), After(22)));
        Assert.True(log.Record(Outcome(6, MutantStatus.Survived), After(19), After(21)));

        // A kill that was checked stands, whenever it was.
        var kill = Outcome(7, MutantStatus.Killed) with { Checked = TimeSpan.FromMilliseconds(3) };
        Assert.True(log.Record(kill, After(19), After(21)));
        Assert.Equal([5], log.Disturbed(2, After(19), After(30))); // not 7
    }

    [Fact]
    public void Mutants_detected_just_before_an_interrupt_are_withdrawn()
    {
        // A terminal's Ctrl+C fails the tests themselves, perhaps before Instar has seen it.
        var at = DateTime.UtcNow;
        var log = new VerdictLog();
        log.Record(Outcome(1, MutantStatus.Killed), at.AddSeconds(-2), at.AddSeconds(-1));
        log.Record(Outcome(2, MutantStatus.Killed), at.AddSeconds(-2), at.AddMilliseconds(-50));
        log.Record(Outcome(3, MutantStatus.Survived), at.AddSeconds(-2), at.AddMilliseconds(-50));
        Assert.NotNull(log[2]);
        log.Interrupted = at;
        Assert.NotNull(log[1]);
        Assert.Null(log[2]);
        Assert.NotNull(log[3]);
    }
}
