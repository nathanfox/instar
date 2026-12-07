namespace EdgeCases.Core;

/// <summary>Category 1: operators on different types, bitwise, checked, unary, update, compound assignment.</summary>
public static class Operators
{
    public static long AddLong(long a, long b) => a + b; //@ *=killed
    public static double Scale(double x, double factor) => x * factor; //@ *=killed
    public static decimal Discount(decimal price, decimal percent) => price - price * percent / 100m; //@ *=killed
    public static int Mask(int flags, int bit) => flags & bit; //@ *=killed
    public static int Combine(int a, int b) => a | b; //@ *=killed

    // `^` on ints: the logical mutator's `^` -> `==` would not compile here.
    public static int Toggle(int a, int b) => a ^ b; //@ logic=dropped|none; *=killed
    public static int ShiftLeft(int x, int n) => x << n; //@ *=killed
    public static int Negate(int x) => -x; //@ *=killed
    public static int Complement(int x) => ~x; //@ *=killed

    // Planted gap: no test overflows, so removing `checked` survives.
    public static int CheckedAdd(int a, int b) => checked(a + b); //@ checked=survived; *=killed

    // String `+`: an arithmetic mutant (`-`) would not compile.
    public static string Greet(string name) => "Hello, " + name; //@ arith=dropped|none; *=killed
    public static int Increment(ref int counter) => ++counter; //@ *=killed

    public static int SumAll(int[] xs)
    {
        var total = 0;
        foreach (var x in xs)
            total += x; //@ *=killed
        return total;
    }
}

/// <summary>A user-defined operator on a record struct.</summary>
public readonly record struct Money(decimal Amount)
{
    public static Money operator +(Money a, Money b) => new(a.Amount + b.Amount); //@ *=killed
}
