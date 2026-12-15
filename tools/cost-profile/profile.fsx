// M2's cost profile (T2): reads Instar reports and says where a run's time goes, per test project and cost class.
//
//   dotnet fsi tools/cost-profile/profile.fsx <mutation-report.json> [--name <name>] [--out <file.md>]
//
// From each mutant's `instar.costs` and the report's `instar.testProjects` (written since M2 T2). For each test project:
//   - its fixed costs: the coverage run, the warm server's start, the warm baseline and the per-test map;
//   - per cost class (warm, warmWide, fresh): mutants covered, mutants run, their elapsed time (total, median, 90th
//     percentile, maximum) and outcomes, the share of that time spent on timeouts, and a projection for running every
//     covered mutant of the class: covered × the mean elapsed time of those run. For a complete run the projection is
//     the measured total; for a sample (`instar run --sample`) it's an estimate, and the classes a small sample barely
//     reaches are flagged;
//   - for D3 (timeouts): how a run's time compares with what it was expected to take, for runs that ended without a
//     timeout: warm runs against their selected tests' solo times, fresh runs against the coverage run (the whole
//     suite in an ordinary process).
// Times are the report's, from the machine it ran on (its `system` says which).

open System
open System.IO
open System.Text.Json

let usage () =
    eprintfn "usage: dotnet fsi tools/cost-profile/profile.fsx <mutation-report.json> [--name <name>] [--out <file.md>]"
    exit 2

let args = fsi.CommandLineArgs |> Array.skip 1 |> List.ofArray

let reportPath, options =
    match args with
    | path :: rest when not (path.StartsWith "--") ->
        let rec pairs acc =
            function
            | (key: string) :: value :: rest when key = "--name" || key = "--out" -> pairs (Map.add key value acc) rest
            | [] -> acc
            | _ -> usage ()

        path, pairs Map.empty rest
    | _ -> usage ()

if not (File.Exists reportPath) then
    eprintfn "error: no file %s" reportPath
    exit 2

let doc = JsonDocument.Parse(File.ReadAllText reportPath)
let root = doc.RootElement

let tryProp (e: JsonElement) (name: string) =
    match e.TryGetProperty name with
    | true, v when v.ValueKind <> JsonValueKind.Null -> Some v
    | _ -> None

let ms (e: JsonElement) (name: string) =
    tryProp e name |> Option.map (fun v -> v.GetDouble())

type Run =
    {
        Mode: string
        Status: string
        Expected: float option
        Duration: float
        Elapsed: float
        Limit: float option
        StallLimit: float option
        Silence: float option
        StalledAt: float option
    }

type Cost =
    {
        Project: string
        Class: string option
        Run: Run option
    }

let costs =
    [
        for file in root.GetProperty("files").EnumerateObject() do
            for m in file.Value.GetProperty("mutants").EnumerateArray() do
                match tryProp m "instar" |> Option.bind (fun i -> tryProp i "costs") with
                | None -> ()
                | Some list ->
                    for c in list.EnumerateArray() ->
                        {
                            Project = c.GetProperty("testProject").GetString()
                            Class = tryProp c "class" |> Option.map _.GetString()
                            Run =
                                tryProp c "run"
                                |> Option.map (fun r ->
                                    {
                                        Mode = r.GetProperty("mode").GetString()
                                        Status = r.GetProperty("status").GetString()
                                        Expected = ms r "expected"
                                        Duration = r.GetProperty("duration").GetDouble()
                                        Elapsed = r.GetProperty("elapsed").GetDouble()
                                        Limit = ms r "limit"
                                        StallLimit = ms r "stallLimit"
                                        Silence = ms r "silence"
                                        StalledAt = ms r "stalledAt"
                                    })
                        }
    ]

type Fixed =
    {
        Name: string
        Tests: int
        CoverageRun: float
        WarmStart: float
        WarmBaseline: float
        TestMap: float
        /// The fresh-process coverage map (M2 T3; 0 in older reports).
        FreshMap: float
        FreshUnits: int
        PeakMemory: int64
        Restarts: int
        Mutants: float
    }

