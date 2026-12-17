// Checks the estimate's model (M2 T9, src/Instar.Report/Estimate.fs) against runs that have ended: replays a complete
// run's mutants in the order Instar gives them, with other seeds, stops where calibration would, and compares the
// estimate with how long that order takes.
//
//   dotnet build src/Instar.Report
//   dotnet fsi tools/estimate-check/replay.fsx <mutation-report.json> [--seeds <n, default 200>]
//                                              [--warm <test project>=<servers>]... [--rerun <seconds>]
//
//   --warm    how many warm servers a test project had, where the guess here is wrong: the run's log says ("5 warm
//             servers share ..."; a project it doesn't name had one)
//   --rerun   for reports from before M2 D14: what if a warm server that restarts ran its tests for this long, not its
//             whole baseline?
//
// The report must be of a complete run (no sample), with its memory budget as 80% of the machine's. "Simulated" is what
// the replay makes of the real run's seed: far from the time it took, the replay isn't to be believed. What it can't
// show: how accurate the model is on a suite whose mutants haven't all run.

#r "../../src/Instar.Report/bin/Debug/net10.0/Instar.Host.dll"
#r "../../src/Instar.Report/bin/Debug/net10.0/Instar.Report.dll"

open System
open System.Collections.Generic
open System.IO
open System.Reflection
open System.Text.Json
open Instar.Host
open Instar.Report

type Options =
    {
        Report: string option
        Seeds: int
        Warm: Map<string, int>
        Rerun: float option
    }

let usage () =
    eprintfn
        "usage: dotnet fsi tools/estimate-check/replay.fsx <mutation-report.json> [--seeds <n>] [--warm <test project>=<servers>]... [--rerun <seconds>]"

    exit 2

let (|Number|_|) (s: string) =
    match Int32.TryParse s with
    | true, n when n > 0 -> Some n
    | _ -> None

let rec parse options args =
    match args with
    | [] -> options
    | "--seeds" :: Number n :: rest -> parse { options with Seeds = n } rest
    | "--rerun" :: Number n :: rest -> parse { options with Rerun = Some(float n) } rest
    | "--warm" :: value :: rest ->
        match value.Split '=' with
        | [| name; Number n |] ->
            parse
                { options with
                    Warm = options.Warm.Add(name, n)
                }
                rest
        | _ -> usage ()
    | path :: rest when options.Report.IsNone && not (path.StartsWith "--") ->
        parse { options with Report = Some path } rest
    | _ -> usage ()

let options =
    fsi.CommandLineArgs
    |> List.ofArray
    |> List.tail
    |> parse
        {
            Report = None
            Seeds = 200
            Warm = Map.empty
            Rerun = None
        }

let path = options.Report |> Option.defaultWith usage
let root = JsonDocument.Parse(File.ReadAllText path).RootElement
let get (e: JsonElement) (n: string) = e.GetProperty n

let seconds (e: JsonElement) (n: string) =
    match e.TryGetProperty n with
    | true, v -> v.GetDouble() / 1000.0
    | _ -> 0.0

let atOnce = (get (get root "config") "parallel").GetInt32()

let memory =
    0.8 * (get (get (get root "system") "ram") "total").GetDouble() * 1048576.0

/// Whether the test project runs one process at a time ("serialTests"; only patterns ending in its file's name here).
let isSerial (project: string) =
    match (get root "config").TryGetProperty "serialTests" with
    | true, patterns ->
        patterns.EnumerateArray()
        |> Seq.exists (fun p -> Path.GetFileName(p.GetString()) = Path.GetFileName project)
    | _ -> false

/// Whether kills were checked, and restarted servers ran the stopped mutant's own tests (M2 D14), not the whole baseline.
let sinceD14 =
    (get root "files").EnumerateObject()
    |> Seq.collect (fun f -> (get f.Value "mutants").EnumerateArray())
    |> Seq.choose (fun m ->
        match m.TryGetProperty "instar" with
        | true, own -> Some(get own "costs")
        | _ -> None)
    |> Seq.collect _.EnumerateArray()
    |> Seq.exists (fun c ->
        match c.TryGetProperty "run" with
        | true, run -> fst (run.TryGetProperty "check")
        | _ -> false)

