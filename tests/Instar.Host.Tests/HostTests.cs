using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;

namespace Instar.Host.Tests;

public class HostTests
{
    private static string NewFolder()
    {
        var path = Path.Combine(Path.GetTempPath(), "instar-host-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    [Theory]
    [InlineData(100, 10_000)] // at least a third of the extra time: a pause doesn't shrink with the tests
    [InlineData(499, 10_000)]
    [InlineData(1_000, 20_000)] // 20 times a short run
    [InlineData(99_000, 327_000)] // 3 times plus 30 s for a long one (not 33 minutes)
    public void A_mutants_time_limit_follows_its_expected_time(int expectedMs, int limitMs) =>
        Assert.Equal(TimeSpan.FromMilliseconds(limitMs), new HostOptions().LimitFor(TimeSpan.FromMilliseconds(expectedMs)));

    [Fact]
    public void The_extra_timeout_is_configurable() =>
        Assert.Equal(TimeSpan.FromSeconds(307),
            new HostOptions { ExtraTimeout = TimeSpan.FromSeconds(10) }.LimitFor(TimeSpan.FromSeconds(99)));

    [Theory]
    [InlineData(60, 20_000)] // more extra time helps the short runs too
    [InlineData(300, 30_000)] // but a hang never costs them over 30 s
    [InlineData(6, 3_000)] // at least 3 s
    [InlineData(0, 3_000)]
    public void The_least_time_limit_follows_the_extra_timeout(int extraSeconds, int limitMs) =>
        Assert.Equal(TimeSpan.FromMilliseconds(limitMs),
            new HostOptions { ExtraTimeout = TimeSpan.FromSeconds(extraSeconds) }.LimitFor(TimeSpan.FromMilliseconds(50)));

    [Theory]
    [InlineData(1, 1023, CostClass.Warm)]
    [InlineData(511, 1023, CostClass.Warm)]
    [InlineData(512, 1023, CostClass.WarmWide)] // half the suite or more is a wide selection
    [InlineData(885, 1023, CostClass.WarmWide)] // FSharpLint's pipeline mutants
    [InlineData(1, 2, CostClass.WarmWide)]
    [InlineData(1, 3, CostClass.Warm)]
    public void A_warm_mutants_cost_class_follows_its_share_of_the_suite(int selected, int suite, CostClass expected) =>
        Assert.Equal(expected, ProjectRunner.ClassOf(selected, suite));

    [Fact]
    public void A_per_class_sample_takes_at_most_n_of_each_class_in_the_original_order_and_repeats_with_its_seed()
    {
        // 1-20 warm, 21-25 wide, 26-40 fresh, in a shuffled order.
        var classes = Enumerable.Range(1, 40).ToDictionary(id => id,
            id => id <= 20 ? CostClass.Warm : id <= 25 ? CostClass.WarmWide : CostClass.Fresh);
        var mutants = Enumerable.Range(1, 40).OrderBy(id => (id * 17) % 41).ToList();

        var chosen = ProjectRunner.SamplePerClass(mutants, classes, 8, seed: 3);

        Assert.Equal(8, chosen.Count(id => classes[id] == CostClass.Warm));
        Assert.Equal(5, chosen.Count(id => classes[id] == CostClass.WarmWide)); // all there are
        Assert.Equal(8, chosen.Count(id => classes[id] == CostClass.Fresh));
        Assert.Equal(mutants.Where(chosen.Contains), chosen); // original order
        Assert.Equal(chosen, ProjectRunner.SamplePerClass(mutants, classes, 8, seed: 3));
        Assert.NotEqual(chosen, ProjectRunner.SamplePerClass(mutants, classes, 8, seed: 4));
    }

    [Theory]
    [InlineData(0, false, MutantStatus.Survived)]
    [InlineData(2, false, MutantStatus.Killed)] // Microsoft.Testing.Platform: a test failed
    [InlineData(1, false, MutantStatus.Killed)] // xUnit v3's own runner: a test failed (Argu's cold runs)
    [InlineData(3, false, MutantStatus.RuntimeError)] // Microsoft.Testing.Platform: the session was aborted
    [InlineData(134, false, MutantStatus.RuntimeError)] // a crash
    [InlineData(-1, true, MutantStatus.Timeout)]
    public void A_cold_runs_verdict_comes_from_its_exit_code(int exitCode, bool timedOut, MutantStatus status) =>
        Assert.Equal(status, TestProcess.StatusOf(new TestProcess.Result(exitCode, TimeSpan.Zero, timedOut)));

    [Theory]
    // M2's VM measurements: changed-code runs (session 4) and a full run (T2).
    [InlineData(7, 2.65, 2293, false)] // FsToolkit's ErrorHandling.Tests, one changed function: the map took 191 s
    [InlineData(1, 74.0, 1027, false)] // FSharpLint's Core.Tests, one mutant: the map took 129 s
    [InlineData(9, 48.0, 1007, true)] // FSharpx's Collections.Tests, nine mutants: 432 s whole against a 169 s map
    [InlineData(244, 0.85, 141, true)] // Argu, a full run
    [InlineData(0, 5.0, 10, false)] // nothing runs warm
    public void The_per_test_map_is_built_only_when_it_costs_less_than_the_whole_suite_per_mutant(
        int warmMutants, double baselineSeconds, int tests, bool pays) =>
        Assert.Equal(pays, ProjectRunner.MapPays(warmMutants, TimeSpan.FromSeconds(baselineSeconds), tests));

    [Theory]
    [InlineData(8, 190.0, 1279, 2)] // FSharpx's Experimental.Tests
    [InlineData(8, 3.1, 2293, 8)] // FsToolkit's ErrorHandling.Tests: the map took 218 s
    [InlineData(8, 0.9, 141, 8)] // Argu
    [InlineData(1, 3.1, 2293, 1)] // a serial project
    [InlineData(8, 5.0, 29, 1)] // FSharpLint's Console.Tests: mapped before a second server is ready
    [InlineData(8, 0.3, 40, 1)] // a small suite
    public void Servers_help_map_the_tests_where_the_map_takes_longer_than_they_do_to_start(
        int parallel, double baselineSeconds, int tests, int servers) =>
        Assert.Equal(servers, ProjectRunner.MapServers(parallel, TimeSpan.FromSeconds(baselineSeconds), tests));

    [Theory]
    // About sqrt(work / baseline), at least 1, at most the project's limit and one per mutant.
    [InlineData(244, 0.5, 0.85, 8, 8)] // Argu, a full run: 122 s of warm work
    [InlineData(7, 2.65, 2.65, 8, 2)] // FsToolkit, one changed function, whole-suite runs
    [InlineData(1, 74.0, 74.0, 8, 1)] // one mutant
    [InlineData(1400, 2.0, 74.0, 8, 6)] // FSharpLint's Core.Tests: about 47 minutes of warm work
    [InlineData(1400, 2.0, 74.0, 1, 1)] // a serial project
    [InlineData(0, 0.0, 5.0, 8, 1)] // no warm mutant: the first server only
    public void Warm_servers_grow_with_the_warm_work_against_what_each_costs_to_start(
        int mutants, double eachSeconds, double baselineSeconds, int parallel, int servers) =>
        Assert.Equal(servers, ProjectRunner.ServersFor(parallel,
            Enumerable.Repeat(TimeSpan.FromSeconds(eachSeconds), mutants).ToList(), TimeSpan.FromSeconds(baselineSeconds)));

    [Theory]
    // A crash's note says how the process ended (M2 T6), so a stack overflow can be told from the out-of-memory killer.
    [InlineData(null, "no exit code yet")]
    [InlineData(1, "exit code 1")]
    [InlineData(-1073741571, "exit code 0xC00000FD (stack overflow)")]
    public void A_crashed_process_s_exit_code_is_described(int? code, string text) =>
        Assert.Equal(text, MtpSession.ExitText(code));

    [Theory]
    [InlineData(134, "SIGABRT")]
    [InlineData(137, "SIGKILL")]
    [InlineData(143, "signal 15")]
    public void On_Unix_an_exit_code_over_128_names_its_signal(int code, string signal)
    {
        if (OperatingSystem.IsWindows()) return;
        Assert.Contains(signal, MtpSession.ExitText(code));
    }

    [Fact]
    public void Standard_error_is_cut_to_its_last_lines() =>
        Assert.Equal("c\nd", MtpSession.LastLines("a\nb\nc\nd", 2));

    [Theory]
    // A warm process runs many mutants: a crash's log shows only what the process wrote since the run began.
    [InlineData("old warning\nStack overflow.\n   at f", "old warning", "Stack overflow.\n   at f")]
    [InlineData("same", "same", "")]
    [InlineData("first run's text", "", "first run's text")]
    [InlineData("all new", "gone entirely", "all new")]
    public void A_crash_s_standard_error_is_what_the_process_wrote_since_the_run_began(string now, string before, string own) =>
        Assert.Equal(own, MtpSession.Since(now, before));

    [Fact]
    public void Once_the_client_drops_the_start_a_crash_s_standard_error_follows_the_end_of_the_earlier_text()
    {
        // The client keeps the last 64 KiB: the earlier text's start is gone, its last 200 characters are not.
        var before = string.Concat(Enumerable.Range(0, 100).Select(i => $"line {i}\n"));
        Assert.Equal("Stack overflow.", MtpSession.Since(before[300..] + "Stack overflow.", before));
    }

    [Fact]
    public void A_process_that_broke_the_connection_but_didn_t_exit_isn_t_said_to_have_ended()
    {
        Assert.Contains("ended (exit code 1)", WarmServer.DiedLine("mutant 3", true, "exit code 1", "e"));
        Assert.Contains("hadn't exited", WarmServer.DiedLine("mutant 3", false, "no exit code yet", "e"));
    }

    [Fact]
    public async Task Runs_wait_for_memory_as_well_as_for_a_slot()
    {
        // M2 T6: test processes that don't fit in memory at once wait, though slots are free.
        var slots = new RunSlots(4, memory: 10);
        var first = await slots.TakeAsync(6, CancellationToken.None);
        var second = slots.TakeAsync(6, CancellationToken.None);
        Assert.False(second.IsCompleted);
        first.Dispose();
        (await second.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken)).Dispose();
    }

    [Fact]
    public async Task A_run_larger_than_the_budget_gets_in_when_nothing_else_runs()
    {
        var slots = new RunSlots(4, memory: 10);
        using var big = await slots.TakeAsync(50, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.False(slots.TakeAsync(1, CancellationToken.None).IsCompleted);
    }

    [Fact]
    public async Task Running_alone_waits_for_the_others_and_holds_back_later_runs()
    {
        var slots = new RunSlots(3, long.MaxValue);
        var a = await slots.TakeAsync(0, CancellationToken.None);
        var b = await slots.TakeAsync(0, CancellationToken.None);
        var alone = slots.TakeAllAsync(0, CancellationToken.None);
        // A run that needs every slot holds back those after it: they'd take the free slot and starve it.
        var later = slots.TakeAsync(0, CancellationToken.None);
        Assert.False(alone.IsCompleted);
        Assert.False(later.IsCompleted);
        a.Dispose();
        b.Dispose();
        var lease = await alone.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.False(later.IsCompleted);
        lease.Dispose();
        (await later.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken)).Dispose();
    }

    [Fact]
    public async Task A_warm_server_holds_memory_without_a_slot()
    {
        var slots = new RunSlots(2, memory: 10);
        using var first = slots.Reserve(8, force: true);
        Assert.NotNull(first);
        // A second server is started only if it fits; a project's first is granted over the budget.
        Assert.Null(slots.Reserve(8, force: false));
        using var forced = slots.Reserve(8, force: true);
        Assert.NotNull(forced);
        // With nothing holding a slot, a run still gets in.
        using var run = await slots.TakeAsync(8, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_cancelled_waiter_lets_the_next_one_in()
    {
        var slots = new RunSlots(1, long.MaxValue);
        var held = await slots.TakeAsync(0, CancellationToken.None);
        using var stop = new CancellationTokenSource();
        var alone = slots.TakeAllAsync(0, stop.Token);
        var next = slots.TakeAsync(0, CancellationToken.None);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => alone);
        held.Dispose();
        (await next.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken)).Dispose();
    }

    [Fact]
    public async Task A_run_that_needs_no_memory_of_its_own_waits_only_for_a_slot()
    {
        // A warm server's run: its memory is held by the server, so warm servers over the budget don't make every run
        // wait for the others.
        var slots = new RunSlots(4, memory: 10);
        using var servers = slots.Reserve(16, force: true);
        using var a = await slots.TakeAsync(0, TestContext.Current.CancellationToken);
        using var b = await slots.TakeAsync(0, TestContext.Current.CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.False(slots.TakeAsync(4, TestContext.Current.CancellationToken).IsCompleted);
    }

    [Fact]
    public async Task Runs_that_fit_go_past_one_waiting_for_memory()
    {
        // M2 T4, VM session 10: FSharpLint's 8-second runs waited behind 100-second ones that needed 14 GB each.
        var slots = new RunSlots(4, memory: 10);
        var first = await slots.TakeAsync(6, TestContext.Current.CancellationToken);
        var big = slots.TakeAsync(8, TestContext.Current.CancellationToken);
        using var small = await slots.TakeAsync(2, TestContext.Current.CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.False(big.IsCompleted);
        first.Dispose();
        (await big.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken)).Dispose();
    }

    /// <summary>How many of 20 small runs in turn go past a big one waiting for memory, beside one that keeps running.</summary>
    private static async Task<(int Passed, bool BigRan)> Pass(long reserved)
    {
        var slots = new RunSlots(2, memory: 10);
        using var servers = reserved > 0 ? slots.Reserve(reserved, force: true) : null;
        var held = await slots.TakeAsync(3 - (reserved > 0 ? 3 : 0), TestContext.Current.CancellationToken);
        var big = slots.TakeAsync(8, TestContext.Current.CancellationToken);
        var passed = 0;
        for (; passed < 20; passed++)
        {
            var small = slots.TakeAsync(1, TestContext.Current.CancellationToken);
            if (!small.IsCompleted) break;
            (await small).Dispose();
        }

        // A run that takes no memory doesn't delay it, so it still goes past.
        var free = slots.TakeAsync(0, TestContext.Current.CancellationToken);
        Assert.True(free.IsCompleted);
        (await free).Dispose();
        Assert.False(big.IsCompleted);
        held.Dispose();
        return (passed, big.IsCompleted);
    }

    [Fact]
    public async Task A_run_passed_often_enough_holds_back_the_runs_that_take_memory()
    {
        // Twice the slots; then it's the next to run.
        Assert.Equal((4, true), await Pass(reserved: 0));
    }

    [Fact]
    public async Task A_run_that_warm_servers_rule_out_holds_nothing_back()
    {
        // Waiting for the others wouldn't make room for it: only the servers' end does, or nothing else running.
        Assert.Equal((20, true), await Pass(reserved: 5));
    }

    [Fact]
    public async Task A_run_larger_than_the_budget_gets_its_turn_though_others_overlap()
    {
        // It runs only when nothing else does, so after being passed often enough it holds back every run.
        var slots = new RunSlots(2, memory: 10);
        var running = await slots.TakeAsync(0, TestContext.Current.CancellationToken);
        var big = slots.TakeAsync(12, TestContext.Current.CancellationToken);
        var passed = 0;
        for (; passed < 20; passed++)
        {
            var next = slots.TakeAsync(0, TestContext.Current.CancellationToken);
            if (!next.IsCompleted) break;
            running.Dispose(); // so some run always holds a slot
            running = await next;
        }

        Assert.Equal(4, passed);
        running.Dispose();
        Assert.True(big.IsCompleted);
    }

    [Fact]
    public async Task A_warm_server_doesn_t_take_the_room_kept_for_a_run_passed_often_enough()
    {
        var slots = new RunSlots(2, memory: 10);
        var held = await slots.TakeAsync(3, TestContext.Current.CancellationToken);
        var big = slots.TakeAsync(8, TestContext.Current.CancellationToken);
        for (var i = 0; i < 4; i++) (await slots.TakeAsync(1, TestContext.Current.CancellationToken)).Dispose();
        Assert.Null(slots.Reserve(4, force: false));
        held.Dispose();
        Assert.True(big.IsCompleted);
    }

    [Fact]
    public void A_warm_server_can_be_asked_to_leave_room_for_another_run()
    {
        var slots = new RunSlots(4, memory: 10);
        using var first = slots.Reserve(4, force: true);
        Assert.Null(slots.Reserve(4, force: false, spare: 4));
        using var second = slots.Reserve(4, force: false);
        Assert.NotNull(second);
    }

    [Fact]
    public async Task A_run_knows_whether_another_ran_beside_it()
    {
        // A SIGKILL is run again alone only if the run shared the machine: alone, it's the mutant's doing.
        var slots = new RunSlots(4, long.MaxValue);
        var alone = await slots.TakeAsync(0, TestContext.Current.CancellationToken);
        Assert.False(alone.Shared);
        alone.Dispose();
        var first = await slots.TakeAsync(0, TestContext.Current.CancellationToken);
        var second = await slots.TakeAsync(0, TestContext.Current.CancellationToken);
        second.Dispose();
        Assert.True(first.Shared);
        Assert.True(second.Shared);
        first.Dispose();
    }

    [Fact]
    public void A_process_that_exited_before_connecting_back_gives_its_exit_code()
    {
        Assert.Equal(137, FreshServer.LaunchExitCode(
            "The Microsoft.Testing.Platform.ServerMode.Client.Protocol application 'x.dll' exited with code 137 before connecting back. "));
        Assert.Null(FreshServer.LaunchExitCode("the test process didn't start within 60 s"));
    }

    [Fact]
    public void Exit_code_137_on_Unix_is_a_SIGKILL()
    {
        Assert.Equal(!OperatingSystem.IsWindows(), MtpSession.KilledBySignal(137));
        Assert.False(MtpSession.KilledBySignal(134));
        Assert.False(MtpSession.KilledBySignal(null));
    }

    [Fact]
    public async Task A_project_of_a_run_already_stopped_starts_no_test_process()
    {
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();
        var result = await ProjectRunner.RunAsync(
            Path.Combine(NewFolder(), "Missing.Tests.dll"), [1], 2, NewFolder(), new HostOptions(), null, stop.Token);
        Assert.Equal(MutantStatus.Pending, Assert.Single(result.Outcomes).Status);
    }

    [Fact]
    public void A_runs_failed_tests_are_read_from_its_output()
    {
        // FSharpLint's functional tests under NUnit's MTP runner (VM session 2), and xUnit v3's own runner.
        var output = string.Join("\r\n",
            "failed FunctionalTestConsoleApplication (15ms)",
            "  System.IO.DirectoryNotFoundException : Could not find a part of the path 'src/FSharpLint.Console/bin/Debug'.",
            "failed InvalidConfig (0ms)",
            "passed TestApi (12ms)",
            "failed InvalidConfig (0ms)",
            "skipped Performance of linting an existing file (0ms)",
            "    [FAIL] Argu.Tests.Parse rejects (x) twice",
            "\u001b[31mfailed Coloured (3ms)\u001b[0m",
            "failed nothing in parentheses");
        Assert.Equal(
            ["FunctionalTestConsoleApplication", "InvalidConfig", "Argu.Tests.Parse rejects (x) twice", "Coloured"],
            TestProcess.FailedTests(output));
        Assert.Empty(TestProcess.FailedTests(""));
    }

    [Fact]
    public void A_baseline_failure_names_at_most_five_failing_tests()
    {
        Assert.Equal("", BaselineFailedException.Failing([]));
        Assert.Equal("; failing: a, b", BaselineFailedException.Failing(["a", "b"]));
        Assert.Equal("; failing: a, b, c, d, e and 2 more",
            BaselineFailedException.Failing(["a", "b", "c", "d", "e", "f", "g"]));
    }

    [Fact]
    public void The_control_file_starts_with_no_mutant_and_records_hits_until_cleared()
    {
        var path = Path.Combine(NewFolder(), "x.control");
        using (var control = new ControlFile(path, 8))
        {
            var bytes = File.ReadAllBytes(path);
            Assert.Equal(4 + 8, bytes.Length);
            Assert.Equal(-1, BitConverter.ToInt32(bytes, 0));

            control.SetActive(5);
            Assert.Equal(5, BitConverter.ToInt32(File.ReadAllBytes(path), 0));

            // As MutantControl.On(3) and On(7) do through the mapped view.
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite))
            {
                fs.Position = 4 + 3;
                fs.WriteByte(1);
                fs.Position = 4 + 7;
                fs.WriteByte(1);
            }

            Assert.Equal([3, 7], control.ReadHits().Order());
            control.ClearHits();
            Assert.Empty(control.ReadHits());
            Assert.Equal(5, BitConverter.ToInt32(File.ReadAllBytes(path), 0));
        }

        Assert.False(File.Exists(path));
    }

