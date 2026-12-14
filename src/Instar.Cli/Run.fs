/// `instar run`: discovery, the builds, generation, the tests and the reports, end to end (M1 decision D5).
module Instar.Cli.Run

open System
open System.Diagnostics
open System.IO
open System.Text.Json.Nodes
open Instar.Build
open Instar.Config
open Instar.Config.Settings
open Instar.FSharp.Generator
open Instar.Host
open Instar.Report

/// The run can't produce verdicts: exit code 4, with what went wrong.
exception CannotRun of problems: string list

/// The run needs an option it wasn't given (exit 2): changed code outside a git repository needs --full.
exception NeedsOption of problem: string

let private fail (problem: string) = raise (CannotRun [ problem ])

let private orFail =
    function
    | Ok value -> value
    | Error(problem: string) -> fail problem

/// The case rule of the file system, for matching paths: by operating system, as macOS and Windows volumes ignore case
/// by default. A case-sensitive APFS volume is matched as if it ignored case (known, for M2: two projects differing
/// only in case are reported as one name).
let ignoreCase = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()

/// How long one restore, build or test-assembly query may take.
let private buildTimeout = TimeSpan.FromMinutes 30.0

/// Rollback rounds after the first instrumented build.
let private maxRollbackRounds = 5

/// How many survivors the console lists without --verbose.
let private survivorsShown = 20

/// The console and the run's log file. Everything goes to the log; progress also to the console, and details too
/// with --verbose. Safe to use from the host's threads.
type private Output =
    {
        /// Progress: to the console and the log.
        Say: string -> unit
        /// To the console only with --verbose; always to the log.
        Detail: string -> unit
        /// Lines for the log only, such as a step's full output.
        Log: string list -> unit
    }

/// The output for a run, writing one line at a time from any thread.
let private output (out: TextWriter) (log: StreamWriter) (verbose: bool) : Output =
    let gate = obj ()

    {
        Say =
            fun line ->
                lock gate (fun () ->
                    out.WriteLine line
                    log.WriteLine line)
        Detail =
            fun line ->
                lock gate (fun () ->
                    if verbose then
                        out.WriteLine line

                    log.WriteLine line)
        Log =
            fun lines ->
                lock gate (fun () ->
                    for line in lines do
                        log.WriteLine line)
    }

let private seconds (t: TimeSpan) = $"{t.TotalSeconds:F1} s"

let private plural (n: int) (noun: string) =
    if n = 1 then $"1 {noun}" else $"{n} {noun}s"

/// MSBuild's error lines from a step's output, for the console: the full output goes to the log.
let private errorLines (step: InstrumentedBuild.Step) =
    let errors =
        InstrumentedBuild.output step
        |> List.filter (fun l -> l.Contains(": error ", StringComparison.Ordinal))
        |> List.distinct

    if errors.IsEmpty then
        InstrumentedBuild.output step |> List.rev |> List.truncate 20 |> List.rev
    else
        errors |> List.truncate 20

/// The mutators switched on: the defaults, changed by the configuration's `mutators`.
let private mutators (settings: Settings) =
    settings.Mutators
    |> Map.fold (fun enabled name on -> if on then Set.add name enabled else Set.remove name enabled) Mutators.names

/// Test projects named by patterns, from the solution's projects (to restore before their facts are read).
let private matching (patterns: PathPattern list) (projects: string list) =
    projects
    |> List.filter (fun p ->
        patterns
        |> List.exists (fun pattern ->
            (Glob.toRegex ignoreCase pattern.Pattern)
                .IsMatch(Path.GetRelativePath(pattern.Base, p).Replace('\\', '/'))))

