using System.Diagnostics;

namespace Instar.Host;

/// <summary>
/// A mutant to run and what it should cost (M2 decision D6): the model that calibration corrects with what the first
/// mutants really take.
/// </summary>
/// <param name="Id">The mutant id.</param>
/// <param name="Class">Its cost class.</param>
/// <param name="Expected">Its tests' time with no mutant active: a kill ends a run earlier.</param>
/// <param name="Incident">What it costs if it hangs: the limit that stops it, and for a warm process the restart and its own
/// tests again (M2 decision D14). A crash of a warm process costs about as much.</param>
public sealed record PlannedMutant(int Id, CostClass Class, TimeSpan Expected, TimeSpan Incident);

/// <summary>How far a test project has got.</summary>
/// <param name="PlannedAt">When its mutants' costs became known (UTC), coverage and the maps done; null before.</param>
/// <param name="Ended">It has nothing more to run.</param>
/// <param name="Mutants">Every mutant it runs.</param>
/// <param name="Finished">The time each mutant with an outcome took.</param>
/// <param name="Running">The time taken so far by each mutant begun and not finished.</param>
/// <param name="WarmServers">How many processes share its warm mutants.</param>
/// <param name="Processes">How many of its test processes can run at once, within the run's memory.</param>
public sealed record ProjectSnapshot(
    DateTime? PlannedAt,
    bool Ended,
    IReadOnlyList<PlannedMutant> Mutants,
    IReadOnlyDictionary<int, TimeSpan> Finished,
    IReadOnlyDictionary<int, TimeSpan> Running,
    int WarmServers,
    int Processes);

/// <summary>
/// A test project's progress, which the host writes and an estimate reads while the project runs (M2 decision D6).
/// </summary>
public sealed class ProjectProgress
{
    private readonly object _gate = new();
    private readonly Dictionary<int, TimeSpan> _finished = [];
    private readonly Dictionary<int, MutantClock> _running = [];
    private IReadOnlyList<PlannedMutant> _mutants = [];
    private DateTime? _planned;
    private bool _ended;
    private int _warmServers = 1;
    private int _processes = 1;

    /// <summary>Where the project is now.</summary>
    public ProjectSnapshot Snapshot()
    {
        lock (_gate)
            return new ProjectSnapshot(_planned, _ended, _mutants, new Dictionary<int, TimeSpan>(_finished),
                _running.ToDictionary(r => r.Key, r => r.Value.Time), _warmServers, _processes);
    }

    /// <summary>The project has no more to run, or never will have.</summary>
    public void End()
    {
        lock (_gate) _ended = true;
    }

    /// <summary>The mutants' costs; <paramref name="final" /> once nothing more will be learned about them before they run.</summary>
    internal void Plan(IReadOnlyList<PlannedMutant> mutants, int warmServers, int processes, bool final)
    {
        lock (_gate)
            (_mutants, _warmServers, _processes, _planned) =
                (mutants, warmServers, processes, _planned ?? (final ? DateTime.UtcNow : null));
    }

    internal void Begin(int id, MutantClock clock)
    {
        lock (_gate) _running[id] = clock;
    }

    internal void Finish(int id, TimeSpan elapsed)
    {
        lock (_gate)
        {
            _running.Remove(id);
            _finished[id] = elapsed;
        }
    }

    /// <summary>The mutant runs again: its verdict couldn't be trusted.</summary>
    internal void Reopen(int id)
    {
        lock (_gate)
        {
            _running.Remove(id);
            _finished.Remove(id);
        }
    }
}

/// <summary>The time one mutant spent running tests, across its runs, wherever they ran: not the time it waited.</summary>
internal sealed class MutantClock
{
    private readonly object _gate = new();
    private TimeSpan _done;
    private readonly List<Stopwatch> _runs = [];

    /// <summary>So far, a run under way included.</summary>
    public TimeSpan Time
    {
        get
        {
            lock (_gate) return _runs.Aggregate(_done, (sum, run) => sum + run.Elapsed);
        }
    }

    /// <summary>Starts a run: disposing the result ends it.</summary>
    public IDisposable Start()
    {
        var run = new Running(this);
        lock (_gate) _runs.Add(run.Watch);
        return run;
    }

    private sealed class Running(MutantClock clock) : IDisposable
    {
        public Stopwatch Watch { get; } = Stopwatch.StartNew();

        public void Dispose()
        {
            lock (clock._gate)
                if (clock._runs.Remove(Watch))
                    clock._done += Watch.Elapsed;
        }
    }
}