let fixedCosts =
    match tryProp root "instar" |> Option.bind (fun i -> tryProp i "testProjects") with
    | None ->
        eprintfn "error: %s has no instar.testProjects: it was written before M2 T2's cost data" reportPath
        exit 2
    | Some list ->
        [
            for p in list.EnumerateArray() ->
                {
                    Name = p.GetProperty("name").GetString()
                    Tests = p.GetProperty("tests").GetInt32()
                    CoverageRun = p.GetProperty("coverageRun").GetDouble()
                    WarmStart = p.GetProperty("warmStart").GetDouble()
                    WarmBaseline = p.GetProperty("warmBaseline").GetDouble()
                    TestMap = p.GetProperty("testMap").GetDouble()
                    FreshMap = tryProp p "freshMap" |> Option.map _.GetDouble() |> Option.defaultValue 0.0
                    FreshUnits = tryProp p "freshUnits" |> Option.map _.GetInt32() |> Option.defaultValue 0
                    PeakMemory = tryProp p "peakMemory" |> Option.map _.GetInt64() |> Option.defaultValue 0L
                    Restarts = p.GetProperty("restarts").GetInt32()
                    Mutants = p.GetProperty("mutants").GetDouble()
                }
        ]

let configValue (name: string) =
    tryProp root "config"
    |> Option.bind (fun c -> tryProp c name)
    |> Option.map (fun v -> v.GetInt32())

let sample = configValue "sample"
let perClass = configValue "samplePerClass"
let sampled = sample.IsSome || perClass.IsSome
/// Test processes at once (M2 T6; reports before it ran one at a time).
let processes = configValue "parallel" |> Option.defaultValue 1

/// Nearest-rank percentile of sorted values.
let percentile (p: float) (sorted: float[]) =
    if sorted.Length = 0 then
        nan
    else
        sorted[max 0 (int (ceil (p / 100.0 * float sorted.Length)) - 1)]

let seconds (msValue: float) =
    if Double.IsNaN msValue then "–"
    elif msValue >= 600_000.0 then $"{msValue / 60_000.0:F1} min"
    elif msValue >= 10_000.0 then $"{msValue / 1000.0:F0} s"
    elif msValue >= 1000.0 then $"{msValue / 1000.0:F2} s"
    else $"{msValue:F0} ms"

let hours (msValue: float) =
    if msValue >= 3_600_000.0 then $"{msValue / 3_600_000.0:F2} h"
    else seconds msValue

let ratio (x: float) =
    if Double.IsNaN x then "–" else $"{x:F2}"

let classes = [ "warm"; "warmWide"; "fresh" ]

let statusOrder =
    [ "Killed"; "Survived"; "Timeout"; "RuntimeError"; "Ignored" ]

let name =
    options.TryFind "--name"
    |> Option.defaultWith (fun () -> Path.GetFileName(Path.GetDirectoryName(Path.GetFullPath reportPath)))

let system =
    match tryProp root "system" with
    | Some s ->
        let cores = s.GetProperty("cpu").GetProperty("logicalCores").GetInt32()
        let os = s.GetProperty("os").GetProperty("description").GetString()
        $"{os}, {cores} logical cores"
    | None -> "unknown"

/// One cost class's row in a test project's table, and its projection (NaN when none of its mutants ran).
type ClassRow =
    { Line: string
      Class: string
      Covered: int
      Projected: float }

/// The row of class `k` among a test project's mutants, if it has any.
let classRow (mine: Cost list) (k: string) : ClassRow option =
    let inClass =
        mine
        |> List.filter (fun c -> (c.Class |> Option.defaultValue "unclassed") = k)

    if inClass.IsEmpty then
        None
    else
        let runs = inClass |> List.choose _.Run
        let elapsed = runs |> List.map _.Elapsed |> Array.ofList |> Array.sort
        let total = Array.sum elapsed

        let timeouts =
            runs |> List.filter (fun r -> r.Status = "Timeout") |> List.sumBy _.Elapsed

        // A warm-class mutant moves to a fresh or cold process when the warm server couldn't restart, or
        // its site didn't run warm: part of what the class costs, but counted, as it's not the norm.
        let fallbacks =
            if k = "fresh" then 0
            else runs |> List.filter (fun r -> r.Mode <> "warm") |> List.length

        let outcomes =
            statusOrder
            |> List.choose (fun s ->
                match runs |> List.filter (fun r -> r.Status = s) |> List.length with
                | 0 -> None
                | n -> Some $"{s} {n}")
            |> fun parts ->
                if fallbacks > 0 then parts @ [ $"{fallbacks} moved to a fresh process" ] else parts
            |> String.concat ", "

        let projected =
            if runs.IsEmpty then nan
            else total / float runs.Length * float inClass.Length

        let thin =
            if sampled && runs.Length < 10 && inClass.Length > runs.Length then " (few run)"
            else ""

        let share =
            if total > 0.0 then $"{100.0 * timeouts / total:F0}%%" else "–"

        Some
            { Line =
                $"| {k} | {inClass.Length} | {runs.Length} | {seconds total} | {seconds (percentile 50.0 elapsed)} | {seconds (percentile 90.0 elapsed)} | {seconds (Array.tryLast elapsed |> Option.defaultValue nan)} | {share} | {outcomes} | {hours projected}{thin} |"
              Class = k
              Covered = inClass.Length
              Projected = projected }

