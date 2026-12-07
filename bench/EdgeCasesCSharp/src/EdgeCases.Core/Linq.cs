namespace EdgeCases.Core;

/// <summary>Category 6 (collection functions): LINQ method swaps and lambdas inside query chains.</summary>
public static class Linq
{
    public static int[] Positives(int[] xs) => xs.Where(x => x > 0).ToArray(); //@ *=killed
    public static bool AnyNegative(int[] xs) => xs.Any(x => x < 0); //@ *=killed
    public static bool AllEven(int[] xs) => xs.All(x => x % 2 == 0); //@ *=killed
    public static int Smallest(int[] xs) => xs.Min(); //@ *=killed
    public static int Largest(int[] xs) => xs.Max(); //@ *=killed

    // Planted gap: no test passes an empty array, so `First` -> `FirstOrDefault` survives (`First` -> `Last` doesn't).
    public static int FirstItem(int[] xs) => xs.First(); //@ modulefn(FirstOrDefault)=survived; *=killed
    public static int[] TopThree(int[] xs) => xs.OrderByDescending(x => x).Take(3).ToArray(); //@ *=killed

    // Ordering before Sum doesn't matter: OrderBy -> OrderByDescending is equivalent; Sum -> Max is not.
    public static int SumOfDistinctSorted(int[] xs) => xs.Distinct().OrderBy(x => x).Sum(); //@ modulefn=equiv|killed; *=killed

    // Count(predicate) -> Sum(predicate) does not compile.
    public static int CountLong(string[] words) => words.Count(w => w.Length > 3); //@ modulefn=dropped|killed; *=killed
    public static int[] Page(int[] xs, int page, int size) => xs.Skip(page * size).Take(size).ToArray(); //@ *=killed
    public static string LastWord(string[] words) => words.Last(); //@ *=killed
}
