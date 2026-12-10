namespace Instar.MutantControlTests;

/// <summary>The hit map after the active id: one byte per mutant id, set when a test reaches that mutant's site.</summary>
public class HitMapTests
{
    [Fact]
    public void Reached_sites_are_marked_and_others_stay_clear()
    {
        using var file = new TempFile();
        ControlFile.Create(file.Path, activeId: -1, hitCapacity: 16);
        using var probe = new Probe(("INSTAR_MUTANT_FILE", file.Path));

        probe.On(2);
        probe.On(9);
        probe.On(2);

        var map = ControlFile.ReadHitMap(file.Path);
        var expected = new byte[16];
        expected[2] = 1;
        expected[9] = 1;
        Assert.Equal(expected, map);
        probe.Exit();
    }

    [Fact]
    public void The_host_can_clear_the_map_between_tests()
    {
        using var file = new TempFile();
        ControlFile.Create(file.Path, activeId: -1, hitCapacity: 8);
        using var probe = new Probe(("INSTAR_MUTANT_FILE", file.Path));

        probe.On(1);
        ControlFile.ClearHits(file.Path);
        probe.On(4);

        var map = ControlFile.ReadHitMap(file.Path);
        Assert.Equal(new byte[] { 0, 0, 0, 0, 1, 0, 0, 0 }, map);
        probe.Exit();
    }

    [Fact]
    public void Ids_outside_the_map_are_ignored()
    {
        using var file = new TempFile();
        ControlFile.Create(file.Path, activeId: 20, hitCapacity: 4);
        using var probe = new Probe(("INSTAR_MUTANT_FILE", file.Path));

        Assert.True(probe.On(20)); // still switches, even with no hit byte for it
        Assert.False(probe.On(-2));
        probe.On(4);

        Assert.Equal(new byte[4], ControlFile.ReadHitMap(file.Path));
        probe.Exit();
    }

    [Fact]
    public void A_control_file_without_a_hit_map_still_switches()
    {
        using var file = new TempFile();
        ControlFile.Create(file.Path, activeId: 2, hitCapacity: 0);
        using var probe = new Probe(("INSTAR_MUTANT_FILE", file.Path));

        Assert.True(probe.On(2));
        Assert.False(probe.On(0));
        Assert.Equal(sizeof(int), new FileInfo(file.Path).Length);
        probe.Exit();
    }
}
