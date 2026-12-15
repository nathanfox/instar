namespace Instar.Host.Tests;

/// <summary>
/// The tests <see cref="StallTests" /> runs in a process of their own: this test project is a
/// Microsoft.Testing.Platform application, so it can be the one under test. Without the variable they do nothing.
/// </summary>
public class StallSubject
{
    public const string Variable = "INSTAR_STALL_SUBJECT";

    [Fact]
    public void Quick()
    {
    }

    [Fact]
    public void Slow_or_endless()
    {
        switch (Environment.GetEnvironmentVariable(Variable))
        {
            case "endless":
                while (true) Thread.SpinWait(1000);
            case "slow":
                Thread.Sleep(TimeSpan.FromSeconds(4));
                break;
        }
    }
}

/// <summary>M2 T4 (decision D3): a run that goes silent is stopped before its time limit.</summary>
public class StallTests
{
    private static readonly TimeSpan Stall = TimeSpan.FromSeconds(2);

    private static async Task<T> With<T>(string subject, Func<MtpSession, List<string>, Task<T>> use)
    {
        var session = await MtpSession.LaunchAsync(typeof(StallSubject).Assembly.Location,
            new Dictionary<string, string?> { [StallSubject.Variable] = subject });
        try
        {
            var groups = await session.DiscoverGroupsAsync(TimeSpan.FromSeconds(60));
            var uids = groups.Where(g => g.Value.EndsWith(nameof(StallSubject), StringComparison.Ordinal)).Select(g => g.Key).ToList();
            Assert.Equal(2, uids.Count);
            return await use(session, uids);
        }
        finally
        {
            await session.StopAsync();
        }
    }

    private static Task<RunStoppedException> Stopped(string subject, TimeSpan limit, TimeSpan? stall, bool stopStalled) =>
        With(subject, (session, uids) => Assert.ThrowsAsync<RunStoppedException>(() =>
            session.RunAsync(uids, limit, [], stall, stopStalled)));

    [Fact]
    public async Task A_run_that_goes_silent_is_stopped_and_names_the_test_still_running()
    {
        var e = await Stopped("endless", TimeSpan.FromSeconds(60), Stall, stopStalled: true);
        Assert.True(e.Stalled);
        Assert.InRange(e.After, Stall, TimeSpan.FromSeconds(30));
        Assert.Equal(e.After, e.StalledAt);
        Assert.StartsWith("stalled: no test started or finished for ", e.Why);
        Assert.Contains(nameof(StallSubject.Slow_or_endless), e.Why);
    }

    [Fact]
    public async Task Without_a_stall_limit_only_the_time_limit_stops_a_run()
    {
        var e = await Stopped("endless", TimeSpan.FromSeconds(4), stall: null, stopStalled: true);
        Assert.False(e.Stalled);
        Assert.Null(e.StalledAt);
        Assert.StartsWith("stopped at the time limit", e.Why);
    }

    [Fact]
    public async Task A_recorded_stall_lets_the_run_go_on_to_its_time_limit()
    {
        var e = await Stopped("endless", TimeSpan.FromSeconds(5), Stall, stopStalled: false);
        Assert.False(e.Stalled);
        Assert.InRange(e.StalledAt!.Value, Stall, e.After - TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task A_recorded_stall_lets_a_slow_run_finish_and_shows_it_was_one()
    {
        var run = await With("slow", (session, uids) =>
            session.RunAsync(uids, TimeSpan.FromSeconds(60), [], Stall, stopStalled: false));
        Assert.Equal(["passed", "passed"], run.Finals.Values);
        Assert.NotNull(run.StalledAt);
        // What the next run's stall limit is made from.
        Assert.InRange(run.Silence, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(30));
        Assert.InRange(run.Durations.Values.Max(), TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(30));
    }

    [Theory]
    [InlineData(0, 30, 10)] // a pause doesn't shrink with the tests
    [InlineData(2, 30, 20)] // 5 times, plus a third of extraSeconds
    [InlineData(17.6, 30, 98)] // FSharpLint's slowest test
    [InlineData(0.2, 300, 101)] // a longer extraSeconds lengthens both limits
    [InlineData(0.2, 0, 3)] // never under 3 s
    public void The_stall_limit_grows_with_the_longest_silence_to_expect_and_the_extra_time(double longest, double extra, double limit) =>
        Assert.Equal(limit, new HostOptions { ExtraTimeout = TimeSpan.FromSeconds(extra) }
            .StallFor(TimeSpan.FromSeconds(longest)).TotalSeconds, 3);
}
