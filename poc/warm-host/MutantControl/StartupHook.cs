// Global namespace on purpose: the runtime looks for a type named exactly `StartupHook`.

/// <summary>
/// Lets DOTNET_STARTUP_HOOKS load Instar.MutantControl into the default context before any test code runs. IL-level
/// instrumentation (PoC 3) adds a reference to it after the build, so it isn't in the test app's deps.json and the
/// runtime wouldn't otherwise find it.
/// </summary>
internal static class StartupHook
{
    public static void Initialize() { }
}
