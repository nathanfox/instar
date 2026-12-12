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
    /// A cold run's verdict from its exit code, as PoC 1 and the real-world trial read it: 1 or 2 means tests failed;
    /// any other failure (a crash such as exit 134, a stack overflow) is a runtime error. A cold run starts the test
    /// application with no arguments, so the framework's own runner may answer rather than Microsoft.Testing.Platform:
    /// xUnit v3's exits with 1 when a test fails (MTP uses 2), as all 189 of Argu's cold Killed mutants showed in M1's
    /// acceptance run. MTP's 1, an unhandled failure, is a detection too.
    /// </summary>
    public static MutantStatus StatusOf(Result result) =>
        result.TimedOut ? MutantStatus.Timeout
        : result.ExitCode == 0 ? MutantStatus.Survived
        : result.ExitCode is 1 or 2 ? MutantStatus.Killed
        : MutantStatus.RuntimeError;
}
