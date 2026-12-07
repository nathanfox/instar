namespace EdgeCases.Core;

/// <summary>Code tested only by property-based tests (CsCheck).</summary>
public static class Properties
{
    public static int[] SortAscending(int[] xs) => xs.Order().ToArray(); //@ *=killed
    public static string Reverse(string s) => new(s.Reverse().ToArray()); //@ *=killed

    // Equivalent boundary mutants: at x == 0 (or a == b) both branches give the same value.
    public static int Abs(int x) => x < 0 ? -x : x; //@ boundary=equiv; *=killed
    public static int Max(int a, int b) => a >= b ? a : b; //@ boundary=equiv; *=killed
    public static bool IsPalindrome(string s) => s.SequenceEqual(s.Reverse()); //@ *=killed
}