/// A test project's section of the profile, and its share of the totals.
type Section =
    { Lines: string list
      Fixed: float
      Projected: float
      /// Classes with covered mutants but none run, as "<covered> <class> in <project>".
      Unmeasured: string list }

let section (p: Fixed) : Section =
    let mine = costs |> List.filter (fun c -> c.Project = p.Name)
    let fixedTotal = p.CoverageRun + p.WarmStart + p.WarmBaseline + p.TestMap + p.FreshMap
    let rows = classes @ [ "unclassed" ] |> List.choose (classRow mine)

    let measured, unmeasured =
        rows |> List.partition (fun r -> not (Double.IsNaN r.Projected))

    let projectedProject = measured |> List.sumBy _.Projected

    // D3: actual over expected, for runs that ended on their own: warm runs of warm-class mutants, and
    // fresh-class mutants' fresh processes (not warm-class mutants that fell back to one).
    let finished =
        mine
        |> List.choose (fun c -> c.Run |> Option.map (fun r -> c.Class, r))
        |> List.filter (fun (_, r) -> r.Status <> "Timeout")

    let warmRatios =
        finished
        |> List.choose (fun (k, r) ->
            match k, r.Mode, r.Expected with
            | Some("warm" | "warmWide"), "warm", Some e when e > 0.0 -> Some(r.Duration / e)
            | _ -> None)
        |> Array.ofList
        |> Array.sort

    // Before M2 T3, fresh-class mutants ran cold, against the coverage run; since, in fresh servers, against
    // their expected time (the fresh-process map's units, or the coverage run for the whole suite).
    let freshRatios =
        if p.CoverageRun > 0.0 then
            finished
            |> List.filter (fun (k, r) -> k = Some "fresh" && r.Mode = "cold")
            |> List.map (fun (_, r) -> r.Duration / p.CoverageRun)
            |> Array.ofList
            |> Array.sort
        else
            [||]

    let freshServerRatios =
        finished
        |> List.choose (fun (k, r) ->
            match k, r.Mode, r.Expected with
            | Some "fresh", "fresh", Some e when e > 0.0 -> Some(r.Duration / e)
            | _ -> None)
        |> Array.ofList
        |> Array.sort

    // M2 T4: how near runs that finished came to their stall limit, where it was the shorter of the two limits.
    let stallLimited (r: Run) =
        match r.StallLimit, r.Limit with
        | Some s, Some l -> s < l
        | _ -> false

    let silences =
        finished
        |> List.choose (fun (_, r) ->
            match r.Silence, r.StallLimit with
            | Some q, Some s when stallLimited r -> Some(q / s)
            | _ -> None)
        |> Array.ofList
        |> Array.sort

    let runs = mine |> List.choose _.Run
    let timeouts = runs |> List.filter (fun r -> r.Status = "Timeout")
    let stalled = timeouts |> List.filter _.StalledAt.IsSome

    { Lines =
        [
            $"## {p.Name}"
            ""
            $"- **Tests:** {p.Tests}; **restarts:** {p.Restarts}"
            + (if p.PeakMemory > 0L then $"; **coverage run's peak memory:** {p.PeakMemory / 1048576L} MB" else "")
            $"- **Fixed costs:** {seconds fixedTotal}: coverage run {seconds p.CoverageRun}, warm start {seconds p.WarmStart}, warm baseline {seconds p.WarmBaseline}, per-test map {seconds p.TestMap}"
                + (if p.FreshUnits > 0 then $", fresh-process map {seconds p.FreshMap} ({p.FreshUnits} units)" else "")
            ""
            "| Class | Covered | Run | Elapsed (run) | Median | 90th | Max | Timeouts' share | Outcomes | Projected, all covered |"
            "|---|---|---|---|---|---|---|---|---|---|"
            yield! rows |> List.map _.Line
            ""
            $"Projected for every covered mutant: {hours projectedProject} of mutants, plus {seconds fixedTotal} fixed."
            ""

            if not timeouts.IsEmpty && runs |> List.exists _.StallLimit.IsSome then
                let wrong = finished |> List.filter (fun (_, r) -> r.StalledAt.IsSome) |> List.length
                let at = stalled |> List.sumBy _.StalledAt.Value
                let limits = stalled |> List.sumBy (fun r -> defaultArg r.Limit r.Duration)
                $"Stalls: {stalled.Length} of {timeouts.Length} timeouts went silent past their stall limit, {seconds at} in all where their time limits come to {seconds limits}; {wrong} run(s) that finished did."
                ""

            if silences.Length > 0 then
                $"Longest silence over the stall limit, for the {silences.Length} finished runs it could have stopped before their time limit: median {ratio (percentile 50.0 silences)}, 90th {ratio (percentile 90.0 silences)}, max {ratio (Array.last silences)}."
                ""

            if warmRatios.Length > 0 || freshRatios.Length > 0 || freshServerRatios.Length > 0 then
                "| Time over expected (runs without a timeout) | Runs | Median | 90th | 99th | Max |"
                "|---|---|---|---|---|---|"

                if warmRatios.Length > 0 then
                    $"| Warm, against the selected tests' solo times | {warmRatios.Length} | {ratio (percentile 50.0 warmRatios)} | {ratio (percentile 90.0 warmRatios)} | {ratio (percentile 99.0 warmRatios)} | {ratio (Array.last warmRatios)} |"

                if freshRatios.Length > 0 then
                    $"| Fresh, cold, against the coverage run | {freshRatios.Length} | {ratio (percentile 50.0 freshRatios)} | {ratio (percentile 90.0 freshRatios)} | {ratio (percentile 99.0 freshRatios)} | {ratio (Array.last freshRatios)} |"

                if freshServerRatios.Length > 0 then
                    $"| Fresh, in a server, against the expected time | {freshServerRatios.Length} | {ratio (percentile 50.0 freshServerRatios)} | {ratio (percentile 90.0 freshServerRatios)} | {ratio (percentile 99.0 freshServerRatios)} | {ratio (Array.last freshServerRatios)} |"

                ""
        ]
      Fixed = fixedTotal
      Projected = projectedProject
      Unmeasured = unmeasured |> List.map (fun r -> $"{r.Covered} {r.Class} in {p.Name}") }

