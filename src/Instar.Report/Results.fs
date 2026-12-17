/// Builds a report from what the engine produced: the generation's mutants and each test project's outcomes.
module Instar.Report.Results

open System
open System.IO
open System.Reflection
open System.Runtime.InteropServices
open Instar.Config.Settings
open Instar.FSharp.Generator
open Instar.Host
open Instar.Report.Model

/// One test project's run.
type TestRun =
    {
        /// The test project as the report shows it, such as its path relative to the root. Unique in a report.
        Name: string
        Result: ProjectResult
    }

let private ofHost =
    function
    | Instar.Host.MutantStatus.Killed -> Killed
    | Instar.Host.MutantStatus.Survived -> Survived
    | Instar.Host.MutantStatus.Timeout -> Timeout
    | Instar.Host.MutantStatus.RuntimeError -> RuntimeError
    | Instar.Host.MutantStatus.NoCoverage -> NoCoverage
    | Instar.Host.MutantStatus.Ignored -> Ignored
    | Instar.Host.MutantStatus.Pending -> Pending
    | other -> invalidArg "status" $"Unknown mutant status {other}."

let private ofHostClass =
    function
    | Instar.Host.CostClass.Warm -> Warm
    | Instar.Host.CostClass.WarmWide -> WarmWide
    | Instar.Host.CostClass.Fresh -> Fresh
    | other -> invalidArg "costClass" $"Unknown cost class {other}."

let private runOf (o: MutantOutcome) =
    {
        Mode =
            match o.Mode with
            | RunMode.Cold -> "cold"
            | RunMode.Fresh -> "fresh"
            | _ -> "warm"
        Status = ofHost o.Status
        Tests = Option.ofNullable o.Tests
        Selected = Option.ofNullable o.Selected
        Expected = Option.ofNullable o.Expected
        Limit = Option.ofNullable o.Limit
        StallLimit = Option.ofNullable o.StallLimit
        Silence = Option.ofNullable o.Silence
        StalledAt = Option.ofNullable o.StalledAt
        Check = Option.ofNullable o.Checked
        Duration = o.Duration
        Elapsed = o.Elapsed
    }

/// Whether a test project ran the mutant: not when no test of the project reaches it (NoCoverage), or when it was left
/// over (Pending).
let private tested (o: MutantOutcome) =
    o.Mode <> RunMode.None && o.Status <> Instar.Host.MutantStatus.NoCoverage

/// How one mutant's outcomes in several test projects combine: the strongest detection wins, the real-world trial's
/// rule, which the acceptance verdicts were recorded with. RuntimeError ranks as a detection there (the mutant crashed
/// a test run), as in the acceptance classes, though the score, following the schema's metrics, leaves it out. A test
/// project that hasn't run it (Pending, M2 decision D9) or withheld its verdict (Ignored) outranks Survived, since a
/// mutant counts as a survivor only when every test project that reaches it ran it (product plan §6.2); and Pending
/// outranks Ignored, as only another run can settle it.
let private rank =
    function
    | Killed -> 0
    | Timeout -> 1
    | RuntimeError -> 2
    | Pending -> 3
    | Ignored -> 4
    | Survived -> 5
    | NoCoverage -> 6
    | CompileError -> 7

/// "linux", "darwin" or "win32", as Node names them (the schema's examples).
let private platform () =
    if OperatingSystem.IsWindows() then "win32"
    elif OperatingSystem.IsMacOS() then "darwin"
    elif OperatingSystem.IsLinux() then "linux"
    else RuntimeInformation.OSDescription

/// Best effort, as the schema allows: the variables common CI services set.
let private ci () =
    let set (name: string) =
        match Environment.GetEnvironmentVariable name with
        | null
        | "" -> false
        | value -> not (value.Equals("false", StringComparison.OrdinalIgnoreCase)) && value <> "0"

    [
        "CI"
        "TF_BUILD"
        "GITHUB_ACTIONS"
        "GITLAB_CI"
        "JENKINS_URL"
        "TEAMCITY_VERSION"
        "BUILDKITE"
    ]
    |> List.exists set

/// The machine the run is on.
let currentSystem () =
    {
        Ci = ci ()
        Platform = platform ()
        OsDescription = RuntimeInformation.OSDescription
        OsVersion = string Environment.OSVersion.Version
        LogicalCores = Environment.ProcessorCount
        RamMegabytes = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1024L / 1024L
    }

let private informationalVersion (assembly: Assembly) =
    match assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>() with
    | null -> string (assembly.GetName().Version)
    // Drop the "+<commit>" build metadata.
    | a -> a.InformationalVersion.Split('+')[0]

/// Instar, with the compiler service it analyses with and the viewer its HTML report uses.
let instar () =
    {
        Name = "Instar"
        Version = Some(informationalVersion (Assembly.GetExecutingAssembly()))
        Dependencies =
            Map
                [
                    "FSharp.Compiler.Service",
                    informationalVersion typeof<FSharp.Compiler.CodeAnalysis.FSharpChecker>.Assembly
                    Html.Viewer, Html.ViewerVersion
                ]
    }

