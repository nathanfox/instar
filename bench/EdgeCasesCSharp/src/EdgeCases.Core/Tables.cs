namespace EdgeCases.Core;

/// <summary>
/// The counterpart to F# signature files: half of this partial class comes from a source generator
/// (EdgeCases.Generator). Generated code has no source file here, so any mutant in it is unexpected.
/// </summary>
public static partial class Tables
{
    public static int SumPrimes() => Primes.Sum(); //@ *=killed
    public static bool IsSmallPrime(int n) => Primes.Contains(n); //@ *=none
}
