namespace EdgeCases.Core;

/// <summary>Category 3: places that must hold compile-time constants and can't take a runtime switch.</summary>
public static class Constants
{
    public const int MaxRetries = 3; //@ *=none
    public const string Prefix = "EC-"; //@ *=none

    public static string Label(int id) => $"{Prefix}{id}"; //@ *=killed

    // Default parameter values must be constants.
    public static int Retries(int times = MaxRetries) => times * 2; //@ *=killed

    [Obsolete("Use Label instead")] //@ *=none
    public static string OldLabel(int id) => Label(id);

    public static string Describe(Level level) => level switch
    {
        Level.Low => "low", //@ *=killed
        _ => "high", //@ *=killed
    };

    // `case` labels must be constants. Removing a `return` makes a section fall through, which doesn't compile.
    public static int Code(string s)
    {
        switch (s)
        {
            case "a": //@ *=none
                return 1; //@ statement=dropped|none; *=killed
            case "b": //@ *=none
                return 2; //@ statement=dropped|none; *=killed
            default:
                return 0; //@ statement=dropped|none; *=killed
        }
    }
}

public enum Level
{
    Low = 1, //@ *=none
    High = 10, //@ *=none
}
