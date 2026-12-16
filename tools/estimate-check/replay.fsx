// Checks the estimate's model (M2 T9, src/Instar.Report/Estimate.fs) against runs that have ended: replays a complete
// run's mutants in random orders, stops where calibration would, and compares the estimate with what the run took.
//
//   dotnet build src/Instar.Report
//   dotnet fsi tools/estimate-check/replay.fsx <mutation-report.json> [<replays, default 200>]
//
// The report must be of a complete run (no sample), with its memory budget as 80% of the machine's. What the replay can't
// show: how accurate it is on a suite whose mutants haven't all run.

#r "../../src/Instar.Report/bin/Debug/net10.0/Instar.Host.dll"
#r "../../src/Instar.Report/bin/Debug/net10.0/Instar.Report.dll"

open System
open System.IO
open System.Text.Json
open System.Collections.Generic
open Instar.Host
open Instar.Report

let path, replays =
    match fsi.CommandLineArgs |> List.ofArray |> List.tail with
    | [ p ] -> p, 200
    | [ p; n ] -> p, int n
    | _ ->
        eprintfn "usage: dotnet fsi tools/estimate-check/replay.fsx <mutation-report.json> [<replays>]"
        exit 2

let root = JsonDocument.Parse(File.ReadAllText path).RootElement
let get (e: JsonElement) (n: string) = e.GetProperty n

let seconds (e: JsonElement) (n: string) =
    match e.TryGetProperty n with
    | true, v -> v.GetDouble() / 1000.0
    | _ -> 0.0

let atOnce = (get (get root "config") "parallel").GetInt32()
let memory = 0.8 * (get (get (get root "system") "ram") "total").GetDouble() * 1048576.0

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
            let restart = seconds t "warmStart" + seconds t "warmBaseline"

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

                                        let whole = if cost = CostClass.Fresh then seconds t "coverageRun" else seconds t "warmBaseline"
                                        let expected = match seconds run "expected" with | 0.0 -> whole | e -> e
                                        let limit = min (seconds run "limit") (match seconds run "stallLimit" with | 0.0 -> infinity | s -> s)
                                        let after = if cost = CostClass.Fresh then seconds t "warmStart" else restart

                                        PlannedMutant(
                                            int ((get m "id").GetString()),
                                            cost,
                                            TimeSpan.FromSeconds expected,
                                            TimeSpan.FromSeconds(limit + after)
                                        ),
                                        seconds run "elapsed"
                            | _ -> ()
                ]

            if not mutants.IsEmpty then
                let each = match t.TryGetProperty "peakMemory" with | true, p -> 1.25 * p.GetDouble() | _ -> 0.0 // before M2 T6
                let fits = int (Math.Clamp(memory / max 1.0 each, 1.0, float atOnce))
                let warm = mutants |> List.filter (fun (m, _) -> m.Class <> CostClass.Fresh)
                let work = warm |> List.sumBy (fun (m, _) -> m.Expected.TotalSeconds)
                let servers = Math.Clamp(int (sqrt (work / max 0.05 (seconds t "warmBaseline"))), 1, max 1 (min atOnce warm.Length))

                {
                    Name = name
                    Mutants = mutants
                    Warm = min servers fits
                    Processes = min fits (if warm.Length = mutants.Length then servers else atOnce)
                    Map = seconds t "testMap" + seconds t "freshMap" / float (min atOnce fits)
                }
    ]

let performance = get root "performance"
let mutation = seconds performance "mutation"
let setup = seconds performance "setup" + seconds performance "initialRun"
// Each project's mutants begin when its maps are done; the last to begin is when calibration can end.
let mapped = projects |> List.map _.Map |> List.max
let random = Random 1

/// Where every project is `after` seconds of running mutants, its mutants taken in a random order.
let snapshots (orders: (PlannedMutant * float)[] list) (after: float) =
    List.zip projects orders
    |> List.map (fun (p, order) ->
        let finished, running = Dictionary<int, TimeSpan>(), Dictionary<int, TimeSpan>()
        let free = PriorityQueue<int, float>()

        // A project whose maps took less has been at it for longer.
        let until = after + mapped - p.Map

        for i in 1 .. p.Processes do
            free.Enqueue(i, 0.0)

        for m, cost in order do
            let mutable i, at = 0, 0.0
            free.TryDequeue(&i, &at) |> ignore

            if at + cost <= until then
                finished[m.Id] <- TimeSpan.FromSeconds cost
            elif at < until then
                running[m.Id] <- TimeSpan.FromSeconds(until - at)

            free.Enqueue(i, at + cost)

        ProjectSnapshot(Nullable DateTime.UtcNow, finished.Count = order.Length, ResizeArray(order |> Array.map fst), finished, running, p.Warm, p.Processes))

let results =
    [
        for _ in 1..replays do
            let orders =
                projects
                |> List.map (fun p ->
                    let a = Array.ofList p.Mutants
                    random.Shuffle a
                    a)

            let rec stop (after: float) =
                let s = snapshots orders after
                let left = Estimate.remaining atOnce s

                if Estimate.isEnough (setup + mapped + after) after left then
                    after, left
                else
                    stop (after + 5.0)

            let after, left = stop 5.0
            let whole = setup + mapped + after + left.Point
            let actual = setup + mutation
            after, whole / actual - 1.0, (abs (whole - actual) <= left.High - left.Point), left.High - left.Point
    ]

let errors = results |> List.map (fun (_, e, _, _) -> abs e) |> List.sort
let at q = errors[min (errors.Length - 1) (int (q * float errors.Length))]
let mean f = results |> List.averageBy f
printfn $"{Path.GetFileName(Path.GetDirectoryName path)}: the run took {setup + mutation:F0} s: {setup:F0} s before its mutants, about {mapped:F0} s of maps"
printfn $"  calibration {mean (fun (a, _, _, _) -> a):F0} s; mean error {100.0 * mean (fun (_, e, _, _) -> e):F1}%%; |error| median {100.0 * at 0.5:F1}%%, 90th percentile {100.0 * at 0.9:F1}%%, most {100.0 * at 1.0:F1}%%"
printfn $"  within 30%%: {100.0 * mean (fun (_, e, _, _) -> if abs e <= 0.3 then 1.0 else 0.0):F0}%%; within the range given: {100.0 * mean (fun (_, _, i, _) -> if i then 1.0 else 0.0):F0}%% (range +-{mean (fun (_, _, _, h) -> h):F0} s)"