    /// <summary>Writes an empty assembly named nunit.framework with the version beside a test application.</summary>
    private static string TestApplicationWithNUnit(Version? version)
    {
        var folder = NewFolder();
        if (version is not null)
        {
            var name = new AssemblyName("nunit.framework") { Version = version };
            var builder = new PersistedAssemblyBuilder(name, typeof(object).Assembly);
            builder.DefineDynamicModule("nunit.framework");
            builder.Save(Path.Combine(folder, "nunit.framework.dll"));
        }

        return Path.Combine(folder, "Tests.dll");
    }

    [Fact]
    public void NUnit_3_is_refused_warm_with_an_explanation()
    {
        var refusal = ProjectRunner.WarmRefusal(TestApplicationWithNUnit(new Version(3, 14, 0, 0)));
        Assert.NotNull(refusal);
        Assert.Contains("NUnit 3.14.0", refusal);
        Assert.Contains("Update NUnit to 4 or later, and NUnit3TestAdapter to 6 or later", refusal);
    }

    [Fact]
    public void NUnit_4_and_other_frameworks_run_warm()
    {
        Assert.Null(ProjectRunner.WarmRefusal(TestApplicationWithNUnit(new Version(4, 6, 1, 0))));
        Assert.Null(ProjectRunner.WarmRefusal(TestApplicationWithNUnit(null)));
    }

