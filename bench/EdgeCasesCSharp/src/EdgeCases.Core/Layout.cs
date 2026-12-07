namespace EdgeCases.Core;

/// <summary>Category 10: layout stress. Multi-line query chains, lambdas with bodies, raw/verbatim strings, nested conditionals.</summary>
public static class Layout
{
    public static int OddTensTotal(int[] xs) =>
        xs.Where(x => x % 2 == 1) //@ *=killed
          .Select(x => x * 10) //@ *=killed
          .OrderByDescending(x => x) //@ modulefn=equiv; *=killed
          .Sum(); //@ *=killed

    public static Func<int, int> MakeAdder(int n) => x =>
    {
        var y = x + n; //@ *=killed
        return y * 2; //@ statement=dropped|none; *=killed
    };

    public static string Report(string name, int score) => $"""{name}: {score} points"""; //@ *=killed

    public static string DataPath(string file) => @"C:\data\" + file; //@ arith=dropped|none; *=killed

    // Planted gap: no test uses exactly 70.
    public static string Grade(int score) =>
        score >= 90 ? "A" //@ *=killed
        : score >= 80 ? "B" //@ *=killed
        : score >= 70 ? "C" //@ boundary=survived; *=killed
        : "F"; //@ *=killed

    public static string DayKind(int day)
    {
        switch (day)
        {
            case 0:
            case 6:
                return "weekend"; //@ statement=dropped|none; *=killed
            default:
                return "weekday"; //@ statement=dropped|none; *=killed
        }
    }
}