/// The report for a run. `notRun` gives the mutants deliberately left out of it (such as those outside a sample),
/// with the reason: they are Ignored, so they don't count towards the score. A mutant no test project reaches is
/// NoCoverage; a rolled-back site's mutants are CompileError, with the compile error `rolledBack` has for the site. A
/// mutant that a test project was stopped before running is Pending, unless another detected it (M2 decision D9).
let build
    (root: string)
    (thresholds: Thresholds)
    (generation: Generation.Generation)
    (rolledBack: Map<int, Rollback.CompileError>)
    (runs: TestRun list)
    (notRun: Map<int, string>)
    : Report =
    match runs |> List.countBy _.Name |> List.tryFind (fun (_, n) -> n > 1) with
    | Some(name, _) -> invalidArg (nameof runs) $"Two test runs are named \"{name}\"."
    | None -> ()

    // Test ids: numbered in run order, then by name. A killing test is listed even without coverage per test.
    let tests =
        [
            for run in runs ->
                run,
                Seq.append
                    (Seq.concat run.Result.TestsReaching.Values)
                    (run.Result.Outcomes |> Seq.choose (fun o -> Option.ofObj o.KilledBy))
                |> Seq.distinct
                |> Seq.sortWith (fun a b -> String.CompareOrdinal(a, b))
                |> List.ofSeq
        ]

    let testIds =
        tests
        |> List.collect (fun (run, names) -> names |> List.map (fun n -> run.Name, n))
        |> List.mapi (fun i key -> key, string (i + 1))
        |> Map.ofList

    let outcomes =
        [
            for run in runs do
                for o in run.Result.Outcomes -> o.Id, (run, o)
        ]
        |> List.groupBy fst
        |> List.map (fun (id, xs) -> id, List.map snd xs)
        |> Map.ofList

    /// One report entry for mutants that are the same change at the same place: one mutant, or a file's mutants in
    /// each project that compiles it (a linked file gets a site per project). Their outcomes combine as one's do
    /// across test projects; the entry takes the lowest id.
    let result (same: (Generation.NumberedSite * int * Sites.Mutant) list) =
        let ids = same |> List.map (fun (_, id, _) -> id)
        let _, _, m = same.Head

        let live =
            same
            |> List.filter (fun (s, _, _) -> not s.Dropped)
            |> List.map (fun (_, id, _) -> id)

        let ranAll =
            live
            |> List.collect (fun id -> outcomes |> Map.tryFind id |> Option.defaultValue [])

        // Test projects that reach the mutant but didn't run it: a per-class sample (`--sample-per-class`) chooses per
        // test project.
        // Only the ids sent to run: with `--sample`, a linked file's copy left out of the sample isn't skipped.
        let sent = live |> List.filter (notRun.ContainsKey >> not)

        let covering =
            runs |> List.filter (fun r -> sent |> List.exists r.Result.Covered.Contains)

        let skipped =
            covering
            |> List.filter (fun r -> not (ranAll |> List.exists (fun (r2, o) -> r2.Name = r.Name && tested o)))

        let perClassReason =
            "not run: outside the per-class sample of each test project that reaches it"

        let status, reason, duration =
            match live, ranAll with
            | [], _ ->
                let cause =
                    same
                    |> List.tryPick (fun (s, _, _) -> rolledBack |> Map.tryFind s.Id)
                    |> Option.map (fun e -> $" ({e.Code}: {e.Message})")
                    |> Option.defaultValue ""

                CompileError, $"rolled back: the instrumented build didn't compile with it{cause}", None
            | _, [] ->
                match live |> List.tryPick (fun id -> Map.tryFind id notRun) with
                | Some why -> Ignored, why, None
                | None when not covering.IsEmpty -> Ignored, perClassReason, None
                | None -> NoCoverage, "no test project ran it", None
            // Only NoCoverage from the projects that don't reach it, while those that do skipped it.
            | _, ran when
                not covering.IsEmpty
                && ran
                   |> List.forall (fun (_, o) -> not (tested o) && o.Status <> Instar.Host.MutantStatus.Pending)
                ->
                Ignored, perClassReason, None
            | _, ran ->
                let combined = ran |> List.map (fun (run, o) -> run, o, ofHost o.Status)
                let best = combined |> List.map (fun (_, _, s) -> s) |> List.minBy rank

                let reasons =
                    [
                        for run, o, s in combined do
                            if s = best then
                                // An interrupt stops every project alike: which had the mutant left says nothing.
                                if runs.Length = 1 || (s = Pending && not run.Result.Failed) then
                                    o.Note
                                else
                                    $"{run.Name}: {o.Note}"
                    ]

                let total =
                    if ran |> List.exists (snd >> tested) || best = NoCoverage then
                        Some(ran |> List.sumBy (fun (_, o) -> o.Duration.Ticks) |> TimeSpan.FromTicks)
                    else
                        None

                // Not run everywhere, and survived where it was: worth knowing.
                let survivedIn =
                    match combined |> List.filter (fun (_, _, s) -> best = Pending && s = Survived) with
                    | [] -> ""
                    | some ->
                        survivedOthers
                        + (some |> List.map (fun (r, _, _) -> r.Name) |> String.concat ", ")

                // A survivor only when every test project that reaches it ran it (product plan §6.2.7).
                if best = Survived && not skipped.IsEmpty then
                    let names = skipped |> List.map _.Name |> String.concat ", "

                    Ignored,
                    $"survived the test projects that ran it, but {names} reaches it and didn't run it (outside its per-class sample), so no verdict",
                    total
                else
                    best, String.concat "; " (List.distinct reasons) + survivedIn, total

        {
            Id = string (List.min ids)
            MutatorName = m.Mutator
            Binding =
                let site, _, _ = same.Head
                site.Site.Enclosing
            Replacement = Some m.Replacement
            Location =
                {
                    Start =
                        {
                            Line = m.Start.Line
                            Column = m.Start.Column
                        }
                    End =
                        {
                            Line = m.End.Line
                            Column = m.End.Column
                        }
                }
            Status = status
            StatusReason = Some reason
            Static =
                runs
                |> List.exists (fun r -> ids |> List.exists r.Result.OncePerProcess.Contains)
            CoveredBy =
                [
                    for run in runs do
                        for id in ids do
                            match run.Result.TestsReaching.TryGetValue id with
                            | true, names ->
                                for n in names do
                                    yield testIds[run.Name, n]
                            | _ -> ()
                ]
                |> List.distinct
            KilledBy =
                ranAll
                |> List.choose (fun (run, o) ->
                    Option.ofObj o.KilledBy |> Option.map (fun name -> testIds[run.Name, name]))
                |> List.distinct
            Duration = duration
            TestsCompleted =
                match ranAll |> List.filter (fun (_, o) -> tested o) with
                | [] -> None
                | ran when ran |> List.forall (fun (_, o) -> o.Tests.HasValue) ->
                    Some(ran |> List.sumBy (fun (_, o) -> o.Tests.Value))
                | _ -> None
            Costs =
                [
                    for run in runs do
                        let reached = live |> List.filter run.Result.Covered.Contains

                        if not reached.IsEmpty then
                            {
                                TestProject = run.Name
                                Class =
                                    reached
                                    |> List.tryPick (fun id ->
                                        match run.Result.Planned.TryGetValue id with
                                        | true, c -> Some(ofHostClass c)
                                        | _ -> None)
                                // A file linked into several projects has a mutant per project: the first that ran
                                // stands for the rest.
                                Run =
                                    ranAll
                                    |> List.tryFind (fun (r, o) -> r.Name = run.Name && tested o)
                                    |> Option.map (snd >> runOf)
                            }
                ]
        }

    let relative (file: string) =
        Path.GetRelativePath(root, file).Replace('\\', '/')

    let files =
        generation.Sites
        |> List.groupBy _.File
        |> List.map (fun (file, sites) ->
            relative file,
            {
                Language = "fsharp"
                Source = File.ReadAllText file
                Mutants =
                    sites
                    |> List.sortBy _.Id
                    |> List.collect (fun site -> Generation.mutants site |> List.map (fun (id, m) -> site, id, m))
                    |> List.groupBy (fun (_, _, m) -> m.Start, m.End, m.Mutator, m.Replacement)
                    |> List.map (snd >> result)
            })

    match files |> List.countBy fst |> List.tryFind (fun (_, n) -> n > 1) with
    | Some(path, _) -> invalidArg (nameof generation) $"Two source files map to the report path \"{path}\"."
    | None -> ()

    {
        ProjectRoot = Some root
        Thresholds = thresholds
        Files = Map.ofList files
        TestFiles =
            Map
                [
                    for run, names in tests do
                        if not names.IsEmpty then
                            run.Name,
                            {
                                Tests = names |> List.map (fun n -> { Id = testIds[run.Name, n]; Name = n })
                            }
                ]
        Framework = Some(instar ())
        System = Some(currentSystem ())
        Performance = None
        Config = None
        Build = None
        Estimate = None
        TestProjects =
            [
                for run in runs ->
                    {
                        Name = run.Name
                        Tests = run.Result.Tests
                        CoverageRun = run.Result.ColdBaseline
                        WarmStart = run.Result.WarmStart
                        WarmBaseline = run.Result.WarmBaseline
                        TestMap = run.Result.TestMap
                        FreshMap = run.Result.FreshMap
                        FreshUnits = run.Result.FreshUnits
                        PeakMemory = run.Result.PeakMemory
                        Restarts = run.Result.Restarts
                        Incomplete = Option.ofObj run.Result.Incomplete
                        Mutants =
                            run.Result.Outcomes
                            |> Seq.sumBy (fun o -> o.Elapsed.Ticks)
                            |> TimeSpan.FromTicks
                    }
            ]
    }