/// MSBuild's artifacts folder keys build output by project name, so two projects with one name in a build would
/// overwrite each other's output: an error for each name that clashes.
let internal checkNames (facts: Discovery.ProjectFacts list) (tests: Discovery.ProjectFacts list) =
    // One project can be spelt in two cases where the file system ignores case.
    let key (path: string) =
        if ignoreCase then path.ToLowerInvariant() else path

    let byPath = facts |> List.map (fun f -> key f.Path, f) |> Map.ofList

    // The projects in the build, by key, each with the first spelling met.
    let rec closure (seen: Map<string, string>) (pending: string list) =
        match pending with
        | [] -> seen
        | p :: rest when seen.ContainsKey(key p) -> closure seen rest
        | p :: rest ->
            let references =
                byPath
                |> Map.tryFind (key p)
                |> Option.map _.References
                |> Option.defaultValue []

            closure (seen.Add(key p, p)) (references @ rest)

    let built = closure Map.empty (tests |> List.map _.Path) |> Map.values

    let clashes =
        built
        |> Seq.groupBy (fun p -> Path.GetFileNameWithoutExtension(p).ToLowerInvariant())
        |> Seq.filter (fun (_, ps) -> Seq.length ps > 1)
        |> List.ofSeq

    if clashes.IsEmpty then
        Ok()
    else
        Error
            [
                for _, ps in clashes ->
                    let paths = ps |> Seq.sort |> String.concat ", "
                    $"two projects in the build have the same name, so their build output would collide: {paths}"
            ]

/// Chooses which live mutants to run for `--sample`, and what the rest are reported as.
let sample (settings: Settings) (live: int list) : int list * Map<int, string> * int option =
    match settings.Sample with
    | Some n when n < live.Length ->
        let seed = settings.Seed |> Option.defaultWith (fun () -> Random.Shared.Next())
        // Without repeats: the first n of a shuffle, the same for the same seed and mutants.
        let shuffled = List.toArray live
        Random(seed).Shuffle shuffled
        let chosen = Array.take n shuffled
        let chosenSet = set chosen

        let reason = $"not in the sample (--sample {n} --seed {seed})"

        chosen |> List.ofArray |> List.sort,
        live
        |> List.filter (chosenSet.Contains >> not)
        |> List.map (fun id -> id, reason)
        |> Map.ofList,
        Some seed
    | _ when settings.SamplePerClass.IsSome ->
        // The host chooses per test project and cost class, which only it knows: every live mutant goes to it.
        live, Map.empty, Some(settings.Seed |> Option.defaultWith (fun () -> Random.Shared.Next()))
    | _ -> live, Map.empty, settings.Seed

/// One test project's assemblies to run, from its (framework, path) targets. `targetFramework` picks among several, as
/// for analysis; a project with one framework runs as built (FSharpLint's tests target net10.0 only, while its
/// libraries are analysed for net9.0). Empty when the setting names none of several.
let testTargets (wanted: string option) (targets: (string * string) list) =
    match wanted with
    | Some f when targets.Length > 1 ->
        targets
        |> List.filter (fun (framework, _) -> String.Equals(framework, f, StringComparison.OrdinalIgnoreCase))
    | _ -> targets

/// The settings a report records as its `config`.
let private config (settings: Settings) (root: string) (seed: int option) =
    let shown (p: PathPattern) =
        Path.GetRelativePath(root, Path.Combine(p.Base, p.Pattern)).Replace('\\', '/')

    let list (patterns: PathPattern list) =
        JsonArray(
            patterns
            |> List.map (fun p -> JsonValue.Create(shown p) :> JsonNode)
            |> Array.ofList
        )

    let o = JsonObject()

    settings.ConfigFile
    |> Option.iter (fun f -> o["configFile"] <- JsonValue.Create(Path.GetRelativePath(root, f).Replace('\\', '/')))

    o["mutate"] <- list settings.Mutate
    o["tests"] <- list settings.Tests

    settings.TargetFramework
    |> Option.iter (fun f -> o["targetFramework"] <- JsonValue.Create f)

    let mutators = JsonObject()

    for KeyValue(name, on) in settings.Mutators do
        mutators[name] <- JsonValue.Create on

    o["mutators"] <- mutators

    o["thresholds"] <-
        JsonObject(
            dict
                [
                    "high", JsonValue.Create settings.Thresholds.High :> JsonNode
                    "low", JsonValue.Create settings.Thresholds.Low
                    "break", JsonValue.Create settings.Thresholds.Break
                ]
        )

    o["timeouts"] <-
        JsonObject(
            dict
                [
                    "baselineSeconds", JsonValue.Create settings.Timeouts.BaselineSeconds :> JsonNode
                    "extraSeconds", JsonValue.Create settings.Timeouts.ExtraSeconds
                ]
        )

    settings.Sample |> Option.iter (fun n -> o["sample"] <- JsonValue.Create n)

    settings.SamplePerClass
    |> Option.iter (fun n -> o["samplePerClass"] <- JsonValue.Create n)

    seed |> Option.iter (fun s -> o["seed"] <- JsonValue.Create s)

    if not settings.MutateFiles.IsEmpty then
        o["mutateFiles"] <- list settings.MutateFiles

    if not settings.Exclude.IsEmpty then
        o["exclude"] <- list settings.Exclude

    if not settings.SampleClasses.IsEmpty then
        o["sampleClasses"] <-
            JsonArray(
                settings.SampleClasses
                |> List.map (fun c -> JsonValue.Create c :> JsonNode)
                |> Array.ofList
            )

    settings.FreshTests
    |> Option.iter (fun v -> o["freshTests"] <- JsonValue.Create v)

    o

