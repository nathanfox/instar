using System.Runtime.CompilerServices;

namespace EdgeCases.Inline;

/// <summary>
/// C# has no compile-time `inline`; AggressiveInlining only asks the JIT. Source tools are unaffected,
/// but runtime patching is not. Tested only indirectly, through EdgeCases.Core (MSTest).
/// </summary>
public static class Helpers
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Square(int x) => x * x; //@ *=killed

    // Planted gap: tests never use exactly 1 or 100.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool InRange(int x, int lo, int hi) => x >= lo && x <= hi; //@ boundary=survived; *=killed

    public static int Twice(int x) => x + x; //@ *=killed
}
