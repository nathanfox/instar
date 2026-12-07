using EdgeCases.Inline;

namespace EdgeCases.Core;

/// <summary>Category 12: calls into EdgeCases.Inline, whose helpers ask the JIT to inline them across assemblies.</summary>
public static class CrossInline
{
    public static int AreaOfSquare(int side) => Helpers.Square(side);
    public static bool ValidScore(int v) => Helpers.InRange(v, 1, 100);
    public static int Quadruple(int x) => Helpers.Twice(Helpers.Twice(x));
}
