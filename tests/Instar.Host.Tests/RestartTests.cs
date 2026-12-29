namespace Instar.Host.Tests;

/// <summary>
/// M2 decision D14: a restarted warm process runs the stopped mutant's own tests, not the whole suite, and every kill is
/// checked, so nothing an earlier mutant left passes for a later one's doing. The test application is
/// tests/Instar.Host.Subject.
/// </summary>
[Collection("subject")]
public sealed class RestartTests : IDisposable
{
    private const int Killed = 1, Survivor = 2, Hang = 6, FillsCache = 8, SurvivorUsingKept = 9, FillsLazy = 10,
        HangLeavesElsewhere = 11, SurvivorReadingElsewhere = 12, KilledBesideAnother = 13, KilledThenEnds = 14, SurvivorSlowFirst = 15,
        OnceSurvivor = 16;

    private readonly string _folder = Directory.CreateTempSubdirectory("instar-restart-").FullName;
    private readonly List<string> _log = [];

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

    private string Log
    {
        get
        {
            lock (_log) return string.Join('\n', _log);
        }
    }

    private HostOptions Options(params (string Name, string Value)[] environment) => new()
    {
        // With the map, a restarted process runs only the tests that reach the stopped mutant.
        TestMap = TestMap.PerTest,
        InstanceLazy = new HashSet<int> { FillsLazy },
        OutputFolder = Path.Combine(_folder, "work"),
        Environment = environment.ToDictionary(e => $"INSTAR_SUBJECT_{e.Name}", e => (string?)e.Value),
        Log = line =>
        {
            lock (_log) _log.Add(line);
        },
    };

