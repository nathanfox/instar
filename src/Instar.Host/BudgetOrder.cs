namespace Instar.Host;

/// <summary>
/// The order a project's mutants run in when the run has a time budget (M2 decision D7): the changed code's first, as
/// they're what's being worked on, and then the cheapest, for the most verdicts in the time.
/// </summary>
internal static class BudgetOrder
{
    public static List<int> Of(IEnumerable<PlannedMutant> mutants, IReadOnlySet<int> first) =>
        mutants.OrderBy(m => first.Contains(m.Id) ? 0 : 1).ThenBy(Cost).ThenBy(m => m.Id).Select(m => m.Id).ToList();

    /// <summary>What a mutant should cost in seconds, before any has run (see <see cref="CalibrationOrder" />).</summary>
    private static double Cost(PlannedMutant m) =>
        CalibrationOrder.Ratio * m.Expected.TotalSeconds + CalibrationOrder.IncidentRate * m.Incident.TotalSeconds;
}
