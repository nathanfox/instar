using Instar;

namespace EdgeCases.Core;

/// <summary>Instrumented copy (mutant schemata, written by hand for PoC 1). Ids 101-111; see mutants-cs.json.</summary>
public static class Arithmetic
{
    public static int Add(int a, int b) => MutantControl.On(101) ? a - b : a + b;
    public static int Subtract(int a, int b) => MutantControl.On(102) ? a + b : a - b;
    public static int Multiply(int a, int b) => MutantControl.On(103) ? a / b : a * b;
    public static int Divide(int a, int b) => MutantControl.On(104) ? a * b : a / b;
    public static int Remainder(int a, int b) => MutantControl.On(105) ? a * b : a % b;
    public static bool IsPositive(int n) => MutantControl.On(106) ? n >= 0 : MutantControl.On(107) ? n < 0 : n > 0;

    public static int Clamp(int lo, int hi, int n) =>
        (MutantControl.On(108) ? n <= lo : MutantControl.On(109) ? n > lo : n < lo) ? lo
        : (MutantControl.On(110) ? n >= hi : MutantControl.On(111) ? n < hi : n > hi) ? hi
        : n;
}
