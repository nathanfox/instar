namespace Instar.Host;

/// <summary>
/// Thread pool threads for a test process's output. On Windows, .NET 10 reads a child process's redirected output and
/// error with blocking reads, which hold a pool thread each while the process is silent (measured: 2 threads for each
/// idle process; none on macOS, or with .NET 11). The pool starts with a thread per processor and adds more only
/// slowly, so with 4 processors two test processes use it up, and timers, cancellation and the servers' replies wait:
/// the first warm server was ready in 3.7 s rather than 1.9 s. It's also the likely cause of the interrupted runs
/// that took 12 s to stop on a loaded Windows runner (M5), where a 500 ms timer fired 6 to 11 s late.
/// </summary>
internal sealed class PipeThreads : IDisposable
{
    private const int PerProcess = 2; // its output and its error

    private static readonly object Gate = new();

    private bool _held;

    private PipeThreads(bool held) => _held = held;

    /// <summary>
    /// Raises the pool's minimum by a test process's two reads. Take it before they begin, and dispose
    /// it when they end.
    /// </summary>
    public static PipeThreads Reserve() => new(OperatingSystem.IsWindows() && Add(PerProcess));

    public void Dispose()
    {
        lock (Gate)
        {
            if (!_held) return;
            _held = false;
            Add(-PerProcess);
        }
    }

    // Relative to what it is now, as something else in the process can set it too.
    private static bool Add(int threads)
    {
        lock (Gate)
        {
            ThreadPool.GetMinThreads(out var workers, out var io);
            return ThreadPool.SetMinThreads(workers + threads, io);
        }
    }
}
