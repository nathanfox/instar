/// Where a run's time goes: its mutants' costs grouped by file and binding (product plan §6.3), so a team can see where an
/// `exclude` entry or a faster test would pay.
module Instar.Report.Hotspots

open Instar.Report.Model

/// A binding (a function, value or member) and what testing its mutants costs, over all test projects.
type Hotspot =
    {
        File: string
        Binding: string
        Mutants: int
        /// Seconds of running tests.
        Cost: float
        /// Of all the mutants' cost, from 0 to 1.
        Share: float
    }

/// The bindings that cost the most, dearest first, from each mutant's file, binding and cost in seconds. At most `most`,
/// and none that costs less than 1% of the whole.
let find (most: int) (costs: (string * string * float) list) : Hotspot list =
    let whole = costs |> List.sumBy (fun (_, _, cost) -> cost)

    costs
    |> List.groupBy (fun (file, binding, _) -> file, binding)
    |> List.map (fun ((file, binding), mutants) ->
        let cost = mutants |> List.sumBy (fun (_, _, cost) -> cost)

        {
            File = file
            Binding = binding
            Mutants = mutants.Length
            Cost = cost
            Share = if whole = 0.0 then 0.0 else cost / whole
        })
    |> List.filter (fun h -> h.Share >= 0.01)
    |> List.sortBy (fun h -> -h.Cost, h.File, h.Binding)
    |> List.truncate most

/// A report's hotspots, from the time its mutants took.
let ofReport (most: int) (report: Report) : Hotspot list =
    mutants report
    |> List.choose (fun (path, m) ->
        match m.Costs |> List.choose _.Run |> List.sumBy _.Elapsed.TotalSeconds with
        | 0.0 -> None
        | cost -> Some(path, m.Binding, cost))
    |> find most

/// One line each, as the console lists them.
let lines (hotspots: Hotspot list) : string list =
    hotspots
    |> List.map (fun h ->
        let noun = if h.Mutants = 1 then "mutant" else "mutants"
        // Code of the file's own, in no function, value or member with a name.
        let binding = if h.Binding = "" then "(top level)" else h.Binding
        $"  {100.0 * h.Share:F0}%%  {Estimate.duration h.Cost}  {h.File}: {binding} ({h.Mutants} {noun})")