    /// <summary>Runs the mutants, in this order if they're all of one kind.</summary>
    private Task<ProjectResult> Run(int[] mutants, HostOptions options) =>
        ProjectRunner.RunAsync(Subject, mutants, 32, Path.Combine(_folder, "work"), options with
        {
            Seed = Enumerable.Range(0, 10_000).First(seed => CalibrationOrder.Of(mutants.Select(id =>
                new PlannedMutant(id, CostClass.Warm, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5))).ToList(), seed).SequenceEqual(mutants)),
        }, null, TestContext.Current.CancellationToken);

    /// <summary>A warm server by itself, its baseline done.</summary>
    private async Task WithServer(HostOptions options, Func<WarmServer, Task> use)
    {
        using var control = new ControlFile(Path.Combine(_folder, "server.control"), 32);
        await using var server = new WarmServer(Subject, control, options, new FirstFailure(Subject, options),
            TestContext.Current.CancellationToken);
        await server.StartAsync(TestContext.Current.CancellationToken);
        await use(server);
    }

    /// <summary>The test with this name, as a mutant's selection.</summary>
    private static WarmServer.Tests Only(WarmServer server, string name)
    {
        var uid = server.Names.Single(n => n.Value.EndsWith($".{name}", StringComparison.Ordinal)).Key;
        return new WarmServer.Tests([uid], [uid], 1, TimeSpan.FromMilliseconds(10), server.LongestSilence([uid]));
    }

    private static MutantOutcome Of(ProjectResult r, int id) => r.Outcomes.Single(o => o.Id == id);

    [Theory]
    [InlineData(FillsCache)]
    [InlineData(FillsLazy)]
    public Task What_a_mutant_leaves_in_a_restarted_process_kills_no_other(int fills) => WithServer(Options(), async server =>
    {
        var keeps = Only(server, "Uses_what_was_kept");
        Assert.Equal(MutantStatus.Timeout, (await server.RunMutantAsync(Hang, Only(server, "Waits"), _ => null)).Outcome.Status);
        // The restarted process has kept nothing yet, so this mutant decides what it keeps.
        var kill = await server.RunMutantAsync(fills, keeps, _ => null);
        Assert.Equal((MutantStatus.Killed, true), (kill.Outcome.Status, kill.Executed));
        Assert.Contains("with no mutant active", kill.Doubt);
        // Restarted since, with its own test run: the next one to use what's kept finds it right.
        var next = await server.RunMutantAsync(SurvivorUsingKept, keeps, _ => null);
        Assert.Equal((MutantStatus.Survived, true), (next.Outcome.Status, next.Executed));
        Assert.Equal(2, server.Restarts);
        Assert.False(server.Suspect);
    });

    [Fact]
    public async Task Whatever_the_order_mutants_of_kept_values_get_their_own_verdicts()
    {
        var result = await Run([Hang, FillsCache, FillsLazy, SurvivorUsingKept, Killed], Options());
        Assert.Equal([MutantStatus.Timeout, MutantStatus.Killed, MutantStatus.Killed, MutantStatus.Survived, MutantStatus.Killed],
            new[] { Hang, FillsCache, FillsLazy, SurvivorUsingKept, Killed }.Select(id => Of(result, id).Status));
        // It left nothing: its own test passes again without it.
        Assert.Equal(RunMode.Warm, Of(result, Killed).Mode);
        Assert.NotNull(Of(result, Killed).Checked);
        Assert.Null(result.Incomplete);
    }

    [Fact]
    public async Task What_a_stopped_test_leaves_elsewhere_kills_no_other()
    {
        var left = Path.Combine(_folder, "elsewhere.txt");
        var result = await Run([HangLeavesElsewhere, SurvivorReadingElsewhere], Options(("ELSEWHERE", left)));
        // Nothing Instar can put right: no verdict rather than a false kill, nor for what was detected since the tests last
        // passed, as nobody knows when they began to fail.
        Assert.All(result.Outcomes, o => Assert.Equal(MutantStatus.Pending, o.Status));
        Assert.True(result.Failed);
        Assert.Contains($"#{HangLeavesElsewhere}", result.Incomplete);
        Assert.True(File.Exists(left));
    }

    [Fact]
    public async Task Nor_one_that_runs_in_a_fresh_process()
    {
        // With a time budget, however long, the order is fixed: the hang goes first.
        using var budget = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        var options = Options(("ELSEWHERE", Path.Combine(_folder, "elsewhere.txt"))) with
        {
            OutOfTime = budget.Token,
            First = new HashSet<int> { HangLeavesElsewhere },
        };
        var result = await ProjectRunner.RunAsync(Subject, [HangLeavesElsewhere, OnceSurvivor], 32,
            Path.Combine(_folder, "work"), options, null, TestContext.Current.CancellationToken);
        // It looked killed until the whole suite ran.
        Assert.Contains($"#{OnceSurvivor} Killed", Log);
        Assert.DoesNotContain(result.Outcomes, o => o.Status == MutantStatus.Killed);
        Assert.True(result.Failed);
        Assert.Contains("the whole suite, after the runs that were cut off", Log);
    }

    [Fact]
    public async Task A_kill_by_a_test_that_fails_alone_is_checked_with_the_others()
    {
        var result = await Run([KilledBesideAnother], Options(("TOGETHER", "1")));
        var outcome = Of(result, KilledBesideAnother);
        Assert.Equal((MutantStatus.Killed, RunMode.Warm), (outcome.Status, outcome.Mode));
        Assert.NotNull(outcome.Checked);
        Assert.Null(outcome.Selected);
        Assert.DoesNotContain("restart #", Log);
    }

    [Fact]
    public async Task A_kill_whose_process_ends_is_decided_by_a_fresh_one()
    {
        var result = await Run([KilledThenEnds, Survivor], Options());
        Assert.Equal((MutantStatus.Killed, RunMode.Fresh), (Of(result, KilledThenEnds).Status, Of(result, KilledThenEnds).Mode));
        Assert.Equal(MutantStatus.Survived, Of(result, Survivor).Status);
    }

    [Fact]
    public async Task A_test_s_first_run_in_a_restarted_process_gets_more_time()
    {
        // With 9 s of extra time, its limit is 3 s in a process that has run the test, and the first run takes 5 s.
        var result = await Run([Hang, SurvivorSlowFirst],
            Options(("SLOW_FIRST", "1")) with { ExtraTimeout = TimeSpan.FromSeconds(9) });
        Assert.Equal(MutantStatus.Timeout, Of(result, Hang).Status);
        Assert.Equal(MutantStatus.Survived, Of(result, SurvivorSlowFirst).Status);
        Assert.True(Of(result, SurvivorSlowFirst).Duration > TimeSpan.FromSeconds(4), Log);
        Assert.Contains("its tests passed after restart #1", Log);
        Assert.DoesNotContain("the whole suite passed after restart", Log);
    }

    [Fact]
    public Task A_check_that_runs_no_test_confirms_nothing() => WithServer(Options(), async server =>
    {
        static WarmServer.SoloRun Alone(string uid, string selector) => new(uid, [], TimeSpan.FromMilliseconds(10), selector, [uid]);
        var empty = await server.RunMutantAsync(Killed, null, uid => Alone(uid, "no such test"));
        Assert.Contains("gave no result with no mutant active", empty.Doubt);
        Assert.Null(empty.Outcome.Checked);

        var kill = await server.RunMutantAsync(Killed, null, uid => Alone(uid, uid));
        Assert.Null(kill.Doubt);
        Assert.NotNull(kill.Outcome.Checked);
        Assert.Equal(MutantStatus.Killed, kill.Outcome.Status);
        // Nor is one checked that wasn't killed.
        Assert.Null((await server.RunMutantAsync(Survivor, null, _ => null)).Outcome.Checked);
    });
}
