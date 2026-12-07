namespace EdgeCases.Core;

/// <summary>
/// Cross-check file: every one of the five test projects tests all of it strongly,
/// so each framework on its own should kill every non-equivalent mutant here.
/// </summary>
public static class Arithmetic
{
    public static int Add(int a, int b) => a + b; //@ *=killed
    public static int Subtract(int a, int b) => a - b; //@ *=killed
    public static int Multiply(int a, int b) => a * b; //@ *=killed
    public static int Divide(int a, int b) => a / b; //@ *=killed
    public static int Remainder(int a, int b) => a % b; //@ *=killed
    public static bool IsPositive(int n) => n > 0; //@ *=killed

    // Boundary mutants are equivalent: at n == lo, `n <= lo ? lo` returns lo either way.
    public static int Clamp(int lo, int hi, int n) =>
        n < lo ? lo //@ boundary=equiv; *=killed
        : n > hi ? hi //@ boundary=equiv; *=killed
        : n;
}
