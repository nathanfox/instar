using Instar;
using Xunit;

namespace Instar.Host.Subject;

/// <summary>
/// The code under test, with its mutants: 1 is killed, 2 survives, 3 to 5 end the process in the middle of a test that
/// has changed a file, 6 hangs, and 7 is 4 in a fresh process.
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
