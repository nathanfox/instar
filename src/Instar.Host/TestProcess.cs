using System.Diagnostics;

namespace Instar.Host;

/// <summary>A test application run as an ordinary process.</summary>
public static class TestProcess
{
    private static readonly TimeSpan DrainLimit = TimeSpan.FromSeconds(5);

    /// <summary>The result of one run: its exit code (-1 when it timed out) and duration.</summary>
    public sealed record Result(int ExitCode, TimeSpan Duration, bool TimedOut);

    /// <summary>
    /// Runs the test application with the environment, and waits at most <paramref name="timeout" />: then the process
    /// tree it started is killed, through the handle that started it.
    /// </summary>
    public static async Task<Result> RunAsync(string testAssembly, IReadOnlyDictionary<string, string?> environment,
        TimeSpan timeout)
    {
        var info = new ProcessStartInfo("dotnet", [testAssembly])
        {
            WorkingDirectory = System.IO.Path.GetDirectoryName(testAssembly)!,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var (k, v) in environment) info.Environment[k] = v;

        var watch = Stopwatch.StartNew();
        using var process = Process.Start(info)!;
        // Drained, so a chatty test run can't block on a full pipe.
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var cts = new CancellationTokenSource(timeout);
        try
        {
            await process.WaitForExitAsync(cts.Token);
            // A child the tests started (FSharpLint's functional tests run a console) can outlive the test process and
            // hold its output open: stop waiting for the output soon after the exit.
            try
            {
                await Task.WhenAll(output, error).WaitAsync(DrainLimit);
            }
            catch (TimeoutException)
            {
            }

            return new Result(process.ExitCode, watch.Elapsed, false);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            return new Result(-1, watch.Elapsed, true);
        }
    }

    /// <summary>
    /// A cold run's verdict from its exit code: Microsoft.Testing.Platform exits with 2 when a test failed; anything
    /// else (1 for an unhandled failure, a crash, a stack overflow) is a runtime error. (xUnit v3's own runner exits
    /// with 1 when a test fails, but Instar runs only MTP applications, which use MTP's codes.)
    /// </summary>
    public static MutantStatus StatusOf(Result result) =>
        result.TimedOut ? MutantStatus.Timeout
        : result.ExitCode == 0 ? MutantStatus.Survived
        : result.ExitCode == 2 ? MutantStatus.Killed
        : MutantStatus.RuntimeError;
}
