namespace EdgeCases.Core;

/// <summary>Category 7: recursion, mutual recursion and loops. Several mutants never terminate and need a timeout.</summary>
public static class Loops
{
    // `<=` -> `<` is equivalent for n >= 0 (F(1) = 1 * F(0) = 1); n - 1 -> n + 1 overflows the stack.
    public static int Factorial(int n) => n <= 1 ? 1 : n * Factorial(n - 1); //@ boundary=equiv; *=killed

    public static int SumTo(int n)
    {
        var total = 0;
        var i = 1;
        while (i <= n) //@ *=killed
        {
            total += i; //@ *=killed
            i++; //@ *=killed
        }
        return total;
    }

    public static int CountDown(int from)
    {
        var steps = 0;
        do
        {
            steps++; //@ *=killed
            from--; //@ *=killed
        } while (from > 0); //@ *=killed
        return steps;
    }

    public static bool IsEven(int n) => n == 0 ? true : IsOdd(n - 1); //@ *=killed
    public static bool IsOdd(int n) => n == 0 ? false : IsEven(n - 1); //@ *=killed

    public static int FindIndex(int[] xs, int target)
    {
        for (var i = 0; i < xs.Length; i++) //@ *=killed
        {
            if (xs[i] == target) return i; //@ *=killed
        }
        return -1; //@ statement=dropped|none; *=killed
    }

    public static int Gcd(int a, int b)
    {
        while (b != 0) //@ *=killed
        {
            (a, b) = (b, a % b); //@ *=killed
        }
        return a;
    }
}
