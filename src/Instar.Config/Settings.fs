/// The settings a run uses, merged from the command line (first), instar.json (second) and the defaults.
module Instar.Config.Settings

open System
open System.IO
open System.Text.RegularExpressions
open Instar.Config.ConfigFile

/// A path or glob, and the folder it's relative to: the working directory for one given on the command line, the
/// configuration file's folder for one from the file.
type PathPattern =
    {
        Base: string
        /// Relative to Base, with `/` separators (see Glob.relativeTo).
        Pattern: string
    }

type Thresholds = { High: int; Low: int; Break: int }

type Timeouts =
    {
        /// The limit for the unmutated test run that every mutant run is measured against.
        BaselineSeconds: int
        /// Added to a mutant's expected run time before it counts as a timeout.
        ExtraSeconds: int
    }

/// The ranking's provider and limits (M4 decisions D2, D3 and D7), from instar.json's `ai` object. Consent isn't
/// among them: no file gives it (D2).
type AiSettings =
    {
        /// The claude CLI: a name looked up on PATH, or a full path (one given with a folder in instar.json is made
        /// absolute from the file's folder).
        Command: string
        /// A full model id.
        Model: string
        Effort: string
        /// The most calls one ranking makes.
        MaxCalls: int
        /// The most one ranking may cost, in US dollars at the provider's reported rates.
        MaxCostUsd: decimal
        /// Files whose code is never sent.
        Exclude: PathPattern list
    }

type Settings =
    {
        /// Projects to mutate (`mutate` entries ending in .fsproj). Empty: discover them.
        Mutate: PathPattern list
        /// Source files to mutate within them (the other `mutate` entries). Empty: all.
        MutateFiles: PathPattern list
        /// Source files never to mutate.
        Exclude: PathPattern list
        /// Mutate everything, not just changed code (M2 decision D5).
        Full: bool
        /// The ref changed code is measured from (`--since`, else `since`). None: origin/HEAD, main or master.
        Since: string option
        /// The most test processes running tests at once, across test projects (M2 decision D8).
        Parallel: int
        /// The run's whole time, builds included (M2 decision D7). None: until every mutant has run.
        Budget: TimeSpan option
        /// Test projects whose mutants run in one test process at a time: their tests can't share the machine with
        /// themselves (files, ports or folders they all write).
        SerialTests: PathPattern list
        /// Test projects. Empty: discover them.
        Tests: PathPattern list
        /// The framework to analyze and test when projects target several.
        TargetFramework: string option
        /// The build configuration to mutate and test (M2 decision D13).
        Configuration: string
        /// Mutators switched on (true) or off (false). Unlisted mutators keep their default.
        Mutators: Map<string, bool>
        Thresholds: Thresholds
        Timeouts: Timeouts
        /// Instar's folder, as a full path.
        Output: string
        /// Run only this many randomly chosen mutants.
        Sample: int option
        /// Run at most this many randomly chosen mutants of each cost class in each test project (M2's cost profile).
        SamplePerClass: int option
        Seed: int option
        /// With SamplePerClass, only these cost classes ("warm", "warmWide", "fresh"); empty: all.
        SampleClasses: string list
        /// Which tests a mutant that needs a fresh process runs: "auto", "selected", "all" or "both" (M2 decision D2;
        /// for checks). None: auto.
        FreshTests: string option
        /// What happens when a mutant's run goes silent: "stop", "ignore" or "check" (M2 decision D3; for checks). None: stop.
        Stalls: string option
        Verbose: bool
        /// Where instar runs; messages show paths relative to it.
        WorkingDirectory: string
        /// The configuration file used, if any.
        ConfigFile: string option
        Ai: AiSettings
    }

