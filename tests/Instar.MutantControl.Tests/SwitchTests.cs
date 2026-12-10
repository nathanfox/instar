namespace Instar.MutantControlTests;

/// <summary>Which mutant is active: none, a fixed id (cold process), or the control file (warm process).</summary>
public class SwitchTests
{
    [Fact]
    public void Without_configuration_no_mutant_is_active()
    {
        using var probe = new Probe();

        Assert.Equal(-1, probe.ActiveId);
        Assert.False(probe.On(0));
        Assert.False(probe.On(1));
        probe.Exit();
    }

    [Fact]
    public void INSTAR_ACTIVE_fixes_the_active_mutant_for_the_process()
    {
        using var probe = new Probe(("INSTAR_ACTIVE", "3"));

        Assert.Equal(3, probe.ActiveId);
        Assert.True(probe.On(3));
        Assert.False(probe.On(4));
        probe.Exit();
    }

    [Fact]
    public void The_control_file_switches_mutants_while_the_process_runs()
    {
        using var file = new TempFile();
        ControlFile.Create(file.Path, activeId: -1, hitCapacity: 16);
        using var probe = new Probe(("INSTAR_MUTANT_FILE", file.Path));

        Assert.False(probe.On(5));

        ControlFile.WriteActive(file.Path, 5);
        Assert.True(probe.On(5));
        Assert.False(probe.On(6));

        ControlFile.WriteActive(file.Path, 6);
        Assert.False(probe.On(5));
        Assert.True(probe.On(6));

        ControlFile.WriteActive(file.Path, -1);
        Assert.Equal(-1, probe.ActiveId);
        probe.Exit();
    }

    [Fact]
    public void The_control_file_takes_precedence_over_INSTAR_ACTIVE()
    {
        using var file = new TempFile();
        ControlFile.Create(file.Path, activeId: 8, hitCapacity: 0);
        using var probe = new Probe(("INSTAR_MUTANT_FILE", file.Path), ("INSTAR_ACTIVE", "3"));

        Assert.Equal(8, probe.ActiveId);
        Assert.True(probe.On(8));
        Assert.False(probe.On(3));
        probe.Exit();
    }
}