let sections = fixedCosts |> List.map section
let projectedAll = sections |> List.sumBy _.Projected
let fixedAll = sections |> List.sumBy _.Fixed
let unmeasured = sections |> List.collect _.Unmeasured

let lines =
    [
        $"# Cost profile: {name}"
        ""
        $"- **Report:** `{reportPath}`"
        $"- **Machine:** {system}"
        match sample, perClass with
        | Some n, _ -> $"- **Run:** a sample of {n} mutants: projections scale each class's mean to all its covered mutants"
        | _, Some n ->
            $"- **Run:** at most {n} mutants per cost class and test project (`--sample-per-class`): projections scale each class's mean to all its covered mutants"
        | None, None -> "- **Run:** complete: projections are the measured totals"
        if processes > 1 then
            $"- **Parallel:** up to {processes} test processes at once, sharing the processors: each time is a run's own, but measured under that load (1.4 to 3 times a lone run's on M2's VM), so the projection overstates a serial run's time"
        ""
        yield! sections |> List.collect _.Lines
        $"## Total"
        ""
        $"Projected for every covered mutant: **{hours (projectedAll + fixedAll)}**: {hours projectedAll} of mutants and {seconds fixedAll} of fixed costs per test project, before builds and analysis, with test projects one after another."

        if not unmeasured.IsEmpty then
            ""
            let missing = unmeasured |> String.concat "; "
            $"**Not in the projection:** classes with covered mutants but none run: {missing}."
    ]

let text = String.concat "\n" lines + "\n"
printf "%s" text

options.TryFind "--out"
|> Option.iter (fun path ->
    File.WriteAllText(path, text)
    eprintfn "Written: %s" path)