/// What the command line can set. Paths are relative to the working directory.
type CommandLineSettings =
    {
        Config: string option
        Projects: string list
        /// `--mutate`: projects or source files, as `mutate` entries.
        Mutate: string list
        Full: bool
        Since: string option
        Parallel: int option
        /// `--budget`: a time such as 20m.
        Budget: string option
        Tests: string list
        TargetFramework: string option
        Configuration: string option
        Output: string option
        Sample: int option
        SamplePerClass: int option
        Seed: int option
        SampleClasses: string list
        FreshTests: string option
        /// What happens when a mutant's run goes silent: "stop", "ignore" or "check" (M2 decision D3; for checks). None: stop.
        Stalls: string option
        Verbose: bool
        /// `--max-calls`: overrides `ai.maxCalls` (M4 decision D7).
        MaxCalls: int option
        /// `--max-cost-usd`: overrides `ai.maxCostUsd`.
        MaxCostUsd: decimal option
    }

let noCommandLineSettings =
    {
        Config = None
        Projects = []
        Mutate = []
        Full = false
        Since = None
        Parallel = None
        Budget = None
        Tests = []
        TargetFramework = None
        Configuration = None
        Output = None
        Sample = None
        SamplePerClass = None
        Seed = None
        SampleClasses = []
        FreshTests = None
        Stalls = None
        Verbose = false
        MaxCalls = None
        MaxCostUsd = None
    }

let defaultThresholds = { High = 80; Low = 60; Break = 0 }

let defaultTimeouts =
    {
        BaselineSeconds = 600
        ExtraSeconds = 30
    }

[<Literal>]
let DefaultConfigFile = "instar.json"

/// D10's rule, applied by M4's evaluation (T8): the cheapest model that meets exit criterion 1 on the benchmark and,
/// on the 100 audited survivors, AUC ≥ 0.85 and precision on "equivalent" ≥ 0.8. Haiku 5.5 missed the precision
/// (0.65); Sonnet 5.5 met it (AUC 0.99, precision 0.89).
[<Literal>]
let DefaultModel = "claude-sonnet-5-5"

/// The command that ranks survivors, looked up on PATH.
[<Literal>]
let DefaultCommand = "claude"

[<Literal>]
let DefaultEffort = "medium"

[<Literal>]
let DefaultMaxCalls = 100

/// D7's cost cap for one ranking, in US dollars.
let defaultMaxCostUsd = 5m

[<Literal>]
let DefaultOutput = ".instar"

/// As for `dotnet test`, so verdicts describe the tests as they're usually run (M2 decision D13).
[<Literal>]
let DefaultConfiguration = "Debug"

/// The default for --parallel: half the logical processors, as Stryker.NET does (M2 decision D8), at least 1.
let defaultParallel () = max 1 (Environment.ProcessorCount / 2)

/// A time as `--budget` takes it: 90s, 20m, 1h, or several in that order's reverse, as in 1h30m.
let duration (text: string) : TimeSpan option =
    let m =
        Regex.Match(text.Trim(), @"^(?:(\d{1,4})h)?(?:(\d{1,5})m)?(?:(\d{1,6})s)?$", RegexOptions.IgnoreCase)

    let part (i: int) =
        if m.Groups[i].Success then float m.Groups[i].Value else 0.0

    let time =
        TimeSpan.FromHours(part 1)
        + TimeSpan.FromMinutes(part 2)
        + TimeSpan.FromSeconds(part 3)

    if m.Success && time > TimeSpan.Zero then
        Some time
    else
        None