    [Fact]
    public void An_unreadable_nunit_framework_isnt_a_refusal()
    {
        var tests = TestApplicationWithNUnit(null);
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(tests)!, "nunit.framework.dll"), "not an assembly");
        Assert.Null(ProjectRunner.WarmRefusal(tests));
    }

    [Fact]
    public async Task A_refused_framework_stops_the_run_before_any_test_process_starts()
    {
        var tests = TestApplicationWithNUnit(new Version(3, 14, 0, 0));
        var work = Path.Combine(Path.GetDirectoryName(tests)!, "work");

        await Assert.ThrowsAsync<FrameworkFailureException>(() =>
            ProjectRunner.RunAsync(tests, [1, 2], 3, work, new HostOptions(), cancel: TestContext.Current.CancellationToken));
        Assert.False(Directory.Exists(work));
    }

    private static PlannedMutant Planned(int id, CostClass cost, double expected, double incident) =>
        new(id, cost, TimeSpan.FromSeconds(expected), TimeSpan.FromSeconds(incident));

    [Fact]
    public void Mutants_run_first_in_the_order_that_tells_most_about_the_time_left()
    {
        var many = Enumerable.Range(1, 1000).Select(id => Planned(id, CostClass.Warm, 0.5, 60)).ToList();
        var few = Enumerable.Range(1001, 20).Select(id => Planned(id, CostClass.WarmWide, 90, 400)).ToList();
        var order = CalibrationOrder.Of([.. many, .. few], seed: 1);

        Assert.Equal(1020, order.Distinct().Count());
        // Both classes are seen early: the few long ones aren't left for last, nor all taken first.
        Assert.InRange(order.Take(150).Count(id => id > 1000), 1, 19);
        Assert.Contains(order.Take(10), id => id <= 1000);
        // Not in the mutants' own order, which follows the files; the same for the same seed.
        Assert.NotEqual(order.Where(id => id <= 1000).Order(), order.Where(id => id <= 1000));
        Assert.Equal(order, CalibrationOrder.Of([.. many, .. few], seed: 1));
        Assert.NotEqual(order, CalibrationOrder.Of([.. many, .. few], seed: 2));
        Assert.Empty(CalibrationOrder.Of([], seed: 1));
    }

    [Theory]
    [InlineData(3, 610, 121, 225, 1)] // FSharpx's Experimental.Tests: nearly all its work needs fresh processes
    [InlineData(3, 4_800, 413, 110, 1)] // FSharpLint's Core.Tests
    [InlineData(4, 3_000, 100, 60, 2)]
    [InlineData(2, 9_000, 1, 1, 2)] // too little to give up a warm server for
    [InlineData(1, 100, 100, 10, 1)] // only the server fits: the fresh ones follow it
    public void Warm_servers_and_fresh_processes_share_the_memory_by_their_work(int room, double warm, int fresh, double suite,
        int servers) =>
        Assert.Equal(servers, ProjectRunner.ServersBesideFresh(room, TimeSpan.FromSeconds(warm), fresh, TimeSpan.FromSeconds(suite)));

    [Fact]
    public void With_a_budget_the_changed_code_s_mutants_run_first_and_then_the_cheapest()
    {
        PlannedMutant[] mutants =
        [
            Planned(1, CostClass.WarmWide, 90, 400),
            Planned(2, CostClass.Warm, 2, 100),
            Planned(3, CostClass.Warm, 1, 100),
            Planned(4, CostClass.Fresh, 60, 300),
            Planned(5, CostClass.Warm, 1, 100),
        ];
        Assert.Equal([3, 5, 2, 4, 1], BudgetOrder.Of(mutants, new HashSet<int>()));
        Assert.Equal([4, 1, 3, 5, 2], BudgetOrder.Of(mutants, new HashSet<int> { 1, 4 }));
    }

    [Fact]
    public async Task A_mutant_s_clock_counts_its_runs_and_not_the_waits_between_them()
    {
        var clock = new MutantClock();
        // The upper bound is the time around the run: on a loaded machine a 50 ms delay can take seconds (Windows CI,
        // 2026-12-26: 6.6 s).
        var around = Stopwatch.StartNew();
        using (clock.Start())
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
            var time = clock.Time; // under way
            Assert.True(time.TotalMilliseconds >= 40 && time <= around.Elapsed,
                $"{time} against {around.Elapsed} around it; {MachineLoad.Describe()}");
        }

        var ran = clock.Time;
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Equal(ran, clock.Time);
    }
}