type Replayed =
    {
        Name: string
        Mutants: (PlannedMutant * float) list
        Warm: int
        Processes: int
        Map: float
    }

let projects =
    [
        for t in (get (get root "instar") "testProjects").EnumerateArray() do
            let name = (get t "name").GetString()
            let baseline = seconds t "warmBaseline"

            let rerun =
                options.Rerun |> Option.map (min baseline) |> Option.defaultValue baseline

            let mutants =
                [
                    for f in (get root "files").EnumerateObject() do
                        for m in (get f.Value "mutants").EnumerateArray() do
                            match m.TryGetProperty "instar" with
                            | true, own ->
                                for c in (get own "costs").EnumerateArray() do
                                    if (get c "testProject").GetString() = name then
                                        let run = get c "run"

                                        let cost =
                                            match (get c "class").GetString() with
                                            | "fresh" -> CostClass.Fresh
                                            | "warm" -> CostClass.Warm
                                            | _ -> CostClass.WarmWide

                                        let fresh = cost = CostClass.Fresh
                                        let whole = if fresh then seconds t "coverageRun" else baseline

                                        let expected =
                                            match seconds run "expected" with
                                            | 0.0 -> whole
                                            | e -> e

                                        let stall =
                                            match seconds run "stallLimit" with
                                            | 0.0 -> infinity
                                            | s -> s

                                        let again =
                                            if fresh then 0.0
                                            elif sinceD14 then expected
                                            else rerun

                                        let restart = seconds t "warmStart" + again
                                        let elapsed = seconds run "elapsed"

                                        // Beyond the mutant's own run it's restarts, each with a run of the
                                        // baseline that may have ended early: how many there were at least.
                                        let overhead = max 0.0 (elapsed - seconds run "duration")
                                        let restarts = Math.Ceiling(overhead / max 1.0 baseline)

                                        let shortened =
                                            match options.Rerun with
                                            | Some _ when not fresh -> min overhead (restarts * restart)
                                            | _ -> overhead

                                        PlannedMutant(
                                            int ((get m "id").GetString()),
                                            cost,
                                            TimeSpan.FromSeconds expected,
                                            TimeSpan.FromSeconds(min (seconds run "limit") stall + restart)
                                        ),
                                        elapsed - overhead + shortened
                            | _ -> ()
                ]

            if not mutants.IsEmpty then
                // peakMemory: not in reports from before M2 T6.
                let each =
                    match t.TryGetProperty "peakMemory" with
                    | true, p -> 1.25 * p.GetDouble()
                    | _ -> 0.0

                let fits = int (Math.Clamp(memory / max 1.0 each, 1.0, float atOnce))
                let warm = mutants |> List.filter (fun (m, _) -> m.Class <> CostClass.Fresh)
                let work = warm |> List.sumBy (fun (m, _) -> m.Expected.TotalSeconds)

                let paying =
                    Math.Clamp(int (sqrt (work / max 0.05 baseline)), 1, max 1 (min atOnce warm.Length))

                let serial = isSerial name

                let servers =
                    match options.Warm.TryFind(Path.GetFileNameWithoutExtension name) with
                    | Some n -> n
                    | None when serial -> 1
                    | None -> min paying fits

                {
                    Name = name
                    Mutants = mutants
                    Warm = servers
                    Processes =
                        if serial then 1
                        elif warm.Length = mutants.Length then servers
                        else max servers fits
                    Map =
                        seconds t "testMap"
                        + seconds t "freshMap" / float (if serial then 1 else min atOnce fits)
                }
    ]

let performance = get root "performance"

let took =
    seconds performance "setup"
    + seconds performance "initialRun"
    + seconds performance "mutation"

let setup = seconds performance "setup" + seconds performance "initialRun"
// Each project's mutants begin when its maps are done; the last to begin is when calibration can end.
let mapped = projects |> List.map _.Map |> List.max

/// Instar's own order (internal to Instar.Host).
let orderOf =
    let order =
        typeof<PlannedMutant>
            .Assembly.GetType("Instar.Host.CalibrationOrder")
            .GetMethod("Of", BindingFlags.Static ||| BindingFlags.Public)

    fun (mutants: PlannedMutant list) (seed: int) ->
        order.Invoke(null, [| box (ResizeArray mutants); box seed |]) :?> List<int>
        |> List.ofSeq

