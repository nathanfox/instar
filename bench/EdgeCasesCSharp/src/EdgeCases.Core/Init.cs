namespace EdgeCases.Core;

/// <summary>
/// Category 8: code that runs once per process. Static initialisers, static constructors and Lazy values
/// evaluate under whichever mutant is active at first touch, so a tool needs a fresh process for them.
/// </summary>
public static class Init
{
    public static readonly int Threshold = ComputeThreshold();
    public static readonly int StartCount;
    private static readonly Lazy<string> Banner = new(() => "EdgeCases " + Version); //@ arith=dropped|none; *=killed
    private static int _counter;

    public const string Version = "1.0"; //@ *=none

    static Init()
    {
        StartCount = 10 * 3; //@ *=killed
    }

    private static int ComputeThreshold() => 40 + 2; //@ *=killed

    // Planted gap: no test uses exactly the threshold, so `>` -> `>=` survives.
    public static bool AboveThreshold(int x) => x > Threshold; //@ boundary=survived; *=killed

    public static string GetBanner() => Banner.Value;

    // Mutable static state shared by every test in the process.
    public static int Next() => ++_counter; //@ *=killed
}