/// A test assembly to run: its project, framework and path, and its name in the report.
type private TestAssembly =
    {
        Project: string
        Framework: string
        Path: string
        Name: string
    }

/// A path as the console shows it: relative to the working directory, with `/`.
let private relativeTo (root: string) (path: string) =
    Path.GetRelativePath(root, path).Replace('\\', '/')

/// What the first phase leaves for the instrumented build and the tests.
type private Planned =
    {
        Solution: string
        /// The code changed since the base branch; None with --full.
        Changed: Changes.Changed option
        /// The build's settings, for the test projects.
        Build: InstrumentedBuild.Settings
        Globals: (string * string) list
        Selection: Discovery.Selection
        /// The instrumented code, with the given sites rolled back.
        Generate: Set<int> -> Generation.Generation
    }

/// The first phase's outcome.
type private Plan =
    /// The changed code holds no mutant: the run ends successfully, saying so, before the instrumented build.
    | NothingToMutate of message: string
    /// Mutants to build instrumented and test.
    | Mutants of Planned

/// The first phase: the solution, changed code, discovery, the plain build, analysis and the first generation.
let private plan (version: string) (settings: Settings) (o: Output) : Plan =
    let root = settings.WorkingDirectory
    let shown = relativeTo root

    let solution = Solution.find root |> orFail
    o.Say $"Instar {version.Split('+')[0]}: {shown solution}"

    // The code changed since the base branch, by default; everything with --full (M2 decision D5). Found first: it's
    // cheap, and a run that can't find it shouldn't build anything.
    let changed =
        if settings.Full then
            None
        else
            match Changes.find root settings.Since with
            | Ok c -> Some c
            | Error Changes.NotARepository ->
                raise (
                    NeedsOption
                        $"{shown root} isn't in a git repository, so Instar can't tell which code changed: pass --full to mutate everything"
                )
            | Error(Changes.NoBaseRef [ r ]) ->
                raise (
                    NeedsOption
                        $"no commit or ref named {r} (from --since, or \"since\" in instar.json): fetch it, or pass --full to mutate everything"
                )
            | Error(Changes.NoBaseRef tried) ->
                let refs = String.concat ", " tried

                raise (
                    NeedsOption
                        $"no base branch to compare with (tried {refs}): pass --since <ref>, set \"since\" in instar.json, or pass --full"
                )
            | Error(Changes.NoMergeBase r) ->
                fail
                    $"HEAD and {r} have no common commit here, as in a shallow clone: fetch the history (actions/checkout's fetch-depth: 0), or pass --full"
            | Error(Changes.GitFailed(command, output)) -> fail $"{command} failed: {output}"

    let build: InstrumentedBuild.Settings =
        {
            Root = root
            Output = settings.Output
            Projects = []
            Configuration = "Debug"
            Timeout = buildTimeout
        }

    let globals = InstrumentedBuild.globalProperties build

    let step (name: string) (result: InstrumentedBuild.Step) =
        o.Log(InstrumentedBuild.output result)

        if not (InstrumentedBuild.succeeded result) then
            raise (CannotRun($"{name} failed:" :: (errorLines result |> List.map (fun l -> "  " + l))))

        o.Say $"{name}: {seconds result.Duration}"

    // 1. Discovery: restore what may hold tests (the whole solution, or the test projects named), then read each
    //    project's facts through MSBuild.
    let inSolution = Solution.projects solution |> orFail

    let toRestore =
        if settings.Tests.IsEmpty then
            [ solution ]
        else
            match matching settings.Tests inSolution with
            | [] -> [ solution ] // discovery reports the patterns that match nothing
            | named -> named

    step "Restore" (InstrumentedBuild.restore { build with Projects = toRestore })

    let facts =
        inSolution
        |> List.map (fun p -> async { return p, Solution.facts root globals p })
        |> fun jobs -> Async.Parallel(jobs, max 1 (Environment.ProcessorCount / 2))
        |> Async.RunSynchronously
        |> List.ofArray
        |> List.choose (function
            | _, Ok f -> Some f
            | p, Error e ->
                o.Say $"Skipped {shown p}: MSBuild can't evaluate it (see the log)."
                o.Log [ e ]
                None)

    let selection =
        match Discovery.select ignoreCase settings facts with
        | Ok s -> s
        | Error problems -> raise (CannotRun problems)

    match checkNames facts selection.Tests with
    | Ok() -> ()
    | Error problems -> raise (CannotRun problems)

    let names (ps: Discovery.ProjectFacts list) =
        ps
        |> List.map (_.Path >> Path.GetFileNameWithoutExtension)
        |> String.concat ", "

    o.Say $"Test projects: {names selection.Tests}"
    o.Say $"Mutating: {names selection.Mutate}"

    let build =
        { build with
            Projects = selection.Tests |> List.map _.Path
        }

    // 2. The plain build (analysis reads referenced projects' assemblies), analysis and generation, and the
    //    instrumented build with rollback.
    step "Build" (InstrumentedBuild.plainBuild build)

    let watch = Stopwatch.StartNew()

    // The framework to analyse each project for: `targetFramework` only for a project that lists it among several in
    // `<TargetFrameworks>`. A project with one framework is loaded as it is (given another, MSBuild would evaluate it
    // for a framework it doesn't build), and a multi-targeted one without the setting for its first framework.
    let analysisFramework (project: string) =
        settings.TargetFramework
        |> Option.filter (fun wanted ->
            let properties =
                Msbuild.properties root globals project [ "TargetFrameworks" ] |> orFail

            let frameworks =
                properties["TargetFrameworks"]
                    .Split(';', StringSplitOptions.RemoveEmptyEntries ||| StringSplitOptions.TrimEntries)

            let listed =
                frameworks
                |> Array.exists (fun f -> String.Equals(f, wanted, StringComparison.OrdinalIgnoreCase))

            if frameworks.Length > 1 && not listed then
                o.Say(
                    $"Note: {shown project} doesn't build for {wanted}; it's analysed for its first framework, "
                    + frameworks[0]
                )

            listed)

    let analyses =
        Projects.loadAndAnalyze
            ignoreCase
            root
            globals
            { Sites.defaultOptions with
                Mutators = mutators settings
            }
            (Projects.isUserSource ignoreCase root [ settings.Output ])
            [
                for p in selection.Mutate ->
                    {
                        Path = p.Path
                        TargetFramework = analysisFramework p.Path
                    }
            ]
        |> List.map orFail

    for a in analyses do
        if not a.Errors.IsEmpty then
            o.Detail $"{shown a.Path}: the compiler service reported {a.Errors.Length} errors (see the log)."
            o.Log a.Errors

    // Narrowing: source files to mutate (`mutate` entries that aren't projects) and never to (`exclude`), then changed
    // code. Out-of-scope sites aren't instrumented at all (no verdict reuse in v0.1).
    let matchesAny (patterns: PathPattern list) (file: string) =
        patterns
        |> List.exists (fun p -> Glob.isMatch ignoreCase p.Pattern (Path.GetRelativePath(p.Base, file)))

    let fileWanted (file: string) =
        (settings.MutateFiles.IsEmpty || matchesAny settings.MutateFiles file)
        && not (matchesAny settings.Exclude file)

    let inChange = changed |> Option.map (Changes.overlaps ignoreCase)

    let siteWanted (file: string) (site: Sites.Site) =
        match inChange with
        | None -> true
        | Some overlaps -> overlaps file (fst site.Declaration) (snd site.Declaration)

    // A source-file pattern that matches nothing is a mistake (a typo would otherwise leave nothing to mutate, and a
    // changed-code run would end successfully having tested nothing).
    let analysedFiles =
        analyses |> List.collect (fun a -> a.Files |> List.map _.File.Path)

    for p in settings.MutateFiles do
        if not (analysedFiles |> List.exists (fun f -> matchesAny [ p ] f)) then
            fail $"mutate: \"{p.Pattern}\" matches no source file of the projects to mutate"

    let mutantsIn (analyses: Projects.ProjectAnalysis list) =
        analyses
        |> List.sumBy (fun a -> a.Files |> List.sumBy (fun f -> f.Sites |> List.sumBy _.Mutants.Length))

    let allMutants = mutantsIn analyses

    let filtered =
        [
            for a in analyses ->
                { a with
                    Files = a.Files |> List.filter (fun f -> fileWanted f.File.Path)
                }
        ]

    if allMutants > 0 && mutantsIn filtered = 0 then
        fail "mutate and exclude leave no mutant: they filter out every source file that has one"

    let analyses =
        [
            for a in analyses ->
                { a with
                    Files =
                        [
                            for f in a.Files do
                                if fileWanted f.File.Path then
                                    { f with
                                        Sites = f.Sites |> List.filter (siteWanted f.File.Path)
                                    }
                        ]
                }
        ]

    match changed with
    | Some c ->
        let inScope = mutantsIn analyses
        let short = c.MergeBase.Substring(0, min 7 c.MergeBase.Length)

        let mutants = plural inScope "mutant"

        o.Say
            $"Scope: the code changed since {c.BaseRef} (merge base {short}): {mutants} of {allMutants}; --full mutates everything"
    | None -> ()

    let generate dropped =
        Generation.generate root (InstrumentedBuild.generatedPath build) 1 dropped analyses

    let first =
        try
            generate Set.empty
        with :? ArgumentException as e ->
            fail e.Message

    let mutantCount = first.Sites |> List.sumBy (fun s -> s.Site.Mutants.Length)
    let fileCount = first.Sites |> List.distinctBy _.File |> List.length
    let mutants = plural mutantCount "mutant"
    let files = plural fileCount "file"
    o.Say $"Analysis: {mutants} in {files}, {seconds watch.Elapsed}"

    let filtersNote =
        if settings.MutateFiles.IsEmpty && settings.Exclude.IsEmpty then
            ""
        else
            " in the files mutate and exclude leave"

    match changed with
    | Some c when mutantCount = 0 ->
        NothingToMutate
            $"Nothing to mutate: no code Instar's mutators change has changed since {c.BaseRef}{filtersNote}. --full mutates everything."
    | _ ->
        if mutantCount = 0 then
            fail "no mutants: the projects to mutate have no code Instar's mutators change"

        Mutants
            {
                Solution = solution
                Changed = changed
                Build = build
                Globals = globals
                Selection = selection
                Generate = generate
            }

