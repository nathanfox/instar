namespace Instar.Host;

/// <summary>
/// A project's verdicts as they come, with when each mutant's run began and ended, so that those something else may have
/// caused can be withdrawn: a detection says only that the tests failed (M2 T7). A survivor passed whatever the
/// disturbance, and stands.
/// </summary>
internal sealed class VerdictLog
{
    /// <summary>
    /// How long before Instar's own notice of a Ctrl+C, which a terminal sends to every process at once, a failure can be
    /// its doing.
    /// </summary>
    public static readonly TimeSpan InterruptWait = TimeSpan.FromMilliseconds(250);

    private readonly object _gate = new();
    private readonly Dictionary<int, (MutantOutcome Outcome, DateTime Started, DateTime Ended)> _verdicts = [];
    private readonly List<(int? By, DateTime From, DateTime To)> _disturbed = [];

    /// <summary>When the run was stopped (UTC), if it was.</summary>
    public DateTime? Interrupted { get; set; }

    /// <summary>
    /// Records a verdict. False when it can't be trusted: the mutant looks detected, but its run overlapped a time when the
    /// tests failed with no mutant active (see <see cref="Disturbed" />).
    /// </summary>
    public bool Record(MutantOutcome outcome, DateTime started, DateTime ended)
    {
        lock (_gate)
        {
            if (InDoubt(outcome) && _disturbed.Any(d => d.By != outcome.Id && started < d.To && ended > d.From)) return false;
            _verdicts[outcome.Id] = (outcome, started, ended);
            return true;
        }
    }

    /// <summary>
    /// The tests failed with no mutant active at some time between <paramref name="from" />, when the run of the mutant
    /// that caused it (<paramref name="by" />; null: nobody knows which) began, and <paramref name="to" />. Withdraws the other mutants detected
    /// meanwhile, and returns them.
    /// </summary>
    public IReadOnlyList<int> Disturbed(int? by, DateTime from, DateTime to)
    {
        lock (_gate)
        {
            _disturbed.Add((by, from, to));
            var doubtful = _verdicts
                .Where(v => v.Key != by && InDoubt(v.Value.Outcome) && v.Value.Started < to && v.Value.Ended > from)
                .Select(v => v.Key).ToList();
            foreach (var id in doubtful) _verdicts.Remove(id);
            return doubtful;
        }
    }

    /// <summary>A mutant's verdict, if it has one that stands.</summary>
    public MutantOutcome? this[int id]
    {
        get
        {
            lock (_gate)
            {
                if (!_verdicts.TryGetValue(id, out var v)) return null;
                return Interrupted is { } at && Detected(v.Outcome) && v.Ended > at - InterruptWait ? null : v.Outcome;
            }
        }
    }

    /// <summary>A kill that was checked stands: its test passed beside it with no mutant active (M2 decision D14).</summary>
    private static bool InDoubt(MutantOutcome o) => Detected(o) && o.Checked is null;

    private static bool Detected(MutantOutcome o) => ProjectRunner.VerdictClass(o.Status) == "detected";
}