/// Merges the three sources and checks the result, returning every problem found. File values are relative to the
/// configuration file's folder (or the working directory when there's no file); command-line values to the working
/// directory.
let merge (workingDirectory: string) (configFile: string option) (file: FileSettings) (cli: CommandLineSettings) =
    let fileBase =
        configFile
        |> Option.map Path.GetDirectoryName
        |> Option.defaultValue workingDirectory

    let patterns baseDirectory =
        List.map (fun p ->
            {
                Base = baseDirectory
                Pattern = Glob.relativeTo baseDirectory p
            })

    let choose (fromCli: string list) (fromFile: string list option) =
        if List.isEmpty fromCli then
            fromFile |> Option.defaultValue [] |> patterns fileBase
        else
            fromCli |> patterns workingDirectory

    // `mutate` entries choose projects (a project file: .fsproj, or .csproj to be told it isn't F#) or source files
    // within them (M2 decision D5); the command line's --project and --mutate replace the file's list.
    let mutate = choose (cli.Projects @ cli.Mutate) file.Mutate

    let isProject (p: PathPattern) =
        Path.GetExtension(p.Pattern).EndsWith("proj", StringComparison.OrdinalIgnoreCase)

    // A threshold the file doesn't set is the default, and a message about it should say so.
    let threshold (fromFile: int option) (fallback: int) =
        match fromFile with
        | Some v -> v, string v
        | None -> fallback, $"{fallback}, the default"

    let high, highText = threshold file.Thresholds.High defaultThresholds.High
    let low, lowText = threshold file.Thresholds.Low defaultThresholds.Low
    let brk, breakText = threshold file.Thresholds.Break defaultThresholds.Break

    let output =
        match cli.Output, file.Output with
        | Some o, _ -> Path.GetFullPath(Path.Combine(workingDirectory, o))
        | None, Some o -> Path.GetFullPath(Path.Combine(fileBase, o))
        | None, None -> Path.Combine(fileBase, DefaultOutput)

    let settings =
        {
            Mutate = mutate |> List.filter isProject
            MutateFiles = mutate |> List.filter (isProject >> not)
            Exclude = file.Exclude |> Option.defaultValue [] |> patterns fileBase
            Full = cli.Full
            Since = cli.Since |> Option.orElse file.Since
            Parallel =
                cli.Parallel
                |> Option.orElse file.Parallel
                |> Option.defaultValue (defaultParallel ())
            Budget = cli.Budget |> Option.bind duration
            SerialTests = file.SerialTests |> Option.defaultValue [] |> patterns fileBase
            Tests = choose cli.Tests file.Tests
            TargetFramework = cli.TargetFramework |> Option.orElse file.TargetFramework
            Configuration =
                cli.Configuration
                |> Option.orElse file.Configuration
                |> Option.defaultValue DefaultConfiguration
            Mutators = file.Mutators
            Thresholds = { High = high; Low = low; Break = brk }
            Timeouts =
                {
                    BaselineSeconds = defaultArg file.Timeouts.BaselineSeconds defaultTimeouts.BaselineSeconds
                    ExtraSeconds = defaultArg file.Timeouts.ExtraSeconds defaultTimeouts.ExtraSeconds
                }
            Output = output
            Sample = cli.Sample
            SamplePerClass = cli.SamplePerClass
            Seed = cli.Seed
            SampleClasses = cli.SampleClasses
            FreshTests = cli.FreshTests
            Stalls = cli.Stalls
            Verbose = cli.Verbose
            WorkingDirectory = workingDirectory
            ConfigFile = configFile
            Ai =
                {
                    Command =
                        match file.Ai.Command with
                        | Some c when c.Contains '/' || c.Contains '\\' || Path.IsPathRooted c ->
                            Path.GetFullPath(Path.Combine(fileBase, c))
                        | Some c -> c
                        | None -> DefaultCommand
                    Model = file.Ai.Model |> Option.defaultValue DefaultModel
                    Effort = file.Ai.Effort |> Option.defaultValue DefaultEffort
                    MaxCalls =
                        cli.MaxCalls
                        |> Option.orElse file.Ai.MaxCalls
                        |> Option.defaultValue DefaultMaxCalls
                    MaxCostUsd =
                        cli.MaxCostUsd
                        |> Option.orElse file.Ai.MaxCostUsd
                        |> Option.defaultValue defaultMaxCostUsd
                    Exclude = file.Ai.Exclude |> Option.defaultValue [] |> patterns fileBase
                }
        }

    let blank (option: string) (value: string) =
        if String.IsNullOrWhiteSpace value then
            Some $"{option} needs a value"
        else
            None

    let problems =
        [
            yield! cli.Projects |> List.choose (blank "--project")
            yield! cli.Mutate |> List.choose (blank "--mutate")
            yield! cli.Tests |> List.choose (blank "--tests")
            yield! cli.Output |> Option.bind (blank "--output") |> Option.toList
            yield! cli.TargetFramework |> Option.bind (blank "--target-framework") |> Option.toList
            yield! cli.Configuration |> Option.bind (blank "--configuration") |> Option.toList
            if low > high then
                $"thresholds: low ({lowText}) must not be above high ({highText})"
            if brk > low then
                $"thresholds: break ({breakText}) must not be above low ({lowText})"
            match cli.Sample with
            | Some n when n < 1 -> $"--sample must be at least 1, not {n}"
            | _ -> ()
            match cli.SamplePerClass with
            | Some n when n < 1 -> $"--sample-per-class must be at least 1, not {n}"
            | _ -> ()
            if cli.Sample.IsSome && cli.SamplePerClass.IsSome then
                "--sample and --sample-per-class can't be combined"
            if cli.Seed.IsSome && cli.Sample.IsNone && cli.SamplePerClass.IsNone then
                "--seed only applies with --sample or --sample-per-class"
            if cli.Full && cli.Since.IsSome then
                "--full and --since can't be combined: --full mutates everything"
            yield! cli.Since |> Option.bind (blank "--since") |> Option.toList
            match cli.Parallel with
            | Some n when n < 1 -> $"--parallel must be at least 1, not {n}"
            | _ -> ()
            match cli.Budget with
            | Some b when (duration b).IsNone -> $"--budget must be a time such as 20m, 90s or 1h30m, not {b}"
            | _ -> ()
            if cli.Budget.IsSome && cli.SamplePerClass.IsSome then
                "--budget and --sample-per-class can't be combined"
            match cli.FreshTests with
            | Some v when not (List.contains v [ "auto"; "selected"; "all"; "both" ]) ->
                $"--fresh-tests must be auto, selected, all or both, not {v}"
            | _ -> ()
            match cli.Stalls with
            | Some v when not (List.contains v [ "stop"; "ignore"; "check" ]) ->
                $"--stalls must be stop, ignore or check, not {v}"
            | _ -> ()
            for c in cli.SampleClasses do
                if not (List.contains c [ "warm"; "warmWide"; "fresh" ]) then
                    $"--sample-class must be warm, warmWide or fresh, not {c}"
            if not cli.SampleClasses.IsEmpty && cli.SamplePerClass.IsNone then
                "--sample-class only applies with --sample-per-class"
            // As instar.json's ai.maxCalls and ai.maxCostUsd allow.
            match cli.MaxCalls with
            | Some n when n < 1 || n > 100000 -> $"--max-calls must be from 1 to 100000, not {n}"
            | _ -> ()
            match cli.MaxCostUsd with
            | Some d when d <= 0m || d > 1000m ->
                $"--max-cost-usd must be a number of US dollars above 0 and at most 1000, not {d}"
            | _ -> ()
        ]

    if List.isEmpty problems then
        Ok settings
    else
        Error problems