/// The second phase: the instrumented build with rollback, the tests and the reports. Returns the exit code.
let private test (settings: Settings) (o: Output) (runFolder: string) (started: Stopwatch) (planned: Planned) =
    let root = settings.WorkingDirectory
    let shown = relativeTo root

    let {
            Solution = solution
            Changed = changed
            Build = build
            Globals = globals
            Selection = selection
            Generate = generate
        } =
        planned

    let instrumented =
        InstrumentedBuild.build build ignoreCase maxRollbackRounds generate

    for round in instrumented.Rounds do
        o.Log(InstrumentedBuild.output round.Step)

    let generation, built =
        match instrumented.Outcome with
        | InstrumentedBuild.Built(g, s) -> g, s
        | InstrumentedBuild.Failed mapping ->
            raise (
                CannotRun(
                    "the instrumented build failed, and rolling back mutants didn't fix it:"
                    :: [
                        for e in mapping.Unmapped |> List.truncate 20 ->
                            $"  {e.File}({e.Line},{e.Column}): {e.Code}: {e.Message}"
                    ]
                )
            )

    let dropped = generation.Sites |> List.filter _.Dropped

    let rolledBack =
        if dropped.IsEmpty then
            ""
        else
            let count = dropped |> List.sumBy (fun s -> s.Site.Mutants.Length)
            let rounds = instrumented.Rounds.Length
            let mutants = plural count "mutant"
            let builds = plural rounds "failed build"
            $"; {mutants} rolled back (compile errors), after {builds}"

    o.Say $"Instrumented build: {seconds built.Duration}{rolledBack}"

    // 3. The tests.
    let assemblies =
        [
            for project in selection.Tests do
                let targets = Msbuild.targets root globals project.Path |> orFail

                let chosen = testTargets settings.TargetFramework targets

                if chosen.IsEmpty then
                    match settings.TargetFramework with
                    | Some f ->
                        let built = targets |> List.map fst |> String.concat ", "
                        fail $"{shown project.Path} doesn't build for {f} (it builds for {built})"
                    | None -> fail $"{shown project.Path} has no target framework to test"

                for framework, path in chosen ->
                    {
                        Project = project.Path
                        Framework = framework
                        Path = path
                        Name =
                            if chosen.Length > 1 then
                                $"{shown project.Path} ({framework})"
                            else
                                shown project.Path
                    }
        ]

    let live =
        [
            for s in generation.Sites do
                if not s.Dropped then
                    yield! Generation.mutants s |> List.map fst
        ]

    let toRun, notRun, seed = sample settings live

    if toRun.Length < live.Length then
        o.Say $"Sample: {toRun.Length} of {live.Length} mutants (--seed {seed.Value} repeats it)"

    settings.SamplePerClass
    |> Option.iter (fun n ->
        o.Say
            $"Sample: at most {n} mutants of each cost class in each test project, for profiling (--seed {seed.Value} repeats it)")

    let setup = started.Elapsed

    let options =
        HostOptions(
            BaselineTimeout = TimeSpan.FromSeconds(float settings.Timeouts.BaselineSeconds),
            ExtraTimeout = TimeSpan.FromSeconds(float settings.Timeouts.ExtraSeconds),
            SamplePerClass = Option.toNullable settings.SamplePerClass,
            Seed = defaultArg seed 0,
            FreshTests =
                (match settings.FreshTests with
                 | Some "selected" -> FreshTests.Selected
                 | Some "all" -> FreshTests.All
                 | Some "both" -> FreshTests.Both
                 | _ -> FreshTests.Auto),
            SampleClasses =
                (if settings.SampleClasses.IsEmpty then
                     null
                 else
                     Collections.Generic.HashSet(
                         settings.SampleClasses
                         |> List.map (function
                             | "warm" -> CostClass.Warm
                             | "warmWide" -> CostClass.WarmWide
                             | _ -> CostClass.Fresh)
                     )),
            InstanceLazy =
                Collections.Generic.HashSet(
                    [
                        for s in generation.Sites do
                            if s.Site.InstanceLazy && not s.Dropped then
                                yield! Generation.mutants s |> List.map fst
                    ]
                ),
            Log = Action<string> o.Detail
        )

    let runs =
        [
            for i, a in List.indexed assemblies do
                let shortName =
                    if a.Name.EndsWith ")" then
                        $"{Path.GetFileNameWithoutExtension a.Project} ({a.Framework})"
                    else
                        Path.GetFileNameWithoutExtension a.Project

                o.Say $"Testing with {shortName} ({i + 1} of {assemblies.Length})"
                let watch = Stopwatch.StartNew()

                let result =
                    try
                        // GetResult throws the task's own exception, not an AggregateException. Every live mutant goes
                        // in, so a sample's report still classes the ones it leaves out (their cost profile).
                        ProjectRunner
                            .RunAsync(a.Path, live, generation.NextId, Path.Combine(runFolder, "work"), options, toRun)
                            .GetAwaiter()
                            .GetResult()
                    with
                    | :? BaselineFailedException as e ->
                        fail
                            $"{a.Name}: the tests must pass with no mutant active, or no verdict can be trusted: {e.Message}"
                    | :? FrameworkFailureException as e -> fail $"{a.Name}: {e.Message}"

                let mutantsToRun = plural toRun.Length "mutant"

                let count status =
                    result.Outcomes |> Seq.filter (fun x -> x.Status = status) |> Seq.length

                o.Say(
                    $"  {toRun |> List.filter result.Covered.Contains |> List.length} of {mutantsToRun} reached"
                    + (if settings.SamplePerClass.IsSome then
                           $", {result.Outcomes |> Seq.filter (fun x -> x.Mode <> RunMode.None) |> Seq.length} run in the per-class sample; "
                       else
                           "; ")
                    + $"{count MutantStatus.Killed} killed, {count MutantStatus.Survived} survived, "
                    + $"{count MutantStatus.Timeout} timed out, {count MutantStatus.RuntimeError} crashed, "
                    + $"{count MutantStatus.Ignored} without a verdict; {seconds watch.Elapsed}"
                )

                if result.FreshCompared > 0 then
                    let differing =
                        if result.FreshDiffering.Count = 0 then
                            "all in the same class"
                        else
                            let ids = result.FreshDiffering |> Seq.map (sprintf "#%d") |> String.concat ", "
                            $"{result.FreshDiffering.Count} in another class: {ids}"

                    o.Say $"  fresh runs both ways: {result.FreshCompared} compared, {differing}"

                yield ({ Name = a.Name; Result = result }: Results.TestRun)
        ]

    // 4. The reports.
    let baselines =
        runs |> List.sumBy (fun r -> r.Result.ColdBaseline.Ticks) |> TimeSpan.FromTicks

    let testing = started.Elapsed - setup

    let report =
        { Results.build root settings.Thresholds generation runs notRun with
            Config = Some(config settings root seed)
            Performance =
                Some
                    {
                        Setup = setup
                        InitialRun = baselines
                        Mutation = max TimeSpan.Zero (testing - baselines)
                    }
        }

    let written =
        Reports.write runFolder (Path.GetFileNameWithoutExtension solution) report

    o.Say ""

    for line in Summary.lines (if settings.Verbose then None else Some survivorsShown) report do
        o.Say line

    changed
    |> Option.iter (fun c -> o.Say $"The score covers the code changed since {c.BaseRef}; --full covers all the code.")

    o.Say ""
    o.Say $"Reports: {shown written.Html}"
    o.Say $"         {shown written.Json}"
    o.Say $"Done in {seconds started.Elapsed}."

    if Metrics.belowBreak settings.Thresholds (Metrics.ofReport report) then
        ExitCode.BelowThreshold
    else
        ExitCode.Success