/// One project's mutants with when each starts, from its maps on, and what it takes: its warm servers run the warm ones
/// and the rest of its processes the fresh ones, and then help nobody.
let schedule (p: Replayed) (seed: int) : (PlannedMutant * float * float) list =
    let costs = dict [ for m, cost in p.Mutants -> m.Id, (m, cost) ]

    let take mutants workers =
        let free = PriorityQueue<int, float>()

        for i in 1..workers do
            free.Enqueue(i, 0.0)

        [
            for id in orderOf mutants seed do
                let mutable i, at = 0, 0.0
                free.TryDequeue(&i, &at) |> ignore
                let m, cost = costs[id]
                free.Enqueue(i, at + cost)
                m, at, cost
        ]

    let fresh, warm =
        p.Mutants |> List.map fst |> List.partition (fun m -> m.Class = CostClass.Fresh)

    if p.Processes <= p.Warm || warm.IsEmpty then
        take (List.map fst p.Mutants) p.Processes
    else
        take warm p.Warm @ take fresh (p.Processes - p.Warm)

/// Where every project is `after` seconds past the last one's maps.
let snapshots (schedules: (PlannedMutant * float * float) list list) (after: float) =
    List.zip projects schedules
    |> List.map (fun (p, mutants) ->
        let finished, running = Dictionary<int, TimeSpan>(), Dictionary<int, TimeSpan>()
        // A project whose maps took less has been at it for longer.
        let until = after + mapped - p.Map

        for m, at, cost in mutants do
            if at + cost <= until then
                finished[m.Id] <- TimeSpan.FromSeconds cost
            elif at < until then
                running[m.Id] <- TimeSpan.FromSeconds(until - at)

        ProjectSnapshot(
            Nullable DateTime.UtcNow,
            (finished.Count = mutants.Length),
            ResizeArray(mutants |> List.map (fun (m, _, _) -> m)),
            finished,
            running,
            p.Warm,
            p.Processes
        ))

let wholeRun schedules =
    let ends =
        List.zip projects schedules
        |> List.map (fun (p, mutants) -> p.Map + (mutants |> List.map (fun (_, at, cost) -> at + cost) |> List.max))

    setup + List.max ends

let results =
    [
        for seed in 1 .. options.Seeds do
            let schedules = projects |> List.map (fun p -> schedule p seed)
            let actual = wholeRun schedules

            let rec stop (after: float) =
                let left = snapshots schedules after |> Estimate.remaining atOnce

                if Estimate.isEnough (setup + mapped + after) after left then
                    after, left
                else
                    stop (after + 5.0)

            let after, left = stop 5.0
            let whole = setup + mapped + after + left.Point

            {|
                Calibration = after
                Error = whole / actual - 1.0
                InRange = abs (whole - actual) <= left.High - left.Point
            |}
    ]

let errors = results |> List.map _.Error |> List.sort

let at q =
    100.0 * errors[min (errors.Length - 1) (int (q * float errors.Length))]

let share f =
    100.0 * (results |> List.averageBy (fun r -> if f r then 1.0 else 0.0))

let simulated = wholeRun (projects |> List.map (fun p -> schedule p 1))

printfn
    $"{Path.GetFileName(Path.GetDirectoryName path)}: the run took {took / 60.0:F1} min; simulated, {simulated / 60.0:F1}"

for p in projects do
    printfn $"  {Path.GetFileNameWithoutExtension p.Name}: {p.Warm} warm server(s), {p.Processes} process(es) at once"

printfn
    $"  {options.Seeds} seeds, calibration {results |> List.averageBy _.Calibration:F0} s: error {at 0.0:F0}%% (lowest), {at 0.1:F0}%% (10th percentile), {at 0.5:F0}%% (median), {at 0.9:F0}%% (90th), {at 1.0:F0}%% (highest)"

printfn $"  within 30%%: {share (fun r -> abs r.Error <= 0.3):F0}%%; within the range given: {share _.InRange:F0}%%"
