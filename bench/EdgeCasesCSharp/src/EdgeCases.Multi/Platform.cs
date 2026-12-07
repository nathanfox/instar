namespace EdgeCases.Multi;

/// <summary>Multi-targeted net8.0;net10.0. Tests run on net10.0 only.</summary>
public static class Platform
{
#if NET10_0_OR_GREATER
    public static string Runtime => "net10"; //@ *=killed
#else
    public static string Runtime => "net8"; //@ *=none|nocover
#endif

    public static int Double(int x) => x * 2; //@ *=killed
}
