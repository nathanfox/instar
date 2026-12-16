/// Following a run's test projects while they run: the estimate once the first mutants have shown what they cost, then
/// the time left (M2 decision D6).
module Instar.Cli.Follow

open System
open System.Diagnostics
open System.Threading
open System.Threading.Tasks
open Instar.Host
open Instar.Report
open Instar.Report.Model

/// An estimate, when it was first good enough.
type Calibrated =
    {
        Estimate: EstimateMade
        /// How long the run had taken when the last project's mutants began: the builds, coverage and maps.
        Planned: TimeSpan
        /// Where each project was.
        Projects: ProjectSnapshot list
    }

/// How often to look.
let private every = TimeSpan.FromMilliseconds 500.0

/// The least time between two lines about the time left; a long run gets one every 5% of it.
let private leastQuiet = TimeSpan.FromSeconds 30.0

/// Below this many seconds left, a run says nothing about them: it's over before they're read.
let private worthSaying = 30.0

/// "12 min (9 min to 15 min)", or "12 min" when nothing is left to guess.
let rangeText (point: float) (low: float) (high: float) =
    match Estimate.duration low, Estimate.duration high with
    | low, high when low = high -> Estimate.duration point
    | low, high -> $"{Estimate.duration point} ({low} to {high})"

/// The estimate's line as a run prints it.
let private estimateLine (e: EstimateMade) =
    let left (t: TimeSpan) = max 0.0 (t - e.After).TotalSeconds

    $"Estimate: about {rangeText (left e.Point) (left e.Low) (left e.High)} left, {Estimate.duration e.Point.TotalSeconds} in all."

/// Watches the projects until `ended`, saying the estimate and the time left; `calibrated` gets the estimate, once. With
/// `quiet`, nothing is said (`instar estimate` says it its own way).
let projects
    (say: string -> unit)
    (quiet: bool)
    (atOnce: int)
    (started: Stopwatch)
    (progress: ProjectProgress list)
    (calibrated: Calibrated -> unit)
    (ended: CancellationToken)
    : Task =
    task {
        let mutable made: EstimateMade option = None
        let mutable said = TimeSpan.Zero
        let mutable watching = true

        while watching do
            // Ends early, without an exception, when `ended` is cancelled.
            let! _ = Task.WhenAny(Task.Delay(every, ended))
            watching <- not ended.IsCancellationRequested
            let now = started.Elapsed
            let snapshots = progress |> List.map _.Snapshot()

            // A project whose mutants' costs aren't known yet could take any time. An estimate (`quiet`) is wanted even when
            // the projects ended before it was made: it's then the time they took.
            if
                (watching || quiet)
                && snapshots |> List.forall (fun s -> s.PlannedAt.HasValue || s.Ended)
            then
                let planned =
                    snapshots
                    |> List.choose (fun s -> Option.ofNullable s.PlannedAt)
                    |> List.map (fun at -> now - (DateTime.UtcNow - at))
                    |> function
                        | [] -> now
                        | times -> List.max times

                let left = Estimate.remaining atOnce snapshots

                match made with
                | None when Estimate.isEnough now.TotalSeconds (now - planned).TotalSeconds left ->
                    let whole (seconds: float) = now + TimeSpan.FromSeconds seconds

                    let estimate: EstimateMade =
                        {
                            After = now
                            Point = whole left.Point
                            Low = whole left.Low
                            High = whole left.High
                        }

                    made <- Some estimate
                    said <- now

                    if not quiet && left.Point >= worthSaying then
                        say (estimateLine estimate)

                    calibrated
                        {
                            Estimate = estimate
                            Planned = planned
                            Projects = snapshots
                        }
                | Some estimate when
                    not quiet
                    && left.Point >= worthSaying
                    && now - said >= max leastQuiet (0.05 * estimate.Point)
                    ->
                    let share = now.TotalSeconds / (now.TotalSeconds + left.Point)
                    say $"  about {100.0 * share:F0}%% done, {Estimate.duration left.Point} left"
                    said <- now
                | _ -> ()
    }

/// A scope narrower than the whole code, to price.
type Scope =
    {
        /// How a run asks for it, such as `--project Core`.
        Name: string
        Mutants: Set<int>
    }

/// What a test project spent before its mutants, in seconds.
type Fixed =
    {
        Coverage: float
        WarmBaseline: float
        TestMap: float
        FreshMap: float
    }

/// A scope's whole run: the builds, the coverage runs of the test projects that reach its mutants, the maps where they'd
/// pay (a few mutants run the whole suite rather than have every test mapped), and its mutants.
let scopeTime
    (atOnce: int)
    (builds: float)
    (projects: (Fixed * ProjectSnapshot) list)
    (scope: Scope)
    : Estimate.Range * int =
    let mutants = projects |> List.collect (fun (_, s) -> List.ofSeq s.Mutants)

    let before =
        projects
        |> List.map (fun (f, s) ->
            let own =
                s.Mutants |> Seq.filter (fun m -> scope.Mutants.Contains m.Id) |> List.ofSeq

            let fresh =
                own
                |> List.filter (fun m -> m.Class = Instar.Host.CostClass.Fresh)
                |> List.length
                |> float

            let warm = float own.Length - fresh

            // Every test project is run for coverage: what it reaches isn't known before.
            f.Coverage
            + min f.TestMap (warm * f.WarmBaseline)
            + min f.FreshMap (fresh * f.Coverage) / float (max 1 s.Processes))
        |> List.append [ 0.0 ]
        |> List.max

    let wanted = mutants |> List.filter (fun m -> scope.Mutants.Contains m.Id)
    let run = Estimate.scope atOnce scope.Mutants.Contains (projects |> List.map snd)
    let known = builds + before

    {
        Point = known + run.Point
        Low = known + run.Low
        High = known + run.High
    },
    wanted |> List.distinctBy _.Id |> List.length