/// The run, phase by phase. Returns the exit code.
let private execute (version: string) (settings: Settings) (o: Output) (runFolder: string) (started: Stopwatch) =
    match plan version settings o with
    | NothingToMutate message ->
        o.Say message
        ExitCode.Success
    | Mutants planned -> test settings o runFolder started planned

/// Prepares Instar's folder and claims a run folder, `<output>/runs/<local time>`, by creating its log: a second run
/// started in the same second gets the next suffix.
let private claimRunFolder (settings: Settings) =
    InstrumentedBuild.prepareOutput settings.Output
    // For editors: an instar.json with "$schema": ".instar/instar.schema.json" gets completion and checks.
    File.WriteAllText(Path.Combine(settings.Output, "instar.schema.json"), Schema.text ())
    let stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss")

    Seq.initInfinite (fun i -> Path.Combine(settings.Output, "runs", (if i = 0 then stamp else $"{stamp}-{i + 1}")))
    |> Seq.pick (fun folder ->
        Directory.CreateDirectory folder |> ignore
        let logPath = Path.Combine(folder, "instar.log")

        try
            let stream =
                new FileStream(logPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read)

            Some(folder, logPath, new StreamWriter(stream, AutoFlush = true))
        with :? IOException when File.Exists logPath ->
            None)

