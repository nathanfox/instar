/// `instar run`: discovery, the builds, generation, the tests and the reports, end to end (M1 decision D5).
module Instar.Cli.Run

open System
open System.Diagnostics
open System.IO
open System.Text.Json.Nodes
open System.Threading
open System.Threading.Tasks
open Instar.Build
open Instar.Config
open Instar.Config.Settings
open Instar.FSharp.Generator
open Instar.Host
open Instar.Report

/// Why a run stops before its reports.
type private Stop =
    /// The run can't produce verdicts: exit code 4, with what went wrong.
    | CannotRun of problems: string list
    /// The run needs an option it wasn't given (exit 2): changed code outside a git repository needs --full.
    | NeedsOption of problem: string
    /// Ctrl+C before any mutant had a verdict (exit 130): there's nothing to report.
    | Interrupted

/// Steps that may stop the run, in order: each `let!` and `do!` ends it at the first `Error`. (A computation
/// expression's builder is an object by the language's design.) Deliberately minimal: no `For`, `While`, `Using`,
/// `TryWith` or `TryFinally`, so a `let!` or `do!` can't sit inside `for`, `use` or `try` in a `result { }`. Loops
/// over steps go through `traverse`; plain side-effect loops use `List.iter`; an exception to turn into a stop is
/// caught in the expression that binds it (`let! x = try Ok(...) with ...`). Add the members when a step needs them.
type private ResultBuilder() =
    member _.Bind(r: Result<'a, 'e>, f: 'a -> Result<'b, 'e>) = Result.bind f r
    member _.Return(value: 'a) : Result<'a, 'e> = Ok value
    member _.ReturnFrom(r: Result<'a, 'e>) = r
    member _.Zero() : Result<unit, 'e> = Ok()
    member _.Delay(f: unit -> Result<'a, 'e>) = f
    member _.Run(f: unit -> Result<'a, 'e>) = f ()
    member _.Combine(r: Result<unit, 'e>, f: unit -> Result<'a, 'e>) = Result.bind f r

let private result = ResultBuilder()

/// Stops the run: it can't produce verdicts.
let private fail (problem: string) : Result<'a, Stop> = Error(CannotRun [ problem ])

/// A step's problem as a reason the run can't produce verdicts.
let private orFail (r: Result<'a, string>) : Result<'a, Stop> =
    r |> Result.mapError (fun problem -> CannotRun [ problem ])

/// Applies `f` to each item in order, stopping at the first `Error`.
let private traverse (f: 'a -> Result<'b, 'e>) (items: 'a list) : Result<'b list, 'e> =
    let rec go (done': 'b list) (rest: 'a list) =
        match rest with
        | [] -> Ok(List.rev done')
        | item :: rest ->
            match f item with
            | Ok value -> go (value :: done') rest
            | Error e -> Error e

    go [] items

/// The case rule of the file system `folder` is on, for matching paths there: asked of the folder (Glob.ignoresCase),
/// as a case-sensitive APFS volume, or a case-sensitive folder on Windows, doesn't follow the operating system's
/// default; that default (macOS and Windows ignore case) where the folder can't say. Asked once per folder (M5 T4), and
/// applied to every path matched there: a path on another volume (an absolute pattern, a mount inside the folder)
/// gets the folder's rule, not its own.
let ignoreCaseIn: string -> bool =
    let rules = Collections.Concurrent.ConcurrentDictionary<string, bool>()
    let fallback = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
    fun folder -> rules.GetOrAdd(Path.GetFullPath folder, Glob.ignoresCase fallback)

/// The stack of the thread `interruptible` works on: as large as the main thread's on Unix, since the compiler service
/// and the generator recurse over the user's code.
let private workStack = 16 <<< 20

/// How long to wait after a Ctrl+C for what it stopped to end, and for a Ctrl+C after a step that failed: a terminal
/// sends it to the commands Instar runs too, perhaps before Instar has seen it.
let internal interruptWait = TimeSpan.FromMilliseconds 500.0

/// Does work that can't be stopped halfway in a thread of its own, and gives it up when the run is interrupted: the
/// commands it runs are stopped, and the rest of it ends with Instar.
let private interruptible (interrupt: CancellationToken) (work: unit -> Result<'a, Stop>) : Result<'a, Stop> =
    let finished =
        TaskCompletionSource<Result<'a, Stop>> TaskCreationOptions.RunContinuationsAsynchronously

    let worker =
        Thread(
            (fun () ->
                try
                    finished.SetResult(Dotnet.stoppable interrupt work)
                with e ->
                    finished.SetException e),
            workStack,
            IsBackground = true
        )

    worker.Start()

    try
        Task.WaitAny([| finished.Task :> Task |], interrupt) |> ignore

        match finished.Task.GetAwaiter().GetResult() with
        | Error _ when interrupt.CanBeCanceled && interrupt.WaitHandle.WaitOne interruptWait -> Error Interrupted
        | result -> result
    with _ when interrupt.IsCancellationRequested ->
        worker.Join interruptWait |> ignore
        Error Interrupted

/// How long one restore, build or test-assembly query may take.
let private buildTimeout = TimeSpan.FromMinutes 30.0

/// Rollback rounds after the first instrumented build.
let private maxRollbackRounds = 5

/// The longest a timer can be set for, nearly: a longer budget never ends.
let private longestTimer = TimeSpan.FromDays 45.0

/// How many hotspots the console lists.
let private hotspotsShown = 5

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

    (if errors.IsEmpty then
         InstrumentedBuild.output step |> List.rev |> List.truncate 20 |> List.rev
     else
         errors |> List.truncate 20)
    @ step.Details

/// The mutators switched on: the defaults, changed by the configuration's `mutators`.
let private mutators (settings: Settings) =
    settings.Mutators
    |> Map.fold (fun enabled name on -> if on then Set.add name enabled else Set.remove name enabled) Mutators.names

/// Test projects named by patterns, from the solution's projects (to restore before their facts are read).
let internal matching (ignoreCase: bool) (patterns: PathPattern list) (projects: string list) =
    projects
    |> List.filter (fun p ->
        patterns
        |> List.exists (fun pattern ->
            (Glob.toRegex ignoreCase pattern.Pattern)
                .IsMatch(Path.GetRelativePath(pattern.Base, p).Replace('\\', '/'))))

/// Whether a source-file pattern matches a file. A path without wildcards names a file or a folder, as `ai.exclude`'s do.
let internal matchesFile (ignoreCase: bool) (file: string) (pattern: PathPattern) =
    Glob.isFileOrFolderMatch ignoreCase pattern.Pattern (Path.GetRelativePath(pattern.Base, file))

/// Whether "mutate" and "exclude" leave a source file to mutate.
let internal isFileWanted (ignoreCase: bool) (settings: Settings) (file: string) =
    let matchesAny = List.exists (matchesFile ignoreCase file)

    (settings.MutateFiles.IsEmpty || matchesAny settings.MutateFiles)
    && not (matchesAny settings.Exclude)

/// A source-file pattern that matches nothing is a mistake (a typo would otherwise leave nothing to mutate, and a
/// changed-code run would end successfully having tested nothing): the first of the patterns that does, as a problem.
let internal unmatchedFile (ignoreCase: bool) (patterns: PathPattern list) (files: string list) : string option =
    patterns
    |> List.tryFind (fun p -> not (files |> List.exists (fun file -> matchesFile ignoreCase file p)))
    |> Option.map (fun p -> $"mutate: \"{p.Pattern}\" matches no source file of the projects to mutate")

/// The projects a build of `roots` builds, by lower-case path where the file system ignores case: the roots and those
/// they reference, directly or not, each with the first spelling met.
let internal built (ignoreCase: bool) (facts: Discovery.ProjectFacts list) (roots: string list) : Map<string, string> =
    // One project can be spelled in two cases where the file system ignores case.
    let key (path: string) =
        if ignoreCase then path.ToLowerInvariant() else path

    let byPath = facts |> List.map (fun f -> key f.Path, f) |> Map.ofList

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

    closure Map.empty roots

/// The mutants a test project may reach, judging by its project references: those in the projects it builds. For one
/// whose coverage isn't known, so that it doesn't withhold the verdicts of code it has nothing to do with.
let internal reachable
    (ignoreCase: bool)
    (facts: Discovery.ProjectFacts list)
    (sites: Generation.NumberedSite list)
    (testProject: string)
    (mutants: int list)
    : int list =
    // Project names are unique in a build, ignoring case (`checkNames`).
    let names =
        built ignoreCase facts [ testProject ]
        |> Map.values
        |> Seq.map (fun p -> Path.GetFileNameWithoutExtension(p).ToLowerInvariant())
        |> Set.ofSeq

    let ids =
        sites
        |> List.filter (fun s -> names.Contains(s.Project.ToLowerInvariant()))
        |> List.collect (Generation.mutants >> List.map fst)
        |> Set.ofList

    mutants |> List.filter ids.Contains

/// MSBuild's artifacts folder keys build output by project name, so two projects with one name in a build would
/// overwrite each other's output: an error for each name that clashes.
let internal checkNames (ignoreCase: bool) (facts: Discovery.ProjectFacts list) (tests: Discovery.ProjectFacts list) =
    let clashes =
        built ignoreCase facts (tests |> List.map _.Path)
        |> Map.values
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
/// libraries are analyzed for net9.0). Empty when the setting names none of several.
let testTargets (wanted: string option) (targets: (string * string) list) =
    match wanted with
    | Some f when targets.Length > 1 ->
        targets
        |> List.filter (fun (framework, _) -> String.Equals(framework, f, StringComparison.OrdinalIgnoreCase))
    | _ -> targets

/// What to tell the user of a test project that has no target for the framework asked for.
let internal notBuiltFor (wanted: string) (built: string list) =
    let built = String.concat ", " built
    $"doesn't build for {wanted} (it builds for {built})"

/// Of a test project's (framework, path) targets, those that are Microsoft.Testing.Platform test applications: any other
/// would run no test, and call the mutants that only it reaches uncovered.
let testable (project: Discovery.ProjectFacts) (targets: (string * string) list) =
    if project.TestFrameworks.IsEmpty then
        targets
    else
        targets
        |> List.filter (fun (framework, _) ->
            project.TestFrameworks
            |> List.exists (fun f -> String.Equals(framework, f, StringComparison.OrdinalIgnoreCase)))

/// The framework a project to mutate is analyzed for.
type AnalysisFramework =
    {
        /// The framework to ask the loader for. `None` loads the project as MSBuild evaluates it.
        Load: string option
        /// What to tell the user: only for a project with several frameworks, where the choice decides what's mutated.
        Note: string option
    }

/// The framework to analyze a project for: the one `--target-framework` names, if the project lists it in
/// `TargetFrameworks`, else the first of them. The first is asked for by name because the project loader takes a list's
/// first entry as it's written, and can't load an empty or padded one. A project with a `TargetFramework` is loaded as it
/// is, as MSBuild builds it for that one only: analyzed for another, it would get mutants in code that's never compiled.
/// That's so even if it has a list too, as when a `Directory.Build.props` sets a default `TargetFramework`.
let analysisFramework (shown: string -> string) (wanted: string option) (project: Discovery.ProjectFacts) =
    let isWanted (framework: string) =
        wanted
        |> Option.exists (fun w -> String.Equals(framework, w, StringComparison.OrdinalIgnoreCase))

    let all = String.concat ", " project.TargetFrameworks

    match project.TargetFramework, project.TargetFrameworks with
    | "", first :: others ->
        match project.TargetFrameworks |> List.tryFind isWanted, wanted with
        | Some framework, _ -> { Load = Some framework; Note = None }
        | None, _ when others.IsEmpty -> { Load = Some first; Note = None }
        | None, None ->
            {
                Load = Some first
                Note =
                    Some
                        $"Note: {shown project.Path} targets {all}; it's analyzed for {first}. --target-framework picks another."
            }
        | None, Some w ->
            {
                Load = Some first
                Note =
                    Some $"Note: {shown project.Path} doesn't target {w} (it targets {all}); it's analyzed for {first}."
            }
    | set, _ :: _ :: _ when not (isWanted set) ->
        {
            Load = None
            Note =
                Some
                    $"Note: {shown project.Path} lists {all}, but also sets TargetFramework, so it's built and analyzed for {set} only."
        }
    | _ -> { Load = None; Note = None }

/// What to tell the user when a project's analysis for `framework` had type errors: code the compiler service can't type
/// gets no mutants, so the score would cover less than it seems to. The build can still pass: it compiles the project
/// only for the frameworks the tests need, whose references are there.
let analysisErrors (shown: string -> string) (project: Discovery.ProjectFacts) (framework: string) (errors: int) =
    let another =
        match project.TargetFramework, project.TargetFrameworks with
        | "", _ :: _ :: _ -> " --target-framework picks another framework."
        | _ -> ""

    if errors = 0 then
        None
    else
        let count = plural errors "error"

        Some
            $"Note: {shown project.Path}: the compiler service reported {count} analyzing it for {framework}, so mutants may be missing (see the log).{another}"

/// The settings a report records as its `config`.
let private config (settings: Settings) (root: string) (changed: Changes.Changed option) (seed: int option) =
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

    // The scope: mutants outside it aren't in the report (M2 decision D9).
    match changed with
    | Some c ->
        o["since"] <- JsonValue.Create c.BaseRef
        o["mergeBase"] <- JsonValue.Create c.MergeBase
    | None -> o["full"] <- JsonValue.Create true

    o["mutate"] <- list settings.Mutate
    o["tests"] <- list settings.Tests

    settings.TargetFramework
    |> Option.iter (fun f -> o["targetFramework"] <- JsonValue.Create f)

    o["configuration"] <- JsonValue.Create settings.Configuration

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
    o["parallel"] <- JsonValue.Create settings.Parallel

    settings.Budget
    |> Option.iter (fun b -> o["budgetSeconds"] <- JsonValue.Create b.TotalSeconds)

    if not settings.SerialTests.IsEmpty then
        o["serialTests"] <- list settings.SerialTests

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

    settings.Stalls |> Option.iter (fun v -> o["stalls"] <- JsonValue.Create v)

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

/// What the run is for.
type Purpose =
    /// Testing the mutants and reporting their verdicts: `instar run`.
    | Testing
    /// Finding out how long that would take: `instar estimate`, which runs mutants only until it can tell.
    | Estimating

/// Why the changed code can't be found, and what to do instead.
let internal noChange (purpose: Purpose) (root: string) (problem: Changes.Problem) : string =
    let otherwise =
        match purpose with
        | Testing -> "pass --full to mutate everything"
        | Estimating -> "leave out --since (and \"since\" in instar.json) to estimate the whole code only"

    match problem with
    | Changes.NotARepository ->
        $"this folder isn't in a git repository, or git isn't installed or refuses it, so Instar can't tell which code changed: {otherwise}"
    | Changes.NoBaseRef [ r ] ->
        $"no commit or ref named {r} (from --since, or \"since\" in instar.json): fetch it, or {otherwise}"
    | Changes.NoBaseRef tried ->
        let refs = String.concat ", " tried

        $"no base branch to compare with (tried {refs}): pass --since <ref>, set \"since\" in instar.json, or pass --full"
    | Changes.NoMergeBase r ->
        $"HEAD and {r} have no common commit here, as in a shallow clone: fetch the history (actions/checkout's fetch-depth: 0), or {otherwise}"
    | Changes.GitFailed(command, output) -> $"{command} failed: {output}"

/// The code changed since `since`, or the base branch.
let private changedCode (purpose: Purpose) (root: string) (since: string option) : Result<Changes.Changed, Stop> =
    Changes.find root since
    |> Result.mapError (fun problem ->
        let text = noChange purpose root problem

        match problem with
        | Changes.NotARepository
        | Changes.NoBaseRef _ -> NeedsOption text
        | Changes.NoMergeBase _
        | Changes.GitFailed _ -> CannotRun [ text ])

/// What the first phase leaves for the instrumented build and the tests.
type private Planned =
    {
        Solution: string
        /// The code changed since the base branch, when only that is mutated; None with --full.
        Scope: Changes.Changed option
        /// The code changed since the base branch, when known: a part of what's mutated, which an estimate prices and a run
        /// with a budget starts with.
        Changed: Changes.Changed option
        /// The build's settings, for the test projects.
        Build: InstrumentedBuild.Settings
        /// The .NET SDK the builds use.
        Sdk: string
        Globals: (string * string) list
        /// What's known of the solution's projects.
        Facts: Discovery.ProjectFacts list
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

/// The configurations a project lists, when the one to build isn't among them. Any project has Debug and Release.
let internal unlisted
    (configuration: string)
    (root: string)
    (globals: (string * string) list)
    (project: string)
    : Result<string list option, string> =
    let isConfiguration (name: string) =
        String.Equals(name, configuration, StringComparison.OrdinalIgnoreCase)

    if [ "Debug"; "Release" ] |> List.exists isConfiguration then
        Ok None
    else
        Msbuild.properties root globals project [ "Configurations" ]
        |> Result.map (fun properties ->
            let listed = Msbuild.entries properties["Configurations"]

            if List.exists isConfiguration listed then
                None
            else
                Some listed)

/// What to tell the user of a project that doesn't list the configuration.
let internal unlistedNote (configuration: string) (project: string) (listed: string list) =
    let known = String.concat ", " listed

    $"{project} doesn't list the configuration {configuration} (it lists {known}). Instar builds projects directly, so name a project's configuration, not one the solution maps to it."

/// Says which projects don't list a configuration other than Debug and Release. MSBuild builds a project in any
/// configuration it's given, without optimization or that configuration's settings, so a misspelt one would go
/// unnoticed: restoring the whole solution refuses one the solution doesn't have, but restoring the projects `tests`
/// names doesn't. Nor would one the solution maps to another (its CI to the projects' Release), as Instar builds the
/// projects themselves. Only a note: a project can use a configuration without listing it.
let private noteUnlisted
    (configuration: string)
    (root: string)
    (globals: (string * string) list)
    (o: Output)
    (projects: Discovery.ProjectFacts list)
    : Result<unit, Stop> =
    projects
    |> traverse (fun p ->
        unlisted configuration root globals p.Path
        |> orFail
        |> Result.map (
            Option.iter (fun listed -> o.Say $"Note: {unlistedNote configuration (relativeTo root p.Path) listed}")
        ))
    |> Result.map ignore

/// The first phase: the solution, changed code, discovery, the plain build, analysis and the first generation.
let private plan (version: string) (purpose: Purpose) (settings: Settings) (o: Output) : Result<Plan, Stop> =
    result {
        let root = settings.WorkingDirectory
        let ignoreCase = ignoreCaseIn root
        let shown = relativeTo root

        let! solution = Solution.find root |> orFail
        o.Say $"Instar {version.Split('+')[0]}: {shown solution}"

        // The code changed since the base branch, by default; everything with --full (M2 decision D5). Found first: it's
        // cheap, and a run that can't find it shouldn't build anything. An estimate prices the whole code, and the changed
        // code as a part of it, if it can be found; asked for with --since, it must be.
        let! scope, changed =
            match purpose with
            // With a budget, the changed code goes first, if it can be found.
            | Testing when settings.Full && settings.Budget.IsSome ->
                Ok(None, changedCode purpose root settings.Since |> Result.toOption)
            | Testing when settings.Full -> Ok(None, None)
            | Testing -> changedCode purpose root settings.Since |> Result.map (fun c -> Some c, Some c)
            | Estimating ->
                match changedCode purpose root settings.Since with
                | Error stop when settings.Since.IsSome -> Error stop
                | changed -> Ok(None, Result.toOption changed)

        // Recorded with the configuration: both decide what code the compiler makes, and so the verdicts (D13).
        let! sdk = Dotnet.sdkVersion root |> orFail
        o.Say $"Building in {settings.Configuration} with SDK {sdk}"

        let build: InstrumentedBuild.Settings =
            {
                Root = root
                Output = settings.Output
                Projects = []
                Configuration = settings.Configuration
                Timeout = buildTimeout
            }

        let globals = InstrumentedBuild.globalProperties build

        let step (name: string) (outcome: InstrumentedBuild.Step) : Result<unit, Stop> =
            o.Log(InstrumentedBuild.output outcome @ (outcome.Again |> List.collect _.Output))

            if InstrumentedBuild.succeeded outcome then
                o.Say $"{name}: {seconds outcome.Duration}"
                Ok()
            else
                Error(CannotRun($"{name} failed:" :: (errorLines outcome |> List.map (fun l -> "  " + l))))

        // 1. Discovery: restore what may hold tests (the whole solution, or the test projects named), then read each
        //    project's facts through MSBuild.
        let! inSolution = Solution.projects solution |> orFail

        let toRestore =
            if settings.Tests.IsEmpty then
                [ solution ]
            else
                match matching ignoreCase settings.Tests inSolution with
                | [] -> [ solution ] // discovery reports the patterns that match nothing
                | named -> named

        do! step "Restore" (InstrumentedBuild.restore { build with Projects = toRestore })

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

        // Only a note: if the project is built, that says what's wrong. But a test project whose tests are for that
        // framework alone isn't seen as one, so it isn't built.
        facts
        |> List.iter (fun p ->
            p.Unevaluated
            |> List.iter (fun (framework, e) ->
                o.Say
                    $"Note: MSBuild can't evaluate {shown p.Path} for {framework}, so any tests it has only there don't run (see the log)."

                o.Log [ e ]))

        let! selection =
            Discovery.select ignoreCase settings facts |> Result.mapError CannotRun

        do! checkNames ignoreCase facts selection.Tests |> Result.mapError CannotRun

        let names (ps: Discovery.ProjectFacts list) =
            ps
            |> List.map (_.Path >> Path.GetFileNameWithoutExtension)
            |> String.concat ", "

        o.Say $"Test projects: {names selection.Tests}"
        o.Say $"Mutating: {names selection.Mutate}"
        selection.Notes |> List.iter o.Say

        do!
            noteUnlisted
                settings.Configuration
                root
                globals
                o
                (selection.Tests @ selection.Mutate |> List.distinctBy _.Path)

        // Said before the builds, so a run for the wrong framework can be stopped early.
        let frameworks =
            selection.Mutate
            |> List.map (fun p -> p, analysisFramework shown settings.TargetFramework p)

        frameworks |> List.iter (fun (_, choice) -> choice.Note |> Option.iter o.Say)

        let build =
            { build with
                Projects = selection.Tests |> List.map _.Path
            }

        // 2. The plain build (analysis reads referenced projects' assemblies), analysis and generation, and the
        //    instrumented build with rollback.
        do! step "Build" (InstrumentedBuild.plainBuild build)

        let watch = Stopwatch.StartNew()

        let requests: Projects.ProjectRequest list =
            frameworks
            |> List.map (fun (project, choice) ->
                {
                    Path = project.Path
                    TargetFramework = choice.Load
                })

        let! analyses =
            Projects.loadAndAnalyze
                ignoreCase
                root
                globals
                { Sites.defaultOptions with
                    Mutators = mutators settings
                }
                (Projects.isUserSource ignoreCase root [ settings.Output ])
                requests
            |> traverse orFail

        // One analysis per project to mutate, in the same order.
        List.zip selection.Mutate analyses
        |> List.iter (fun (project, a) ->
            analysisErrors shown project a.TargetFramework a.Errors.Length
            |> Option.iter (fun note ->
                o.Say note
                o.Log a.Errors))

        // Narrowing: source files to mutate (`mutate` entries that aren't projects) and never to (`exclude`), then changed
        // code. Out-of-scope sites aren't instrumented at all (no verdict reuse in v0.1).
        let fileWanted = isFileWanted ignoreCase settings

        let inChange = scope |> Option.map (Changes.overlaps ignoreCase)

        let siteWanted (file: string) (site: Sites.Site) =
            match inChange with
            | None -> true
            | Some overlaps -> overlaps file (fst site.Declaration) (snd site.Declaration)

        let analyzedFiles =
            analyses |> List.collect (fun a -> a.Files |> List.map _.File.Path)

        match unmatchedFile ignoreCase settings.MutateFiles analyzedFiles with
        | Some problem -> return! fail problem
        | None -> ()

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
            return! fail "mutate and exclude leave no mutant: they filter out every source file that has one"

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

        match scope with
        | Some c ->
            let inScope = mutantsIn analyses
            let short = c.MergeBase.Substring(0, min 7 c.MergeBase.Length)

            let mutants = plural inScope "mutant"

            o.Say
                $"Scope: the code changed since {c.BaseRef} (merge base {short}): {mutants} of {allMutants}; --full mutates everything"
        | None -> ()

        let generate dropped =
            Generation.generate root (InstrumentedBuild.generatedPath build) 1 dropped analyses

        let! first =
            try
                Ok(generate Set.empty)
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

        match scope with
        | Some c when mutantCount = 0 ->
            return
                NothingToMutate
                    $"Nothing to mutate: no code Instar's mutators change has changed since {c.BaseRef}{filtersNote}. --full mutates everything."
        | _ ->
            if mutantCount = 0 then
                return! fail "no mutants: the projects to mutate have no code Instar's mutators change"

            return
                Mutants
                    {
                        Solution = solution
                        Scope = scope
                        Changed = changed
                        Build = build
                        Sdk = sdk
                        Globals = globals
                        Facts = facts
                        Selection = selection
                        Generate = generate
                    }
    }

/// How a run that has written its reports ended.
type private Finished =
    {
        ExitCode: int
        /// Why some test projects couldn't give verdicts, or not all of theirs.
        Problems: string list
        /// What that means for what was written.
        Note: string option
        /// The JSON report written, if any.
        Report: string option
    }

/// How `instar run` or `instar estimate` ended: its exit code, and the JSON report it wrote, if any (what
/// `run --rank` ranks).
type Outcome =
    { ExitCode: int; Report: string option }

/// Says what a run would take, for each way to ask for one (M2 decision D6): the whole code, the code changed since the
/// base branch, and each project. `parts` has what each test project spent before its mutants and where it was, and
/// whether it failed. `builds` is the time before the tests, `took` the estimate's own.
let private estimated
    (settings: Settings)
    (o: Output)
    (runFolder: string)
    (builds: TimeSpan)
    (took: TimeSpan)
    (calibrated: Follow.Calibrated option)
    (changed: Changes.Changed option)
    (generation: Generation.Generation)
    (mutated: Discovery.ProjectFacts list)
    (parts: (bool * Follow.Fixed * ProjectSnapshot) list)
    =
    let live = generation.Sites |> List.filter (fun s -> not s.Dropped)

    let idsOf (sites: Generation.NumberedSite list) =
        sites |> List.collect (Generation.mutants >> List.map fst) |> Set.ofList

    // The snapshots the estimate was made from, as stopping the tests takes a moment; without the projects that failed.
    let parts =
        match calibrated with
        | Some c ->
            List.zip parts c.Projects
            |> List.map (fun ((failed, before, _), s) -> failed, before, s)
        | None -> parts

    let parts =
        parts
        |> List.choose (fun (failed, before, s) -> if failed then None else Some(before, s))

    let point, low, high =
        match calibrated with
        | Some c -> c.Estimate.Point, c.Estimate.Low, c.Estimate.High
        | None -> took, took, took

    // For scripts, such as the acceptance run's comparison with what the run then takes.
    File.WriteAllText(
        Path.Combine(runFolder, "estimate.json"),
        JsonObject(
            dict
                [
                    "seconds", JsonValue.Create(Math.Round(point.TotalSeconds, 1)) :> JsonNode
                    "low", JsonValue.Create(Math.Round(low.TotalSeconds, 1))
                    "high", JsonValue.Create(Math.Round(high.TotalSeconds, 1))
                    "took", JsonValue.Create(Math.Round(took.TotalSeconds, 1))
                    "parallel", JsonValue.Create settings.Parallel
                ]
        )
            .ToJsonString()
        + "\n"
    )

    let planned = calibrated |> Option.map _.Planned |> Option.defaultValue took

    let reached =
        parts |> List.collect (fun (_, s) -> [ for m in s.Mutants -> m.Id ]) |> set

    let scopes: Follow.Scope list =
        [
            match changed with
            | Some c ->
                let overlaps = Changes.overlaps (ignoreCaseIn settings.WorkingDirectory) c

                {
                    Name = $"the code changed since {c.BaseRef} (the default)"
                    Mutants =
                        live
                        |> List.filter (fun s -> overlaps s.File (fst s.Site.Declaration) (snd s.Site.Declaration))
                        |> idsOf
                }
            | None -> ()

            match live |> List.groupBy _.Project with
            | []
            | [ _ ] -> ()
            | projects ->
                for name, sites in projects do
                    // As `--project` takes it: a path.
                    let path =
                        mutated
                        |> List.tryFind (fun p -> Path.GetFileNameWithoutExtension p.Path = name)
                        |> Option.map (fun p -> relativeTo settings.WorkingDirectory p.Path)
                        |> Option.defaultValue name

                    {
                        Name = $"--full --project {path}"
                        Mutants = idsOf sites
                    }
        ]

    let rows =
        let whole = Follow.rangeText point.TotalSeconds low.TotalSeconds high.TotalSeconds

        let mutants = plural reached.Count "mutant"

        ("--full", $"{whole}, {mutants} reached by tests")
        :: [
            for scope in scopes do
                let time, count = Follow.scopeTime settings.Parallel builds.TotalSeconds parts scope

                let mutants = plural count "mutant"

                scope.Name,
                if scope.Mutants.IsEmpty then
                    "nothing to mutate"
                else
                    $"{Follow.rangeText time.Point time.Low time.High}, {mutants}"
        ]

    let width = rows |> List.map (fst >> String.length) |> List.max
    o.Say ""
    o.Say $"Estimate, with at most {settings.Parallel} test processes running tests at once:"

    for name, time in rows do
        o.Say $"  {name.PadRight width}  {time}"

    o.Say
        $"Of the whole run, {Estimate.duration planned.TotalSeconds} are the builds ({Estimate.duration builds.TotalSeconds}), coverage and maps."

    let byId =
        [
            for s in live do
                for id, _ in Generation.mutants s -> id, s
        ]
        |> Map.ofList

    let root = settings.WorkingDirectory

    match
        Estimate.costs (parts |> List.map snd)
        |> Map.toList
        |> List.map (fun (id, cost) -> relativeTo root byId[id].File, byId[id].Site.Enclosing, cost)
        |> Hotspots.find hotspotsShown
    with
    | [] -> ()
    | hotspots ->
        o.Say ""
        o.Say "Where the mutants' time would go (over all test processes):"
        Hotspots.lines hotspots |> List.iter o.Say

    o.Say ""

    o.Say
        $"The estimate took {Estimate.duration took.TotalSeconds}. A run makes the same one as it goes, from its first mutants."

/// The second phase: the instrumented build with rollback, the tests and the reports.
let private test
    (purpose: Purpose)
    (settings: Settings)
    (o: Output)
    (runFolder: string)
    (started: Stopwatch)
    (interrupt: CancellationToken)
    (planned: Planned)
    : Result<Finished, Stop> =
    result {
        let root = settings.WorkingDirectory
        let ignoreCase = ignoreCaseIn root
        let shown = relativeTo root

        let {
                Solution = solution
                Scope = scope
                Changed = changed
                Build = build
                Sdk = sdk
                Globals = globals
                Facts = facts
                Selection = selection
                Generate = generate
            } =
            planned

        let! instrumented, generation, built =
            interruptible interrupt (fun () ->
                let instrumented =
                    InstrumentedBuild.build build ignoreCase maxRollbackRounds generate

                instrumented.Rounds
                |> List.iter (fun round -> o.Log(InstrumentedBuild.output round.Step))

                match instrumented.Outcome with
                | InstrumentedBuild.Built(g, s) -> Ok(instrumented, g, s)
                | InstrumentedBuild.Failed mapping ->
                    Error(
                        CannotRun(
                            "the instrumented build failed, and rolling back mutants didn't fix it:"
                            :: [
                                for e in mapping.Unmapped |> List.truncate 20 ->
                                    $"  {e.File}({e.Line},{e.Column}): {e.Code}: {e.Message}"
                            ]
                        )
                    ))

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
        let assembliesOf (project: Discovery.ProjectFacts) : Result<TestAssembly list, Stop> =
            result {
                let! targets = Msbuild.targets root globals project.Path |> orFail

                let chosen = targets |> testTargets settings.TargetFramework |> testable project

                if chosen.IsEmpty then
                    match settings.TargetFramework with
                    | Some f ->
                        let built = targets |> List.map fst
                        return! fail $"{shown project.Path} {notBuiltFor f built}"
                    | None -> return! fail $"{shown project.Path} has no target framework to test"

                return
                    [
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
            }

        let! assemblies =
            interruptible interrupt (fun () -> selection.Tests |> traverse assembliesOf |> Result.map List.concat)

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

        // One cap for the whole run: every test project's runs of tests share these slots (M2 decision D8), and the
        // memory available now, which each test process holds its project's expected share of (M2 T6).
        let slots = RunSlots(settings.Parallel, RunSlots.AvailableMemory())
        let movedAside = MovedAside()

        let isSerial (project: string) =
            settings.SerialTests
            |> List.exists (fun p -> Glob.isMatch ignoreCase p.Pattern (Path.GetRelativePath(p.Base, project)))

        // The budget's end (M2 decision D7), counted from the run's start. A source that's never cancelled wouldn't do for a
        // run without one: the host asks whether there's a budget.
        let budgetEnds =
            settings.Budget
            |> Option.map (fun b ->
                new CancellationTokenSource(max TimeSpan.Zero (min longestTimer (b - started.Elapsed))))

        let budget =
            budgetEnds |> Option.map _.Token |> Option.defaultValue CancellationToken.None

        let changedFirst =
            match settings.Budget, scope, changed with
            | Some _, None, Some c ->
                let overlaps = Changes.overlaps ignoreCase c

                Collections.Generic.HashSet(
                    generation.Sites
                    |> List.filter (fun s -> overlaps s.File (fst s.Site.Declaration) (snd s.Site.Declaration))
                    |> List.collect (Generation.mutants >> List.map fst)
                )
            | _ -> Collections.Generic.HashSet()

        settings.Budget
        |> Option.iter (fun b ->
            let used = Estimate.duration started.Elapsed.TotalSeconds

            let order =
                if changedFirst.Count = 0 then
                    "The cheapest mutants run first."
                else
                    "The changed code's mutants run first, then the cheapest."

            o.Say $"Budget: {Estimate.duration b.TotalSeconds}, {used} of it used. {order}")

        let options (project: string) (progress: ProjectProgress) =
            HostOptions(
                Progress = progress,
                Parallel = (if isSerial project then 1 else settings.Parallel),
                Slots = slots,
                MovedAside = movedAside,
                BaselineTimeout = TimeSpan.FromSeconds(float settings.Timeouts.BaselineSeconds),
                ExtraTimeout = TimeSpan.FromSeconds(float settings.Timeouts.ExtraSeconds),
                SamplePerClass = Option.toNullable settings.SamplePerClass,
                Seed = defaultArg seed 0,
                Stalls =
                    (match settings.Stalls with
                     | Some "ignore" -> Stalls.Ignore
                     | Some "check" -> Stalls.Check
                     | _ -> Stalls.Stop),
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
                OutOfTime = budget,
                First = changedFirst,
                SourceRoot = root,
                OutputFolder = settings.Output,
                Log = Action<string> o.Detail
            )

        let shortNameOf (a: TestAssembly) =
            if a.Name.EndsWith ")" then
                $"{Path.GetFileNameWithoutExtension a.Project} ({a.Framework})"
            else
                Path.GetFileNameWithoutExtension a.Project

        let summarize (a: TestAssembly) (outcome: ProjectResult) (elapsed: TimeSpan) =
            let shortName = shortNameOf a
            let mutantsToRun = plural toRun.Length "mutant"

            let count status =
                outcome.Outcomes |> Seq.filter (fun x -> x.Status = status) |> Seq.length

            // Projects finish in any order: each line names its own.
            o.Say(
                $"  {shortName}: {toRun |> List.filter outcome.Covered.Contains |> List.length} of {mutantsToRun} reached"
                + (if settings.SamplePerClass.IsSome then
                       $", {outcome.Outcomes |> Seq.filter (fun x -> x.Mode <> RunMode.None) |> Seq.length} run in the per-class sample; "
                   else
                       "; ")
                + $"{count MutantStatus.Killed} killed, {count MutantStatus.Survived} survived, "
                + $"{count MutantStatus.Timeout} timed out, {count MutantStatus.RuntimeError} crashed, "
                + $"{count MutantStatus.Ignored} without a verdict"
                + (match count MutantStatus.Pending with
                   | 0 -> ""
                   | n -> $", {n} not run: {outcome.Incomplete}")
                + $"; {seconds elapsed}"
            )

            if outcome.FreshCompared > 0 then
                let differing =
                    if outcome.FreshDiffering.Count = 0 then
                        "all in the same class"
                    else
                        let ids = outcome.FreshDiffering |> Seq.map (sprintf "#%d") |> String.concat ", "
                        $"{outcome.FreshDiffering.Count} in another class: {ids}"

                o.Say $"  {shortName}: fresh runs both ways: {outcome.FreshCompared} compared, {differing}"

            if settings.Stalls = Some "check" then
                let timedOut, finished =
                    outcome.Outcomes
                    |> Seq.filter _.StalledAt.HasValue
                    |> List.ofSeq
                    |> List.partition (fun x -> x.Status = MutantStatus.Timeout)

                let saved =
                    timedOut |> List.sumBy (fun x -> (x.Duration - x.StalledAt.Value).TotalSeconds)

                let wrong =
                    match finished with
                    | [] -> "no run that finished stalled"
                    | _ ->
                        let ids = finished |> List.map (fun x -> $"#{x.Id}") |> String.concat ", "
                        $"{finished.Length} run(s) stalled and then finished, which stopping would have called timeouts: {ids}"

                o.Say
                    $"  {shortName}: stalls checked: {timedOut.Length} of {count MutantStatus.Timeout} timeouts stalled first, {saved:F0} s before their time limits; {wrong}"

        // Test projects at once (M2 decision D8), sharing the slots, each awaited as a task rather than on a blocked
        // thread. One that can't give verdicts doesn't stop the others: their verdicts stand, but for the mutants it may
        // reach too, which aren't survivors while it hasn't run them (M2 decision D9).
        let runProject
            (stop: CancellationToken)
            (i: int, (a: TestAssembly, progress: ProjectProgress))
            : Task<ProjectResult> =
            task {
                // A folder per test application: two frameworks of one project share its file names.
                let work =
                    Path.Combine(runFolder, "work", $"{i + 1}-{Path.GetFileNameWithoutExtension a.Path}")

                let watch = Stopwatch.StartNew()

                let withoutVerdicts (inShort: string) (why: string) (failed: bool) (left: string seq) =
                    ProjectResult.WithoutVerdicts(
                        a.Path,
                        reachable ignoreCase facts generation.Sites a.Project toRun,
                        inShort,
                        why,
                        failed,
                        ResizeArray left
                    )

                let failed (inShort: string) (why: string) =
                    if assemblies.Length > 1 then
                        o.Say
                            $"  {shortNameOf a}: no verdicts: {why}. The other test projects go on; Ctrl+C stops them and keeps their verdicts."

                    withoutVerdicts inShort why true []

                use _ =
                    { new IDisposable with
                        member _.Dispose() = progress.End()
                    }

                try
                    // Every live mutant goes in, so a sample's report still classes the ones it leaves out (their cost
                    // profile). The host's two failures are its own exceptions (C#), turned into results here.
                    let! outcome =
                        ProjectRunner.RunAsync(
                            a.Path,
                            live,
                            generation.NextId,
                            work,
                            options a.Project progress,
                            toRun,
                            stop
                        )

                    if outcome.CoverageKnown then
                        // An estimate stops them with most mutants not run.
                        if purpose = Testing then
                            summarize a outcome watch.Elapsed

                        return outcome
                    else
                        return withoutVerdicts outcome.Incomplete outcome.Incomplete false outcome.LeftInSources
                with
                | :? BaselineFailedException as e ->
                    return
                        failed
                            "its tests don't pass with no mutant active"
                            $"the tests must pass with no mutant active, or no verdict can be trusted: {e.Message}"
                | :? FrameworkFailureException as e -> return failed "its test framework can't give verdicts" e.Message
                | e ->
                    // A bug: the other test projects' verdicts are still good.
                    o.Log [ string e ]
                    return failed "Instar failed unexpectedly" $"Instar failed unexpectedly: {e.Message}"
            }

        assemblies
        |> List.iteri (fun i a -> o.Say $"Testing with {shortNameOf a} ({i + 1} of {assemblies.Length})")

        if assemblies.Length > 1 then
            o.Say
                $"Testing {assemblies.Length} test projects at once, at most {settings.Parallel} test processes running, within {RunSlots.Size slots.Memory} of memory"

        let testingStarted = DateTime.UtcNow

        // Not a `use`, which the builder doesn't have.
        let stopping =
            interrupt.Register(fun () ->
                if purpose = Testing then
                    o.Say
                        "Interrupted: stopping the tests and writing the report. Ctrl+C again exits at once, without one.")

        // An estimate stops the projects as soon as it's good enough (M2 decision D6).
        let enough = CancellationTokenSource.CreateLinkedTokenSource interrupt
        let ended = new CancellationTokenSource()
        let progress = assemblies |> List.map (fun _ -> ProjectProgress())
        let calibrated: Follow.Calibrated option ref = ref None

        // With a budget there's nothing to estimate: the run ends when it does, and its first mutants, the cheapest, would
        // say little about the others.
        let following =
            if settings.Budget.IsSome then
                Task.CompletedTask
            else
                Follow.projects
                    o.Say
                    (purpose = Estimating)
                    settings.Parallel
                    started
                    progress
                    (fun c ->
                        calibrated.Value <- Some c

                        if purpose = Estimating then
                            enough.Cancel())
                    ended.Token

        let outcomes =
            try
                (List.zip assemblies progress
                 |> List.indexed
                 |> List.map (runProject enough.Token)
                 |> Task.WhenAll)
                    .GetAwaiter()
                    .GetResult()
                |> List.ofArray
            finally
                ended.Cancel()
                following.GetAwaiter().GetResult()
                stopping.Dispose()
                enough.Dispose()
                ended.Dispose()
                budgetEnds |> Option.iter _.Dispose()

        let problems =
            List.zip assemblies outcomes
            |> List.filter (fun (_, r) -> r.Failed)
            |> List.map (fun (a, r) -> $"{a.Name}: {r.Incomplete}")

        outcomes
        |> List.collect (fun r -> List.ofSeq r.LeftInSources)
        |> List.distinct
        |> function
            | [] -> ()
            | left ->
                let files = String.concat ", " left
                o.Say $"Files that appeared among the sources meanwhile, which the stopped tests may have left: {files}"

        // 4. The reports.
        let report () =
            result {
                // Nothing to report: no test project got as far as a verdict, or as knowing what its tests reach. (With no mutant
                // to run, as when every one was rolled back, the report says so.)
                if
                    (interrupt.IsCancellationRequested || not problems.IsEmpty)
                    && outcomes
                       |> List.forall (fun r -> r.Outcomes |> Seq.forall (fun x -> x.Status = MutantStatus.Pending))
                then
                    return! Error(if problems.IsEmpty then Interrupted else CannotRun problems)

                let runs =
                    List.zip assemblies outcomes
                    |> List.map (fun (a, outcome) -> ({ Name = a.Name; Result = outcome }: Results.TestRun))

                // Test projects overlap, so the initial phase (coverage runs) ends when the last of them ends.
                let baselines =
                    runs
                    |> List.map (fun r -> r.Result.CoverageDone - testingStarted)
                    |> List.fold max TimeSpan.Zero

                let testing = started.Elapsed - setup

                let rolledBackFor = InstrumentedBuild.rollbackCauses instrumented

                let report =
                    { Results.build root settings.Thresholds generation rolledBackFor runs notRun with
                        Config = Some(config settings root scope seed)
                        Build =
                            Some
                                {
                                    Configuration = settings.Configuration
                                    Sdk = sdk
                                }
                        Estimate = calibrated.Value |> Option.map _.Estimate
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

                Summary.lines (if settings.Verbose then None else Some survivorsShown) report
                |> List.iter o.Say

                match Hotspots.ofReport hotspotsShown report with
                | hotspots when testing.TotalSeconds >= 60.0 && not hotspots.IsEmpty ->
                    o.Say ""
                    o.Say "Where the mutants' time went (over all test processes):"
                    Hotspots.lines hotspots |> List.iter o.Say
                | _ -> ()

                match settings.Budget with
                | Some b when
                    Metrics.isUntested report
                    && budget.IsCancellationRequested
                    && not interrupt.IsCancellationRequested
                    ->
                    o.Say
                        $"The budget, {Estimate.duration b.TotalSeconds}, was used up by the builds, coverage and maps: no mutant was tested. `instar estimate` says how long they take."
                | _ -> ()

                scope
                |> Option.iter (fun c ->
                    o.Say $"The score covers the code changed since {c.BaseRef}; --full covers all the code.")

                if not settings.Tests.IsEmpty then
                    let names = assemblies |> List.map shortNameOf |> String.concat ", "

                    o.Say
                        $"The verdicts are those of the tests chosen (--tests, or \"tests\" in instar.json): {names}. Other tests may detect more."

                o.Say ""
                o.Say $"Reports: {shown written.Html}"
                o.Say $"         {shown written.Json}"

                match calibrated.Value with
                | Some c when
                    (c.Estimate.Point - c.Estimate.After).TotalSeconds >= 30.0
                    && not interrupt.IsCancellationRequested
                    ->
                    let whole = Estimate.duration c.Estimate.Point.TotalSeconds
                    let after = Estimate.duration c.Estimate.After.TotalSeconds
                    o.Say $"Done in {seconds started.Elapsed} (estimated at {whole} after {after})."
                | _ -> o.Say $"Done in {seconds started.Elapsed}."

                return
                    {
                        ExitCode =
                            // The break threshold applies to the verdicts there are, partial or not (M2 decision D9); what cut
                            // the run short says more.
                            if interrupt.IsCancellationRequested then
                                ExitCode.Interrupted
                            elif not problems.IsEmpty then
                                ExitCode.CannotRun
                            elif Metrics.failsBreak report then
                                ExitCode.BelowThreshold
                            else
                                ExitCode.Success
                        Problems = problems
                        Note =
                            Some
                                "The report is partial: mutants those test projects may reach count only if other tests detected them."
                        Report = Some written.Json
                    }
            }

        match purpose with
        | Testing -> return! report ()
        | Estimating when interrupt.IsCancellationRequested -> return! Error Interrupted
        | Estimating when outcomes |> List.forall (fun r -> r.Failed && not r.CoverageKnown) ->
            return! Error(CannotRun problems)
        | Estimating ->
            let parts =
                List.zip outcomes progress
                |> List.map (fun (r, p) ->
                    r.Failed,
                    ({
                        Coverage = r.ColdBaseline.TotalSeconds
                        WarmBaseline = r.WarmBaseline.TotalSeconds
                        TestMap = r.TestMap.TotalSeconds
                        FreshMap = r.FreshMap.TotalSeconds
                    }
                    : Follow.Fixed),
                    p.Snapshot())

            estimated
                settings
                o
                runFolder
                setup
                started.Elapsed
                calibrated.Value
                changed
                generation
                selection.Mutate
                parts

            let failures = problems |> List.map (fun p -> $"{p} (left out of the estimate)")

            return
                {
                    ExitCode =
                        if problems.IsEmpty then
                            ExitCode.Success
                        else
                            ExitCode.CannotRun
                    Problems = failures
                    Note = None
                    Report = None
                }
    }

/// The run, phase by phase: how it ended, or why it stopped.
let private execute
    (version: string)
    (purpose: Purpose)
    (settings: Settings)
    (o: Output)
    (runFolder: string)
    (started: Stopwatch)
    (interrupt: CancellationToken)
    =
    interruptible interrupt (fun () -> plan version purpose settings o)
    |> Result.bind (function
        | NothingToMutate message ->
            o.Say message

            Ok
                {
                    ExitCode = ExitCode.Success
                    Problems = []
                    Note = None
                    Report = None
                }
        | Mutants planned -> test purpose settings o runFolder started interrupt planned)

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

/// Runs `instar run`, or `instar estimate`, with loaded settings, writing progress to `out` and problems to `err`; returns the exit code.
/// `interrupt` (Ctrl+C) stops it: the tests' processes are stopped, and the report has the verdicts so far.
let run
    (version: string)
    (purpose: Purpose)
    (settings: Settings)
    (interrupt: CancellationToken)
    (out: TextWriter)
    (err: TextWriter)
    : Outcome =
    let started = Stopwatch.StartNew()
    let ended code = { ExitCode = code; Report = None }

    match
        (try
            Ok(claimRunFolder settings)
         with e ->
             Error e)
    with
    | Error e ->
        err.WriteLine $"ERROR: can't write to Instar's folder, {settings.Output}: {e.Message}"
        ended ExitCode.CannotRun
    | Ok(folder, logPath, writer) ->
        use log = writer
        let o = output out log settings.Verbose

        let shownLog =
            Path.GetRelativePath(settings.WorkingDirectory, logPath).Replace('\\', '/')

        let without =
            match purpose with
            | Testing -> "The run can't produce verdicts"
            | Estimating -> "There's no estimate"

        // Caught here, only around the run itself: an exception is a bug, reported like a stop with the exception in
        // the log. A stop's own reporting stays outside, so a failure while reporting it isn't taken for a bug.
        match
            (try
                Ok(execute version purpose settings o folder started interrupt)
             with e ->
                 Error e)
        with
        | Ok(Ok finished) ->
            for p in finished.Problems do
                err.WriteLine $"ERROR: {p}"
                log.WriteLine $"ERROR: {p}"

            if not finished.Problems.IsEmpty then
                let note = finished.Note |> Option.map (fun n -> n + " ") |> Option.defaultValue ""
                err.WriteLine $"{note}Details: {shownLog}"

            {
                ExitCode = finished.ExitCode
                Report = finished.Report
            }
        | Ok(Error Interrupted) ->
            log.WriteLine "Interrupted."

            err.WriteLine(
                match purpose with
                | Testing -> "Interrupted before any mutant was tested, so there's no report."
                | Estimating -> "Interrupted, so there's no estimate."
            )

            ended ExitCode.Interrupted
        | Ok(Error(NeedsOption problem)) ->
            log.WriteLine $"Stopped: {problem}"
            err.WriteLine $"ERROR: {problem}"
            ended ExitCode.UsageError
        | Ok(Error(CannotRun problems)) ->
            log.WriteLine "Stopped:"

            for p in problems do
                err.WriteLine(if p.StartsWith "  " then p else $"ERROR: {p}")
                log.WriteLine p

            err.WriteLine $"{without}. Details: {shownLog}"
            ended ExitCode.CannotRun
        | Error e ->
            log.WriteLine(string e)
            err.WriteLine $"ERROR: Instar failed unexpectedly: {e.Message}"
            err.WriteLine $"{without}. Details: {shownLog}"
            ended ExitCode.CannotRun
