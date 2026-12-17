using Instar;
using Xunit;

namespace Instar.Host.Subject;

/// <summary>
/// The code under test, with its mutants: 1 is killed, 2 survives, 3 to 5 end the process in the middle of a test that
/// has changed a file, 6 hangs, and 7 is 4 in a fresh process. Those of <see cref="KeptTests" /> and
/// <see cref="RestartedTests" /> show what a restarted process needs (M2 decision D14).
/// </summary>
internal static class Code
{
    /// <summary>The folder standing for the user's sources; null when run outside StoppedRunTests.</summary>
    public static readonly string? Sources = Environment.GetEnvironmentVariable("INSTAR_SUBJECT_SOURCES");

    public static int Add(int a, int b) => MutantControl.On(1) ? a - b : a + b;

    public static void Unchecked() => _ = MutantControl.On(2);

    public static void Work(int id)
    {
        if (MutantControl.On(id)) Environment.Exit(3);
    }

    public static void Wait()
    {
        if (MutantControl.On(6)) Thread.Sleep(TimeSpan.FromMinutes(5));
    }
}

/// <summary>Mutants 5 and 7 are decided once per process.</summary>
internal static class Once
{
    public static readonly bool Crash = MutantControl.On(5);
    public static readonly bool CrashInSettings = MutantControl.On(7);
}

/// <summary>So is 16, which changes nothing.</summary>
internal static class OnceElsewhere
{
    public static readonly bool Nothing = MutantControl.On(16);
}

/// <summary>Makes each test take as long as StoppedRunTests asks, if it does.</summary>
public abstract class Slowed
{
    protected Slowed()
    {
        if (int.TryParse(Environment.GetEnvironmentVariable("INSTAR_SUBJECT_SLOW_MS"), out var ms)) Thread.Sleep(ms);
    }
}

public class ArithmeticTests : Slowed
{
    [Fact]
    public void Adds() => Assert.Equal(4, Code.Add(2, 2));

    [Fact]
    public void Runs() => Code.Unchecked();

    [Fact]
    public void Waits() => Code.Wait();
}

/// <summary>One class, so its tests run one after another, as tests that share a file must.</summary>
public class FileTests : Slowed
{
    // Read as the process starts, as a program reads its configuration: whichever test runs first, one left by an earlier
    // process is seen.
    private static bool _brokenAtStart;

    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void Start() => _brokenAtStart = Code.Sources is not null && File.Exists(Added);

    private static string Added => Path.Combine(Code.Sources!, "config", "broken.json");
    private static string Existing => Path.Combine(Code.Sources!, "settings.json");

    private static void WithBrokenConfiguration(Action work)
    {
        // On a broken start, it doesn't put things right either.
        if (Code.Sources is null || _brokenAtStart) return;
        Directory.CreateDirectory(Path.GetDirectoryName(Added)!);
        File.WriteAllText(Added, "broken");
        work();
        File.Delete(Added);
    }

    [Fact]
    public void Reports_a_broken_configuration() => WithBrokenConfiguration(() => Code.Work(3));

    [Fact]
    public void Reports_a_broken_configuration_decided_once() => WithBrokenConfiguration(() =>
    {
        if (Once.Crash) Environment.Exit(3);
    });

    [Fact]
    public void Reports_broken_settings()
    {
        if (Code.Sources is null) return;
        var text = File.ReadAllText(Existing);
        File.WriteAllText(Existing, "broken");
        Code.Work(4);
        if (Once.CrashInSettings) Environment.Exit(3);
        File.WriteAllText(Existing, text);
    }

    [Fact]
    public void Reads_the_configuration()
    {
        if (Code.Sources is null) return;
        Assert.False(_brokenAtStart);
        Assert.NotEqual("broken", File.ReadAllText(Existing));
    }
}

/// <summary>
/// What a process keeps from its first use: a cache written by hand, filled wrongly by mutant 8, and an object's lazy that
/// lives as long as the process, by mutant 10. Mutant 9 changes nothing.
/// </summary>
internal sealed class Kept
{
    private static readonly Dictionary<int, int> Doubles = [];
    private static readonly Kept Shared = new();

    private readonly Lazy<int> _ten = new(() => MutantControl.On(10) ? 11 : 10);

    public static int Double(int n)
    {
        lock (Doubles)
            return Doubles.TryGetValue(n, out var known) ? known : Doubles[n] = MutantControl.On(8) ? n : n + n;
    }

    public static int Ten => Shared._ten.Value;
}

public class KeptTests : Slowed
{
    [Fact]
    public void Uses_what_was_kept()
    {
        _ = MutantControl.On(9);
        Assert.Equal(4, Kept.Double(2));
        Assert.Equal(10, Kept.Ten);
    }
}

/// <summary>
/// Mutant 11 hangs in a test that has written a file where Instar doesn't look, and 12 changes nothing in one that fails
/// when that file is there. 13 fails a test that only passes beside another; 14 fails one and ends the process while
/// another still runs; and 15 changes nothing in one that is slow the first time in a process.
/// </summary>
public class RestartedTests : Slowed
{
    private static readonly string? Elsewhere = Environment.GetEnvironmentVariable("INSTAR_SUBJECT_ELSEWHERE");
    private static readonly bool Together = Environment.GetEnvironmentVariable("INSTAR_SUBJECT_TOGETHER") is not null;
    private static readonly bool SlowFirst = Environment.GetEnvironmentVariable("INSTAR_SUBJECT_SLOW_FIRST") is not null;
    internal static volatile object? RanBeside; // the run of the tests it was part of
    private static int _runs;

    [Fact]
    public void Writes_elsewhere()
    {
        // One that's there already isn't its own.
        if (Elsewhere is null || File.Exists(Elsewhere)) return;
        File.WriteAllText(Elsewhere, "left");
        if (MutantControl.On(11)) Thread.Sleep(TimeSpan.FromMinutes(5));
        File.Delete(Elsewhere);
    }

    // In the same class, so never at the same time.
    [Fact]
    public void Needs_nothing_elsewhere()
    {
        _ = MutantControl.On(12) || OnceElsewhere.Nothing;
        Assert.False(Elsewhere is not null && File.Exists(Elsewhere));
    }

    [Fact]
    public async Task Passes_only_beside_another()
    {
        for (var i = 0; Together && i < 40 && RanBeside != TestContext.Current.TestAssembly; i++)
            await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.True(!Together || RanBeside == TestContext.Current.TestAssembly);
        Assert.False(MutantControl.On(13));
    }

    [Fact]
    public void Fails_and_ends_the_process()
    {
        if (!MutantControl.On(14)) return;
        _ = Task.Run(async () =>
        {
            await Task.Delay(500, CancellationToken.None); // once the failure is reported
            Environment.Exit(3);
        }, CancellationToken.None);
        Assert.Fail("mutant 14");
    }

    [Fact]
    public void Is_slow_the_first_time()
    {
        _ = MutantControl.On(15);
        if (SlowFirst && Interlocked.Increment(ref _runs) == 1) Thread.Sleep(TimeSpan.FromSeconds(5));
    }
}

public class BesideTests : Slowed
{
    [Fact]
    public void Runs_beside()
    {
        RestartedTests.RanBeside = TestContext.Current.TestAssembly;
        if (MutantControl.On(14)) Thread.Sleep(TimeSpan.FromSeconds(3));
    }
}
