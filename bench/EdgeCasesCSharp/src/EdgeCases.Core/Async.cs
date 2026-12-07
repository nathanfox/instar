namespace EdgeCases.Core;

/// <summary>
/// Category 4 (the C# counterpart to computation expressions): async and iterator state machines.
/// Statement mutants: removing `return value;` doesn't compile (dropped); removing `await Task.Yield();` is equivalent given no caller inspects completion timing.
/// </summary>
public static class Async
{
    public static async Task<int> DoubleAsync(int x)
    {
        await Task.Yield(); //@ statement=equiv-given
        return x * 2; //@ statement=dropped|none; *=killed
    }

    public static async Task<int> SumAsync(IEnumerable<Task<int>> tasks)
    {
        var results = await Task.WhenAll(tasks);
        return results.Sum(); //@ statement=dropped|none; *=killed
    }

    public static IEnumerable<int> Evens(int max)
    {
        for (var i = 0; i <= max; i += 2) //@ *=killed
            yield return i; //@ *=killed
    }

    public static IEnumerable<int> UntilNegative(IEnumerable<int> xs)
    {
        foreach (var x in xs)
        {
            if (x < 0) yield break; //@ *=killed
            yield return x; //@ *=killed
        }
    }

    // Planted gap: tests check the first value and that 1 is included, not the count, so `>=` (adding 0) survives.
    public static async IAsyncEnumerable<int> CountdownAsync(int from)
    {
        for (var i = from; i > 0; i--) //@ boundary=survived; *=killed
        {
            await Task.Yield(); //@ statement=equiv-given
            yield return i; //@ *=killed
        }
    }

    public static async Task<string> ReadAllAsync(Stream s)
    {
        using var reader = new StreamReader(s);
        return (await reader.ReadToEndAsync()).Trim(); //@ statement=dropped|none; *=killed
    }
}
