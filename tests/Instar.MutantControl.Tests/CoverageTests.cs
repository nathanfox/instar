namespace Instar.MutantControlTests;

/// <summary>
/// The coverage file: every id reached, written at process exit as "hit N", plus "once N" and "why N ..." for
/// mutants reached from code that runs once per process (a static initialiser or a Lazy factory).
/// </summary>
public class CoverageTests
{
    [Fact]
    public void Every_reached_id_is_written_at_exit()
    {
        using var coverage = new TempFile();
        using var probe = new Probe(("INSTAR_COVERAGE_FILE", coverage.Path));

        probe.On(1);
        probe.On(2);
        probe.On(1);
        probe.Exit();

        Assert.Equal(new[] { "hit 1", "hit 2" }, Lines(coverage.Path).Order());
    }

    [Fact]
    public void A_site_reached_from_a_static_initialiser_is_once_per_process()
    {
        using var coverage = new TempFile();
        using var probe = new Probe(("INSTAR_COVERAGE_FILE", coverage.Path));

        probe.Send("cctor"); // reaches mutant 70
        probe.On(3);
        probe.Exit();

        var lines = Lines(coverage.Path);
        Assert.Contains("hit 70", lines);
        Assert.Contains("once 70", lines);
        Assert.Contains(lines, l => l.StartsWith("why 70 CctorSite..cctor in Instar.MutantControl.Probe"));
        Assert.Contains("hit 3", lines);
        Assert.DoesNotContain("once 3", lines);
    }

    [Fact]
    public void A_site_reached_from_a_Lazy_factory_is_once_per_process()
    {
        using var coverage = new TempFile();
        using var probe = new Probe(("INSTAR_COVERAGE_FILE", coverage.Path));

        probe.Send("lazy 71");
        probe.Exit();

        var lines = Lines(coverage.Path);
        Assert.Contains("once 71", lines);
        Assert.Contains(lines, l => l.StartsWith("why 71 System.Lazy"));
    }

    [Fact]
    public void Each_process_appends_to_the_file()
    {
        // Test code may start child processes that load the same instrumented assembly and inherit the variable.
        using var coverage = new TempFile();
        File.WriteAllText(coverage.Path, "hit 99\n");

        using (var first = new Probe(("INSTAR_COVERAGE_FILE", coverage.Path)))
        {
            first.On(1);
            first.Exit();
        }

        using (var second = new Probe(("INSTAR_COVERAGE_FILE", coverage.Path)))
        {
            second.On(2);
            second.Exit();
        }

        Assert.Equal(new[] { "hit 1", "hit 2", "hit 99" }, Lines(coverage.Path).Order());
    }

    [Fact]
    public void Processes_exiting_together_append_every_line_intact()
    {
        // Each probe writes about 9 KB, more than a 4 KB write buffer, and all of them exit at the same moment.
        const int probes = 8;
        const int idsEach = 1000;
        using var coverage = new TempFile();
        var running = new List<Probe>();
        try
        {
            for (var p = 0; p < probes; p++)
            {
                var probe = new Probe(("INSTAR_COVERAGE_FILE", coverage.Path));
                running.Add(probe);
                Assert.Equal("0", probe.Send($"range {p * idsEach} {(p + 1) * idsEach}")); // no mutant active
            }

            foreach (var probe in running)
                probe.CloseInput();
            foreach (var probe in running)
                probe.WaitForCleanExit();
        }
        finally
        {
            foreach (var probe in running)
                probe.Dispose();
        }

        var expected = Enumerable.Range(0, probes * idsEach).Select(id => $"hit {id}").Order();
        Assert.Equal(expected, Lines(coverage.Path).Order());
    }

    [Fact]
    public void An_unwritable_path_gives_up_at_once_without_failing_the_process()
    {
        // A missing directory can't be fixed by waiting: retrying it would stall every test process's exit.
        var path = Path.Combine(Path.GetTempPath(), $"instar-missing-{Guid.NewGuid():N}", "coverage.txt");
        using var probe = new Probe(("INSTAR_COVERAGE_FILE", path));
        probe.On(1);

        var clock = System.Diagnostics.Stopwatch.StartNew();
        probe.Exit(); // asserts exit code 0
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"exit took {clock.Elapsed}");
        Assert.False(File.Exists(path));
    }

    private static string[] Lines(string path) => File.ReadAllLines(path);
}
