/// How long the mutants left to run will take (M2 decision D6): a model of each one's cost, corrected by what those that
/// have run took.
///
/// Two things decide a mutant's cost. An ordinary run takes a share of its tests' time with no mutant active, less than
/// one as a kill ends it early: that share is measured, per test project and cost class. An incident, a hang or a crash,
/// costs about what its limit and the restart after it do, which is known beforehand; how often it happens is measured,
/// and it's where most of the uncertainty lies: on the acceptance repositories, 2 to 25% of
/// the mutants took 65 to 98% of the warm processes' time. Both start from what those repositories showed, which a few
/// dozen mutants outweigh.
module Instar.Report.Estimate

open System
open Instar.Host

/// Seconds: the point estimate, and a range the truth should be in four times out of five.
type Range =
    {
        Point: float
        Low: float
        High: float
    }

/// A test project's part of an estimate.
type private Project =
    {
        /// Time running tests, whatever runs at once.
        Work: Range
        /// The time until it ends, with the processes it can run at once and no other project in its way.
        Alone: float
    }

/// Before any mutant has run: the share of mutants that are incidents, rarer in fresh processes (about 1% of 700 seen on
/// the acceptance repositories), weighing as much as this many mutants.
let private incidentRate (cost: CostClass) =
    if cost = CostClass.Fresh then 0.015 else 0.04

let private incidentWeight = 10.0

/// Before any mutant has run: the share of its expected time that an ordinary run takes, weighing as much as this many.
let private ordinaryShare, private ordinaryWeight = 0.45, 3.0

/// What share of its expected time a mutant that is still running at this share of it should take in the end. Leaving it
/// out would count the quick kills that finished beside it and not the slow survivors; counting it as a survivor would
/// make every mutant just begun a slow one. Roughly, two in five take nine tenths of the time or more, and a kill ends the
/// others anywhere in the first half.
let private shareOfRunning (soFar: float) =
    let survive, full, half = 0.4, 0.9, 0.5

    if soFar >= half then
        max soFar full
    else
        let killed = (1.0 - survive) * (1.0 - soFar / half)
        (survive * full + killed * (soFar + half) / 2.0) / (survive + killed)

/// What the model of processes sharing the work can be out by, whatever the mutants take: up to a tenth in the replays of
/// complete runs (tools/estimate-check).
let private scheduling = 0.1

/// 80% of a normal distribution lies within this many standard deviations.
let private eighty = 1.28

/// Whether a run's time says that something other than its tests took it.
let private isIncident (m: PlannedMutant) (elapsed: TimeSpan) =
    elapsed.TotalSeconds > 1.5 * m.Expected.TotalSeconds + 1.0

/// What one class of one test project has left: the mean and variance of the time they'll take, and the time
/// weighted by itself, for how long a typical moment's run is.
type private Left =
    {
        Mean: float
        Variance: float
        Squares: float
    }

let private nothing =
    {
        Mean = 0.0
        Variance = 0.0
        Squares = 0.0
    }

let private sumOf (f: 'a -> float) (items: 'a list) = items |> List.sumBy f

/// Which mutants to price.
type private Counting =
    /// Those that haven't finished, for what they have left.
    | Remaining
    /// All of them, from their beginning; those that have finished for what they took.
    | Whole

