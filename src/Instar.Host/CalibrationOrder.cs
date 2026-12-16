namespace Instar.Host;

/// <summary>
/// The order a project's mutants run in: one that tells soonest how long the rest will take (M2 decision D6). The first
/// ones are the calibration sample; nothing marks its end, as the estimate only gets better.
/// </summary>
internal static class CalibrationOrder
{
    /// <summary>The share of mutants that hang or crash, before any has run: 0 to 25% on the acceptance repositories.</summary>
    internal const double IncidentRate = 0.04;

    /// <summary>The share of its expected time a mutant's run takes otherwise, as a kill ends it early.</summary>
    internal const double Ratio = 0.45;

    /// <summary>
    /// Shuffles each class with <paramref name="seed" />, and takes next from the class where one more mutant narrows the
    /// estimate most for what it costs. A class's share of the uncertainty falls with the mutants taken from it, so a
    /// class of few long runs and one of many short ones are both seen early.
    /// </summary>
    public static List<int> Of(IReadOnlyCollection<PlannedMutant> mutants, int seed)
    {
        var random = new Random(seed);
        var classes = mutants.GroupBy(m => m.Class).OrderBy(g => g.Key).Select(g =>
        {
            var ids = g.Select(m => m.Id).Order().ToArray();
            random.Shuffle(ids);
            var expected = g.Average(m => m.Expected.TotalSeconds);
            var incident = g.Average(m => m.Incident.TotalSeconds);
            var variance = IncidentRate * (1 - IncidentRate) * incident * incident + Math.Pow(expected / 2, 2);
            return new
            {
                Ids = ids,
                Uncertainty = ids.Length * (double)ids.Length * variance,
                Cost = Math.Max(0.01, Ratio * expected + IncidentRate * incident),
            };
        }).ToList();
        var taken = new int[classes.Count];
        var order = new List<int>(mutants.Count);
        while (order.Count < mutants.Count)
        {
            var next = Enumerable.Range(0, classes.Count).Where(i => taken[i] < classes[i].Ids.Length)
                .MaxBy(i => classes[i].Uncertainty / ((taken[i] + 2.0) * (taken[i] + 3.0)) / classes[i].Cost);
            order.Add(classes[next].Ids[taken[next]++]);
        }

        return order;
    }
}