/// Finds and reads the configuration file, then merges it with the command line. `workingDirectory` is where
/// instar.json is looked for, and what --config and the other command-line paths are relative to.
let load
    (workingDirectory: string)
    (knownMutators: Set<string>)
    (cli: CommandLineSettings)
    : Result<Settings, string list> =
    try
        let defaultPath = Path.Combine(workingDirectory, DefaultConfigFile)

        let configFile =
            match cli.Config with
            | Some p -> Some(Path.GetFullPath(Path.Combine(workingDirectory, p)))
            | None when File.Exists defaultPath -> Some defaultPath
            | None -> None

        match configFile with
        | Some p when not (File.Exists p) -> Error [ $"configuration file not found: {p}" ]
        | Some p ->
            let shown = Path.GetRelativePath(workingDirectory, p)

            match ConfigFile.parse shown knownMutators (File.ReadAllText p) with
            | Error errors -> Error(errors |> List.map string)
            | Ok file -> merge workingDirectory (Some p) file cli
        | None -> merge workingDirectory None ConfigFile.empty cli
    with
    // An unreadable file or an impossible path is a problem to report, not a crash.
    | :? IOException
    | :? UnauthorizedAccessException
    | :? ArgumentException as e -> Error [ $"cannot read the configuration: {e.Message}" ]
