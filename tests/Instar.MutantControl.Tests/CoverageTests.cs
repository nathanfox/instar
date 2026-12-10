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

    private static string[] Lines(string path) => File.ReadAllLines(path);
}
