namespace Instar.Host.Tests;

/// <summary>
/// What the tests <see cref="FirstFailureTests" /> runs in a process of their own do: nothing, unless the switch file
/// exists. It holds what they do then.
/// </summary>
internal static class Switch
{
    public const string Variable = "INSTAR_FAILURE_SUBJECT";

    public static string? Now => Environment.GetEnvironmentVariable(Variable) is { } path
        ? File.Exists(path) ? File.ReadAllText(path) : "off"
        : null;
}

/// <summary>The test that fails. A class of its own, so it runs beside the others.</summary>
public class FailingSubject
{
    [Fact]
    public void Fails() => Assert.False(Switch.Now?.StartsWith("fail", StringComparison.Ordinal) ?? false);
}

/// <summary>Six tests of a second each, one after another, beside the one that fails.</summary>
public class SlowSubject
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void Slow(int number)
    {
        Assert.InRange(number, 1, 6);
        // Not run by Instar's tests, or switched off: nothing to wait for.
        if (Switch.Now is not { } now || now == "off") return;
        if (now == "fail and exit on cancel") TestContext.Current.CancellationToken.Register(() => Environment.Exit(0));
        if (now == "fail and crash")
        {
            // Once the run has seen the failure, as its cancel says (for 30 s at most): a crash a fixed time after the
            // start can come before the failure is reported on a loaded machine, and is then a crash without a known
            // failure (Windows CI, 2026-12-26). A crash, not an exit on the cancel: its exit code isn't 0.
            TestContext.Current.CancellationToken.WaitHandle.WaitOne(TimeSpan.FromSeconds(30));
            Environment.Exit(3);
        }

        // Long enough that a cut run is told from a whole one even when the cancel is slow: 6 of 7 had finished when it
        // took effect on a loaded Windows runner with 1 s (M5 T3). Well under the hang test's 10-s stall limit.
        Thread.Sleep(TimeSpan.FromSeconds(2));
        while (now == "fail and hang") Thread.SpinWait(1000);
    }
}