/// Runs `instar run` with loaded settings, writing progress to `out` and problems to `err`; returns the exit code.
let run (version: string) (settings: Settings) (out: TextWriter) (err: TextWriter) : int =
    let started = Stopwatch.StartNew()

    match
        (try
            Ok(claimRunFolder settings)
         with e ->
             Error e)
    with
    | Error e ->
        err.WriteLine $"ERROR: can't write to Instar's folder, {settings.Output}: {e.Message}"
        ExitCode.CannotRun
    | Ok(folder, logPath, writer) ->
        use log = writer
        let o = output out log settings.Verbose

        let shownLog =
            Path.GetRelativePath(settings.WorkingDirectory, logPath).Replace('\\', '/')

        try
            execute version settings o folder started
        with
        | NeedsOption problem ->
            log.WriteLine $"Stopped: {problem}"
            err.WriteLine $"ERROR: {problem}"
            ExitCode.UsageError
        | CannotRun problems ->
            log.WriteLine "Stopped:"

            for p in problems do
                err.WriteLine(if p.StartsWith "  " then p else $"ERROR: {p}")
                log.WriteLine p

            err.WriteLine $"The run can't produce verdicts. Details: {shownLog}"
            ExitCode.CannotRun
        | e ->
            log.WriteLine(string e)
            err.WriteLine $"ERROR: Instar failed unexpectedly: {e.Message}"
            err.WriteLine $"The run can't produce verdicts. Details: {shownLog}"
            ExitCode.CannotRun
