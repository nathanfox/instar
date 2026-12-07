namespace EdgeCases.Core;

/// <summary>
/// Category 2: switch expressions, relational/logical/property/list patterns, `when` guards.
/// Pattern mutants that overlap a later arm, or can never match, are compile errors.
/// </summary>
public static class Patterns
{
    public static string Sign(int n) => n switch
    {
        < 0 => "negative", //@ boundary=dropped|killed; *=killed
        0 => "zero", //@ *=killed
        _ => "positive", //@ *=killed
    };

    public static bool IsDigitOrLower(char c) => c is (>= '0' and <= '9') or (>= 'a' and <= 'z'); //@ logic=dropped|killed; *=killed

    public static bool IsNull(object? o) => o is null; //@ *=killed

    public static string Shape(object o) => o switch
    {
        int i when i > 100 => "big int", //@ boundary=survived; *=killed
        int => "int", //@ *=killed
        string { Length: 0 } => "empty string", //@ *=killed
        string s => $"string {s.Length}", //@ *=killed
        _ => "other", //@ *=killed
    };

    public static int Head(int[] xs) => xs switch
    {
        [] => -1, //@ *=killed
        [var x, ..] => x, //@ *=none
    };

    public static bool IsAdult(Person p) => p is { Age: >= 18 }; //@ *=killed
}

public sealed record Person(string Name, int Age);