/// <summary>M2 T5 (decision D4): a run stops at its first failing test, and the process serves the next one in full.</summary>
public sealed class FirstFailureTests : IDisposable
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);
    private readonly string _switch = Path.Combine(Path.GetTempPath(), $"instar-{Guid.NewGuid():N}");

    public void Dispose() => File.Delete(_switch);

    private async Task Session(Func<MtpSession, List<string>, Task> use)
    {
        var session = await MtpSession.LaunchAsync(typeof(Switch).Assembly.Location,
            new Dictionary<string, string?> { [Switch.Variable] = _switch });
        try
        {
            var groups = await session.DiscoverGroupsAsync(Limit);
            var uids = groups.Where(g => g.Value.EndsWith(nameof(FailingSubject), StringComparison.Ordinal) ||
                                         g.Value.EndsWith(nameof(SlowSubject), StringComparison.Ordinal))
                .Select(g => g.Key).ToList();
            Assert.Equal(7, uids.Count);
            await use(session, uids);
        }
        finally
        {
            await session.StopAsync();
        }
    }

    [Fact]
    public Task A_run_is_cancelled_at_its_first_failure_and_the_next_one_is_complete() => Session(async (session, uids) =>
    {
        // A run that passes at once first (switched off, so the slow tests return at once), so the first cut run isn't
        // also the process's first.
        var warm = await session.RunAsync(uids, Limit, []);
        Assert.Equal(7, warm.Finals.Count(f => f.Value == "passed"));

        // Twice, as each cancel names its request by number.
        for (var i = 0; i < 2; i++)
        {
            await File.WriteAllTextAsync(_switch, "fail", TestContext.Current.CancellationToken);
            var names = new Dictionary<string, string>();
            var cut = await session.RunAsync(uids, Limit, names, atFailure: FirstFailureStop.Cancel);
            Assert.True(cut.CutShort);
            Assert.Contains(nameof(FailingSubject.Fails), names[cut.FirstFailed!]);
            Assert.Null(cut.Unusable);
            // Cut short: some test never ran. Not how long it took, which a loaded Windows runner stretches.
            Assert.InRange(cut.Finals.Count, 1, 6);

            File.Delete(_switch);
            var next = await session.RunAsync(uids, Limit, [], atFailure: FirstFailureStop.Cancel);
            Assert.False(next.CutShort);
            Assert.Null(next.FirstFailed);
            Assert.Equal(7, next.Finals.Count(f => f.Value == "passed"));
        }
    });

    [Fact]
    public Task Without_stopping_every_test_runs_and_the_first_failure_is_still_known() => Session(async (session, uids) =>
    {
        await File.WriteAllTextAsync(_switch, "fail", TestContext.Current.CancellationToken);
        var names = new Dictionary<string, string>();
        var run = await session.RunAsync(uids, Limit, names);
        Assert.False(run.CutShort);
        Assert.Equal(7, run.Finals.Count);
        Assert.Contains(nameof(FailingSubject.Fails), names[run.FirstFailed!]);
    });

    [Fact]
    public Task A_crash_after_the_first_failure_isn_t_put_down_to_the_cancel() => Session(async (session, uids) =>
    {
        await File.WriteAllTextAsync(_switch, "fail and crash", TestContext.Current.CancellationToken);
        var run = await session.RunAsync(uids, Limit, [], atFailure: FirstFailureStop.Cancel);
        Assert.NotNull(run.FirstFailed);
        // The cancel was sent, and the process ended on it, but with a crash's exit code: not the framework honoring it.
        Assert.Equal(false, run.EndedOnCancel);
        Assert.Contains("exit code", run.Unusable);
    });

    [Fact]
    public Task A_hang_after_the_first_failure_ends_the_run_with_its_failure_not_as_a_timeout() => Session(async (session, uids) =>
    {
        await File.WriteAllTextAsync(_switch, "fail and hang", TestContext.Current.CancellationToken);
        // With stalls only recorded too: the verdict is known, so there's nothing to check. A stall limit the silence
        // before the failure doesn't reach on a loaded machine: on Windows CI the first report has taken 3 to 5 s.
        var run = await session.RunAsync(uids, Limit, [], TimeSpan.FromSeconds(10), stopStalled: false, FirstFailureStop.Cancel);
        Assert.NotNull(run.FirstFailed);
        Assert.StartsWith("stalled", run.Unusable);
        Assert.Null(run.StalledAt);
        Assert.Null(run.EndedOnCancel);
        Assert.InRange(run.Elapsed, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(45));
    });

    [Fact]
    public Task A_process_that_ends_on_the_cancel_still_gives_the_failure_and_says_so() => Session(async (session, uids) =>
    {
        await File.WriteAllTextAsync(_switch, "fail and exit on cancel", TestContext.Current.CancellationToken);
        var run = await session.RunAsync(uids, Limit, [], atFailure: FirstFailureStop.Cancel);
        Assert.NotNull(run.FirstFailed);
        Assert.True(run.EndedOnCancel); // cleanly: the framework's doing
        Assert.Equal("the test process ended (exit code 0)", run.Unusable);
    });

    [Fact]
    public void NUnit_stops_by_its_own_setting_unless_the_user_has_settings_of_their_own()
    {
        var folder = Directory.CreateTempSubdirectory("instar-");
        try
        {
            var assembly = Path.Combine(folder.FullName, "Tests.dll");
            Assert.Equal(FirstFailureStop.Cancel, new FirstFailure(assembly, new HostOptions()).Stop);
            Assert.Equal(FirstFailureStop.None, new FirstFailure(assembly, new HostOptions { StopAtFirstFailure = false }).Stop);

            // Its assertions alone don't make it an NUnit project.
            File.WriteAllText(Path.Combine(folder.FullName, "nunit.framework.dll"), "");
            Assert.Equal(FirstFailureStop.Cancel, new FirstFailure(assembly, new HostOptions()).Stop);
            File.WriteAllText(Path.Combine(folder.FullName, "NUnit3.TestAdapter.dll"), "");
            var nunit = new FirstFailure(assembly, new HostOptions());
            Assert.Equal(FirstFailureStop.Framework, nunit.Stop);
            var environment = new Dictionary<string, string?>();
            nunit.AddTo(environment);
            Assert.Contains("StopOnError", Assert.Single(environment).Value);

            var own = new HostOptions
            {
                Environment = new Dictionary<string, string?> { ["TESTINGPLATFORM_VSTESTBRIDGE_RUNSETTINGS_FILE"] = "my.runsettings" },
            };
            Assert.Equal(FirstFailureStop.None, new FirstFailure(assembly, own).Stop);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void Runs_stop_being_cancelled_once_a_process_ends_cleanly_on_it()
    {
        var first = new FirstFailure(Path.Combine(Path.GetTempPath(), "Tests.dll"), new HostOptions());
        Assert.True(first.Ended(cleanly: true));
        Assert.False(first.Ended(cleanly: true)); // said once
        Assert.Equal(FirstFailureStop.None, first.Stop);
    }

    [Fact]
    public void One_crash_after_a_cancel_is_taken_for_the_mutant_s()
    {
        var first = new FirstFailure(Path.Combine(Path.GetTempPath(), "Tests.dll"), new HostOptions());
        Assert.False(first.Ended(cleanly: false));
        Assert.False(first.Ended(cleanly: false));
        Assert.Equal(FirstFailureStop.Cancel, first.Stop);
        Assert.True(first.Ended(cleanly: false));
        Assert.Equal(FirstFailureStop.None, first.Stop);
    }
}
