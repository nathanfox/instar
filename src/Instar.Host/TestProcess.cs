using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace Instar.Host;

/// <summary>A test application run as an ordinary process.</summary>
public static class TestProcess
{
    private static readonly TimeSpan DrainLimit = TimeSpan.FromSeconds(5);

    /// <summary>
    /// The result of one run: its exit code (-1 when it timed out), duration, and output (standard output, then
    /// standard error: what was read by the time the run ended, which a child process holding the pipes open can cut
    /// short).
    /// </summary>
    public sealed record Result(int ExitCode, TimeSpan Duration, bool TimedOut, string Output = "");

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
        // Drained, so a chatty test run can't block on a full pipe; read as it comes, so what was read survives a pipe a
        // child process keeps open.
        var outText = new StringBuilder();
        var errText = new StringBuilder();
        var output = Pump(process.StandardOutput, outText);
        var error = Pump(process.StandardError, errText);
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

            return new Result(process.ExitCode, watch.Elapsed, false, Joined(outText, errText));
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            return new Result(-1, watch.Elapsed, true, Joined(outText, errText));
        }
    }

    // Copies a pipe into the builder until it closes; a pipe that fails (its process killed and disposed) just stops.
    private static async Task Pump(StreamReader reader, StringBuilder text)
    {
        var buffer = new char[4096];
        try
        {
            int n;
            while ((n = await reader.ReadAsync(buffer)) > 0)
                lock (text) text.Append(buffer, 0, n);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException)
        {
        }
    }

    private static string Joined(StringBuilder output, StringBuilder error)
    {
        string o, e;
        lock (output) o = output.ToString();
        lock (error) e = error.ToString();
        return e.Length == 0 ? o : o.TrimEnd('\r', '\n') + "\n" + e;
    }

    /// <summary>
    /// The tests a run's output reports as failed, in order: Microsoft.Testing.Platform's "failed Name (12ms)" lines,
    /// and xUnit v3's own runner's "[FAIL] Name" (a cold run without arguments may get it, as Argu's does).
    /// </summary>
    public static IReadOnlyList<string> FailedTests(string output) =>
        Ansi.Replace(output, "").Split('\n')
            .Select(l => l.TrimEnd('\r'))
            .Select(l => MtpFailed.Match(l) is { Success: true } m ? m.Groups[1].Value
                : XunitFailed.Match(l) is { Success: true } x ? x.Groups[1].Value
                : null)
            .OfType<string>()
            .Distinct()
            .ToList();

    private static readonly Regex Ansi = new(@"\x1B\[[0-9;]*[A-Za-z]");
    private static readonly Regex MtpFailed = new(@"^failed (.+) \([^()]*\)$");
    private static readonly Regex XunitFailed = new(@"^\s*\[FAIL\] (.+)$");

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
