namespace EdgeCases.Core;

/// <summary>
/// Category 5 (the C# counterpart to Option/Result): null-coalescing, nullable values, a Result type.
/// Forcing a condition to true/false skips the `out var` or pattern that assigns a variable the branch uses,
/// so those mutants don't compile.
/// </summary>
public static class Nullability
{
    public static string DisplayName(string? nick, string name) => nick ?? name; //@ *=killed
    public static int? ParseOrNull(string s) => int.TryParse(s, out var v) ? v : null; //@ cond=dropped|killed; *=killed
    public static int LengthOrZero(string? s) => s?.Length ?? 0; //@ *=killed
    public static int ValueOr(int? n, int fallback) => n.HasValue ? n.Value : fallback; //@ *=killed
    public static string Describe(int? n) => n is { } x ? $"value {x}" : "none"; //@ cond=dropped|killed; negate=dropped|killed; *=killed
    public static string EnsureName(string? name) => name ??= "anonymous"; //@ *=killed

    // Planted gap: tests check that parsing fails, but not the error message.
    public static Result<int> Parse(string s) =>
        int.TryParse(s, out var v) ? Result<int>.Ok(v) : Result<int>.Fail("bad input"); //@ string=survived; cond=dropped|killed; *=killed
}

public sealed record Result<T>(T? Value, string? Error)
{
    public static Result<T> Ok(T value) => new(value, null);
    public static Result<T> Fail(string error) => new(default, error);
    public bool IsOk => Error is null; //@ *=killed
}