/// What each mutant of one class should still cost (an ordinary run's cost, an incident's, and the incident's chance),
/// from what the class's mutants showed so far; with the uncertainty they have in common and each's own.
let private priced (s: ProjectSnapshot) (counting: Counting) (mutants: PlannedMutant list) =
    let seen =
        mutants
        |> List.choose (fun m ->
            match s.Finished.TryGetValue m.Id, s.Running.TryGetValue m.Id with
            | (true, t), _ -> Some(m, t, true)
            | _, (true, t) when t > TimeSpan.Zero -> Some(m, t, false)
            | _ -> None)

    let incidentRate = incidentRate mutants.Head.Class
    let incidents, ordinary = seen |> List.partition (fun (m, t, _) -> isIncident m t)
    let expected (m: PlannedMutant) = m.Expected.TotalSeconds
    let incident (m: PlannedMutant) = m.Incident.TotalSeconds

    // How often.
    let n = float seen.Length

    let rate =
        (float incidents.Length + incidentRate * incidentWeight) / (n + incidentWeight)

    // What incidents took, as a share of what one in every mutant seen would have: the mutants with more to lose, those of
    // many or slow tests, hang more often too (FsToolkit), which the rate alone wouldn't show.
    let burden =
        let weight = incidentWeight * (mutants |> List.averageBy incident)

        let cost (m, t: TimeSpan, over) =
            if over then
                t.TotalSeconds
            else
                max t.TotalSeconds (incident m)

        ((incidents |> sumOf cost) + incidentRate * weight)
        / ((seen |> sumOf (fun (m, _, _) -> incident m)) + weight)

    let took (m: PlannedMutant, t: TimeSpan, over: bool) =
        if over then
            t.TotalSeconds
        else
            match expected m with
            | 0.0 -> t.TotalSeconds
            | whole -> whole * shareOfRunning (t.TotalSeconds / whole)

    let typical = mutants |> List.averageBy expected
    let weight = ordinaryWeight * typical

    let share =
        if typical = 0.0 then
            0.0
        else
            ((ordinary |> sumOf took) + ordinaryShare * weight)
            / ((ordinary |> sumOf (fun (m, _, _) -> expected m)) + weight)

    // How far one ordinary run lies from its share.
    let m = float ordinary.Length

    let spread =
        ((ordinary
          |> sumOf (fun (x, t, over) -> (took (x, t, over) - share * expected x) ** 2.0))
         + ordinaryWeight * (typical / 2.0) ** 2.0)
        / (m + ordinaryWeight)

    let cost (m: PlannedMutant) =
        match counting, s.Finished.TryGetValue m.Id with
        | Whole, (true, t) -> t.TotalSeconds, t.TotalSeconds, 0.0
        | _ ->
            // What a running mutant has spent already isn't left.
            let spent =
                match counting, s.Running.TryGetValue m.Id with
                | Remaining, (true, t) -> t.TotalSeconds
                | _ -> 0.0

            let usual = max 0.0 (share * expected m - spent)
            // As dear as makes the rate's share of them the burden.
            let bad = max 0.0 (burden / rate * incident m - spent)

            if spent > 0.0 && isIncident m (TimeSpan.FromSeconds spent) then
                bad, bad, 1.0
            else
                usual, bad, rate

    // Not knowing the rate and the share, which the mutants have in common: variances, per unit of what they scale.
    let rateError = sqrt (rate * (1.0 - rate) / (n + incidentWeight + 1.0))

    {|
        Cost = cost
        RateError = rateError
        ShareError = sqrt (spread / (m + ordinaryWeight))
        Spread = spread
    |}

let private mean (usual: float, bad: float, p: float) = (1.0 - p) * usual + p * bad

