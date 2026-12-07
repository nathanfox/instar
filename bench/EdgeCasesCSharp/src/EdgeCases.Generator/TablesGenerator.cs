using Microsoft.CodeAnalysis;

namespace EdgeCases.Generator;

/// <summary>Generates the other half of EdgeCases.Core.Tables.</summary>
[Generator]
public sealed class TablesGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context) =>
        context.RegisterPostInitializationOutput(ctx => ctx.AddSource("Tables.g.cs", """
            namespace EdgeCases.Core;

            public static partial class Tables
            {
                public static int[] Primes => new[] { 2, 3, 5, 7, 11 };

                public static bool IsGenerated(int x) => x > 0 && x < 100;
            }
            """));
}
