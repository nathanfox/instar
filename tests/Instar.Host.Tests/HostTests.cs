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
    [InlineData(100, 3_000)] // at least 3 s
    [InlineData(1_000, 20_000)] // 20 times a short run
    [InlineData(99_000, 327_000)] // 3 times plus 30 s for a long one (not 33 minutes)
    public void A_mutants_time_limit_follows_its_expected_time(int expectedMs, int limitMs) =>
        Assert.Equal(TimeSpan.FromMilliseconds(limitMs), new HostOptions().LimitFor(TimeSpan.FromMilliseconds(expectedMs)));

    [Fact]
    public void The_extra_timeout_is_configurable() =>
        Assert.Equal(TimeSpan.FromSeconds(307),
            new HostOptions { ExtraTimeout = TimeSpan.FromSeconds(10) }.LimitFor(TimeSpan.FromSeconds(99)));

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
    public async Task A_project_stopped_by_another_starts_no_test_process()
    {
        // M2 T6: when one test project of a run can't produce verdicts, the others are cancelled.
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ProjectRunner.RunAsync(
            Path.Combine(NewFolder(), "Missing.Tests.dll"), [1], 2, NewFolder(), new HostOptions(), null, stop.Token));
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
        Assert.Contains("Update NUnit to 4 or later", refusal);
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
}