/// One class: what those of its mutants that are wanted should cost.
let private leftIn
    (s: ProjectSnapshot)
    (counting: Counting)
    (wanted: PlannedMutant -> bool)
    (mutants: PlannedMutant list)
    : Left =
    let left =
        mutants
        |> List.filter (fun m -> wanted m && (counting = Whole || not (s.Finished.ContainsKey m.Id)))

    if left.IsEmpty then
        nothing
    else
        let model = priced s counting mutants
        let costs = left |> List.map model.Cost
        // Those whose cost isn't known already.
        let open' = costs |> List.filter (fun (usual, bad, _) -> usual <> bad)
        let k = float open'.Length

        let common =
            (model.RateError * (open' |> sumOf (fun (usual, bad, _) -> abs (bad - usual))))
            ** 2.0
            + (k * model.ShareError) ** 2.0

        let own =
            (open' |> sumOf (fun (usual, bad, p) -> p * (1.0 - p) * (bad - usual) ** 2.0))
            + k * model.Spread

        {
            Mean = costs |> sumOf mean
            Variance = common + own
            Squares =
                costs
                |> sumOf (fun (usual, bad, p) -> (1.0 - p) * usual ** 2.0 + p * bad ** 2.0)
        }

let private range (mean: float) (variance: float) =
    let half = eighty * sqrt variance

    {
        Point = mean
        Low = max 0.0 (mean - half)
        High = mean + half
    }

let private project (counting: Counting) (wanted: PlannedMutant -> bool) (s: ProjectSnapshot) : Project =
    let classes =
        s.Mutants
        |> List.ofSeq
        |> List.groupBy _.Class
        |> List.map (fun (cost, mutants) -> cost, leftIn s counting wanted mutants)

    let total f = classes |> sumOf (snd >> f)
    let work = total _.Mean

    let warm =
        classes
        |> sumOf (fun (cost, l) -> if cost = CostClass.Fresh then 0.0 else l.Mean)

    // At the end processes run out of mutants one by one while the others finish theirs: about one typical run, weighted
    // by its time, as it's the long ones that are running at any moment.
    let tail = if work = 0.0 then 0.0 else total _.Squares / work

    let processes = float (max 1 s.Processes)

    {
        Work = range work (total _.Variance)
        Alone =
            // The warm servers alone run the warm mutants.
            max (warm / float (max 1 s.WarmServers)) (work / processes)
            + tail * (processes - 1.0) / processes
    }

/// The wall-clock time the wanted mutants take, at most `atOnce` processes running tests at once.
let private wallClock counting (atOnce: int) (wanted: PlannedMutant -> bool) (projects: ProjectSnapshot list) : Range =
    let each = projects |> List.map (project counting wanted)
    let work = each |> sumOf _.Work.Point

    if work = 0.0 then
        { Point = 0.0; Low = 0.0; High = 0.0 }
    else
        // Either one project takes longest whatever the others do, or the processes are all busy to the end.
        let longest = each |> List.map _.Alone |> List.max
        let point = max longest (work / float (max 1 atOnce))
        // Projects' errors are their own.
        let half = each |> sumOf (fun p -> (p.Work.High - p.Work.Point) ** 2.0) |> sqrt
        let scale = sqrt ((half / work) ** 2.0 + (eighty * scheduling) ** 2.0)

        {
            Point = point
            Low = point * max 0.0 (1.0 - scale)
            High = point * (1.0 + scale)
        }

/// The wall-clock time until every project's mutants have run, at most `atOnce` processes running tests at once.
/// One that has ended has nothing left, even if it stopped without a verdict for every mutant.
let remaining (atOnce: int) (projects: ProjectSnapshot list) : Range =
    projects
    |> List.filter (fun s -> not s.Ended)
    |> wallClock Remaining atOnce (fun _ -> true)

/// The wall-clock time of running only the wanted mutants, all of them, once their costs are known: a narrower scope's.
let scope (atOnce: int) (wanted: int -> bool) (projects: ProjectSnapshot list) : Range =
    wallClock Whole atOnce (fun m -> wanted m.Id) projects

/// What each mutant costs, in seconds of running tests over all the projects: as taken, or as estimated.
let costs (projects: ProjectSnapshot list) : Map<int, float> =
    projects
    |> List.collect (fun s ->
        s.Mutants
        |> List.ofSeq
        |> List.groupBy _.Class
        |> List.collect (fun (_, mutants) ->
            let model = priced s Whole mutants
            mutants |> List.map (fun m -> m.Id, mean (model.Cost m))))
    |> List.groupBy fst
    |> List.map (fun (id, each) -> id, each |> List.sumBy snd)
    |> Map.ofList

/// Whether calibration has gone on long enough: `known` is the part of the run's time that isn't an estimate, and
/// `calibrating` how long mutants have been run for it, both in seconds. Enough is a range within 20% of the whole run, or
/// two minutes; a long run gets 5% of its time, as rare hangs take that long to show.
let isEnough (known: float) (calibrating: float) (left: Range) =
    let whole = known + left.Point

    left.Point = 0.0
    || calibrating >= 30.0 && (left.High - left.Point) <= 0.2 * whole
    || calibrating >= max 120.0 (0.05 * whole)

/// A duration as people say it: "45 s", "12 min", "1 h 25 min".
let duration (seconds: float) =
    if seconds < 89.5 then
        $"{Math.Round seconds:F0} s"
    elif seconds < 600.0 then
        $"{seconds / 60.0:F1} min"
    else
        let minutes = int (Math.Round(seconds / 60.0))

        if minutes < 60 then $"{minutes} min"
        elif minutes % 60 = 0 then $"{minutes / 60} h"
        else $"{minutes / 60} h {minutes % 60} min"
