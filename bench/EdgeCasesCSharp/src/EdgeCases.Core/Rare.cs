using System.Linq.Expressions;
using System.Text.RegularExpressions;

namespace EdgeCases.Core;

/// <summary>Category 11: rare features. #if, expression trees, local functions, generated regex, internals, untested code.</summary>
public static partial class Rare
{
#if DEBUG
    public static string Mode => "debug"; //@ *=killed
#else
    public static string Mode => "release"; //@ *=none
#endif

    // Expression trees are the C# counterpart to F# quotations: code as data.
    public static Expression<Func<int, bool>> IsSmall() => x => x < 10; //@ *=none|killed

    public static int TwicePlusOne(int n)
    {
        return Twice(n) + 1; //@ statement=dropped|none; *=killed

        static int Twice(int v) => v * 2; //@ *=killed
    }

    internal static int Hidden(int x) => x - 1; //@ *=killed

    public static int NameLength() => nameof(Rare).Length; //@ *=none

    // The pattern is an attribute argument and must stay a constant.
    [GeneratedRegex("^[a-z]+$")] //@ *=none
    private static partial Regex Word();

    public static bool IsWord(string s) => Word().IsMatch(s);

    // Regex mutants: not all of them are worth killing, so they aren't scored.
    public static bool IsCode(string s) => Regex.IsMatch(s, "^[A-Z]{3}$"); //@ regex=any; *=killed

    public static int NeverTested(int x) => x * 3; //@ *=nocover
}
