/// Parses the command line and dispatches to a command.
module Instar.Cli.CommandLine

open System
open System.IO
open System.Reflection
open System.Threading
open Argu
open Instar.Config
open Instar.Config.Settings

/// `instar run`'s options (M1 decision D5). Command-line values override instar.json.
[<RequireQualifiedAccess; HelpFlags("--help", "-h")>]
type RunArguments =
    | [<Unique>] Config of path: string
    | [<AltCommandLine("-p")>] Project of pattern: string
    | Mutate of pattern: string
    | [<Unique>] Full
    | [<Unique>] Since of git_ref: string
    | [<Unique>] Parallel of count: int
    | [<Unique>] Budget of time: string
    | Tests of pattern: string
    | [<Unique>] Target_Framework of tfm: string
    | [<Unique; AltCommandLine("-c")>] Configuration of name: string
    | [<Unique>] Output of path: string
    | [<Unique>] Sample of count: int
    | [<Unique; Hidden>] Sample_Per_Class of count: int
    | [<Unique>] Seed of seed: int
    | [<Hidden>] Sample_Class of costClass: string
    | [<Unique; Hidden>] Fresh_Tests of mode: string
    | [<Unique; Hidden>] Stalls of mode: string
    | [<Unique; AltCommandLine("-v")>] Verbose
    | [<Unique>] Rank
    | [<Unique>] Dry_Run
    | [<Unique>] Consent
    | [<Unique>] No_Cache
    | [<Unique>] Max_Calls of count: int
    | [<Unique>] Max_Cost_Usd of usd: decimal

    interface IArgParserTemplate with
        member this.Usage =
            match this with
            | Config _ -> $"the configuration file (default: {DefaultConfigFile} in the current folder, if present)."
            | Rank -> "after the run, rank its surviving mutants with AI, as advice: see `instar rank --help`."
            | Dry_Run -> "with --rank: write the prompts and say what would be sent, and send nothing."
            | Consent ->
                "with --rank: send without asking, this time only. Without a terminal, only this gives consent."
            | No_Cache ->
                "with --rank: ask about every survivor again, whatever the cache has; the answers replace those kept."
            | Max_Calls _ -> "with --rank: the most calls the ranking makes. Overrides \"ai.maxCalls\" (default: 100)."
            | Max_Cost_Usd _ ->
                "with --rank: the most the ranking may cost, in US dollars at the provider's reported rates. Overrides \"ai.maxCostUsd\" (default: 5)."
            | Project _ -> "mutate only these projects: a path or glob; repeat for more. Overrides \"mutate\"."
            | Mutate _ ->
                "mutate only these projects (.fsproj) or source files: a path (a file or a folder) or glob; repeat for more. Overrides \"mutate\"."
            | Full -> "mutate all the code, not just the code changed since the base branch."
            | Parallel _ ->
                $"run tests in at most this many processes at once (default: half the logical processors, {defaultParallel ()} here)."
            | Budget _ ->
                "stop after this time, such as 20m or 1h30m, builds included: changed code and cheap mutants go first, and the rest are reported as not run."
            | Since _ ->
                "mutate the code changed since this git ref's merge base with HEAD (default: origin/HEAD, main, master, origin/main or origin/master)."
            | Tests _ -> "run only these test projects: a path or glob; repeat for more. Overrides \"tests\"."
            | Target_Framework _ -> "the target framework to analyze and test when projects target several."
            | Configuration _ ->
                $"the build configuration to mutate and test, such as Release (default: {DefaultConfiguration})."
            | Output _ -> $"Instar's folder for builds, reports and logs (default: {DefaultOutput})."
            | Sample _ -> "run only this many randomly chosen mutants; the report says it's a sample."
            | Sample_Per_Class _ ->
                "run at most this many randomly chosen mutants of each cost class in each test project (for profiling)."
            | Seed _ -> "the random seed for --sample, to repeat a sample."
            | Sample_Class _ ->
                "with --sample-per-class, sample only this cost class (warm, warmWide or fresh); repeatable."
            | Fresh_Tests _ ->
                "which tests a mutant needing a fresh process runs: auto, selected (the tests that reach it), all or both."
            | Stalls _ ->
                "when a mutant's run goes silent: stop (it's a Timeout), ignore (only the time limit stops it) or check (record it and go on)."
            | Verbose -> "print more detail while running."

/// `instar estimate`'s options: those of `run` that choose what it would do.
[<RequireQualifiedAccess; HelpFlags("--help", "-h")>]
type EstimateArguments =
    | [<Unique>] Config of path: string
    | [<AltCommandLine("-p")>] Project of pattern: string
    | Mutate of pattern: string
    | [<Unique>] Since of git_ref: string
    | [<Unique>] Parallel of count: int
    | Tests of pattern: string
    | [<Unique>] Target_Framework of tfm: string
    | [<Unique; AltCommandLine("-c")>] Configuration of name: string
    | [<Unique>] Output of path: string
    | [<Unique; AltCommandLine("-v")>] Verbose

    interface IArgParserTemplate with
        member this.Usage =
            let asRun (argument: RunArguments) = (argument :> IArgParserTemplate).Usage

            match this with
            | Config path -> asRun (RunArguments.Config path)
            | Project pattern -> asRun (RunArguments.Project pattern)
            | Mutate pattern -> asRun (RunArguments.Mutate pattern)
            | Since _ ->
                "also estimate the code changed since this git ref's merge base with HEAD (default: as for run, if there is one)."
            | Parallel count -> asRun (RunArguments.Parallel count)
            | Tests pattern -> asRun (RunArguments.Tests pattern)
            | Target_Framework tfm -> asRun (RunArguments.Target_Framework tfm)
            | Configuration name -> asRun (RunArguments.Configuration name)
            | Output path -> asRun (RunArguments.Output path)
            | Verbose -> asRun RunArguments.Verbose

/// `instar doctor`'s options: those of `run` that choose the projects and how they're built.
[<RequireQualifiedAccess; HelpFlags("--help", "-h")>]
type DoctorArguments =
    | [<Unique>] Config of path: string
    | [<AltCommandLine("-p")>] Project of pattern: string
    | Mutate of pattern: string
    | Tests of pattern: string
    | [<Unique>] Target_Framework of tfm: string
    | [<Unique; AltCommandLine("-c")>] Configuration of name: string

    interface IArgParserTemplate with
        member this.Usage =
            let asRun (argument: RunArguments) = (argument :> IArgParserTemplate).Usage

            match this with
            | Config path -> asRun (RunArguments.Config path)
            | Project pattern -> asRun (RunArguments.Project pattern)
            | Mutate pattern -> asRun (RunArguments.Mutate pattern)
            | Tests pattern -> asRun (RunArguments.Tests pattern)
            | Target_Framework tfm -> asRun (RunArguments.Target_Framework tfm)
            | Configuration name -> asRun (RunArguments.Configuration name)

/// `instar rank`'s options (M4 decisions D1 and D2).
[<RequireQualifiedAccess; HelpFlags("--help", "-h")>]
type RankArguments =
    | [<MainCommand>] Reports of report: string list
    | [<Unique>] Config of path: string
    | [<Unique>] Output of path: string
    | [<Unique>] Dry_Run
    | [<Unique>] Consent
    | [<Unique>] Withdraw_Consent
    | [<Unique>] No_Cache
    | [<Unique>] Max_Calls of count: int
    | [<Unique>] Max_Cost_Usd of usd: decimal

    interface IArgParserTemplate with
        member this.Usage =
            match this with
            | Reports _ ->
                "the mutation-testing reports to rank, Instar's or Stryker.NET's: paths or globs (default: the last run's)."
            | Config path -> (RunArguments.Config path :> IArgParserTemplate).Usage
            | Output path -> (RunArguments.Output path :> IArgParserTemplate).Usage
            | Dry_Run ->
                "write the prompts to Instar's folder and say what would be sent, and to which command; send nothing."
            | Consent ->
                "send without asking, this time only. Without a terminal, only this gives consent; on one, the first ranking of a repository asks."
            | Withdraw_Consent -> "remove the consent kept for this repository, and do nothing else."
            | No_Cache ->
                $"ask about every survivor again, whatever the cache has ({DefaultOutput}/cache/rank.jsonl); the answers replace those kept."
            | Max_Calls _ ->
                "the most calls this ranking makes; the rest are listed as not ranked. Overrides \"ai.maxCalls\" (default: 100)."
            | Max_Cost_Usd _ ->
                "the most this ranking may cost, in US dollars at the provider's reported rates; the rest are listed as not ranked. Overrides \"ai.maxCostUsd\" (default: 5)."

/// What Argu parses. Each command is a subcommand, with options of its own.
[<RequireQualifiedAccess; HelpFlags("--help", "-h")>]
type Arguments =
    | [<SubCommand; CliPrefix(CliPrefix.None)>] Run of ParseResults<RunArguments>
    | [<SubCommand; CliPrefix(CliPrefix.None)>] Estimate of ParseResults<EstimateArguments>
    | [<SubCommand; CliPrefix(CliPrefix.None)>] Rank of ParseResults<RankArguments>
    | [<SubCommand; CliPrefix(CliPrefix.None)>] Doctor of ParseResults<DoctorArguments>
    | Version

    interface IArgParserTemplate with
        member this.Usage =
            match this with
            | Run _ -> "mutation-test the F# projects."
            | Estimate _ -> "estimate how long a run would take: all the code, the changed code and each project."
            | Rank _ -> "rank surviving mutants, Instar's and Stryker.NET's, with AI, as advice (opt-in)."
            | Doctor _ -> "say what would stop a run here, and the fix, without building anything or sending any code."
            | Version -> "print the version and exit."

/// `instar rank`, as parsed.
type RankRequest =
    {
        Settings: CommandLineSettings
        Reports: string list
        Options: Rank.Options
        Withdraw: bool
    }

type Command =
    /// With `--rank`, its options.
    | Run of CommandLineSettings * Rank.Options option
    | Estimate of CommandLineSettings
    | Rank of RankRequest
    | Doctor of CommandLineSettings

type ParseOutcome =
    | Help of usage: string
    | Version
    | Execute of Command
    | Invalid of message: string

let private parser = ArgumentParser.Create<Arguments>(programName = "instar")

let private runSettings (r: ParseResults<RunArguments>) : CommandLineSettings =
    {
        Config = r.TryGetResult RunArguments.Config
        Projects = r.GetResults RunArguments.Project
        Mutate = r.GetResults RunArguments.Mutate
        Full = r.Contains RunArguments.Full
        Since = r.TryGetResult RunArguments.Since
        Parallel = r.TryGetResult RunArguments.Parallel
        Budget = r.TryGetResult RunArguments.Budget
        Tests = r.GetResults RunArguments.Tests
        TargetFramework = r.TryGetResult RunArguments.Target_Framework
        Configuration = r.TryGetResult RunArguments.Configuration
        Output = r.TryGetResult RunArguments.Output
        Sample = r.TryGetResult RunArguments.Sample
        SamplePerClass = r.TryGetResult RunArguments.Sample_Per_Class
        Seed = r.TryGetResult RunArguments.Seed
        SampleClasses = r.GetResults RunArguments.Sample_Class
        FreshTests = r.TryGetResult RunArguments.Fresh_Tests
        Stalls = r.TryGetResult RunArguments.Stalls
        Verbose = r.Contains RunArguments.Verbose
        MaxCalls = r.TryGetResult RunArguments.Max_Calls
        MaxCostUsd = r.TryGetResult RunArguments.Max_Cost_Usd
    }

let private estimateSettings (r: ParseResults<EstimateArguments>) : CommandLineSettings =
    { noCommandLineSettings with
        Config = r.TryGetResult EstimateArguments.Config
        Projects = r.GetResults EstimateArguments.Project
        Mutate = r.GetResults EstimateArguments.Mutate
        Since = r.TryGetResult EstimateArguments.Since
        Parallel = r.TryGetResult EstimateArguments.Parallel
        Tests = r.GetResults EstimateArguments.Tests
        TargetFramework = r.TryGetResult EstimateArguments.Target_Framework
        Configuration = r.TryGetResult EstimateArguments.Configuration
        Output = r.TryGetResult EstimateArguments.Output
        Verbose = r.Contains EstimateArguments.Verbose
    }

let private doctorSettings (r: ParseResults<DoctorArguments>) : CommandLineSettings =
    { noCommandLineSettings with
        Config = r.TryGetResult DoctorArguments.Config
        Projects = r.GetResults DoctorArguments.Project
        Mutate = r.GetResults DoctorArguments.Mutate
        Tests = r.GetResults DoctorArguments.Tests
        TargetFramework = r.TryGetResult DoctorArguments.Target_Framework
        Configuration = r.TryGetResult DoctorArguments.Configuration
    }

let parse (argv: string array) : ParseOutcome =
    try
        let results = parser.ParseCommandLine(argv, raiseOnUsage = true)

        match results.GetAllResults() with
        | all when List.contains Arguments.Version all -> Version
        | [] -> Invalid("ERROR: no command given.\n" + parser.PrintUsage())
        | [ Arguments.Run r ] ->
            let ranked = r.Contains RunArguments.Rank
            let dryRun = r.Contains RunArguments.Dry_Run
            let consent = r.Contains RunArguments.Consent
            let noCache = r.Contains RunArguments.No_Cache

            let capped =
                r.Contains RunArguments.Max_Calls || r.Contains RunArguments.Max_Cost_Usd

            if (dryRun || consent || noCache || capped) && not ranked then
                let option =
                    if dryRun then "--dry-run"
                    elif consent then "--consent"
                    elif noCache then "--no-cache"
                    elif r.Contains RunArguments.Max_Calls then "--max-calls"
                    else "--max-cost-usd"

                Invalid($"ERROR: {option} applies only with --rank.\n" + parser.PrintUsage())
            elif dryRun && consent then
                Invalid
                    $"ERROR: --dry-run and --consent can't be combined: a dry run sends nothing.\n{parser.PrintUsage()}"
            else
                let options =
                    if ranked then
                        Some
                            {
                                Rank.DryRun = dryRun
                                Rank.Consent = consent
                                Rank.NoCache = noCache
                            }
                    else
                        None

                Execute(Run(runSettings r, options))
        | [ Arguments.Estimate r ] -> Execute(Estimate(estimateSettings r))
        | [ Arguments.Rank r ] ->
            let dryRun = r.Contains RankArguments.Dry_Run
            let consent = r.Contains RankArguments.Consent
            let withdraw = r.Contains RankArguments.Withdraw_Consent
            let noCache = r.Contains RankArguments.No_Cache
            let reports = r.GetResults RankArguments.Reports |> List.concat

            let capped =
                r.Contains RankArguments.Max_Calls || r.Contains RankArguments.Max_Cost_Usd

            if withdraw && (dryRun || consent || noCache || capped || not reports.IsEmpty) then
                Invalid
                    $"ERROR: --withdraw-consent does nothing else: give it without reports, --dry-run, --consent, --no-cache or caps.\n{parser.PrintUsage()}"
            elif dryRun && consent then
                Invalid
                    $"ERROR: --dry-run and --consent can't be combined: a dry run sends nothing.\n{parser.PrintUsage()}"
            else
                Execute(
                    Rank
                        {
                            Settings =
                                { noCommandLineSettings with
                                    Config = r.TryGetResult RankArguments.Config
                                    Output = r.TryGetResult RankArguments.Output
                                    MaxCalls = r.TryGetResult RankArguments.Max_Calls
                                    MaxCostUsd = r.TryGetResult RankArguments.Max_Cost_Usd
                                }
                            Reports = reports
                            Options =
                                {
                                    Rank.DryRun = dryRun
                                    Rank.Consent = consent
                                    Rank.NoCache = noCache
                                }
                            Withdraw = withdraw
                        }
                )
        | [ Arguments.Doctor r ] -> Execute(Doctor(doctorSettings r))
        // Argu rejects a second subcommand itself, so nothing else gets here.
        | other -> invalidOp $"Unexpected arguments from Argu: %A{other}"
    with
    | :? ArguParseException as e when e.ErrorCode = ErrorCode.HelpText -> Help e.Message
    | :? ArguParseException as e -> Invalid e.Message

/// The tool's version: from the git tag via MinVer once packaging is set up (M0 T4).
let version () =
    let assembly = Assembly.GetExecutingAssembly()

    match assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>() with
    | null -> string (assembly.GetName().Version)
    | attribute -> attribute.InformationalVersion

/// A folder's path with every symbolic link in it resolved (Paths.physical).
let physicalPath (folder: string) = Paths.physical folder

/// What the commands need from outside: the ranking's world (the terminal, the consent store's folder, the provider's
/// processes) and the mutation run. Tests replace them.
type Host =
    {
        Rank: Rank.World
        Mutate: string -> Run.Purpose -> Settings -> CancellationToken -> TextWriter -> TextWriter -> Run.Outcome
    }

/// This machine.
let host = { Rank = Rank.world; Mutate = Run.run }

/// Runs the command line in `workingDirectory` with the host given, writing to `out` and `err`, and returns the exit
/// code. `interrupt` (Ctrl+C) stops a run early.
let runWith
    (host: Host)
    (interrupt: CancellationToken)
    (workingDirectory: string)
    (out: TextWriter)
    (err: TextWriter)
    (argv: string array)
    : int =
    let workingDirectory = physicalPath workingDirectory

    let load (cli: CommandLineSettings) =
        Settings.load workingDirectory Instar.FSharp.Generator.Mutators.names cli

    // A bad configuration is a usage error, reported in full before anything runs.
    let withSettings (cli: CommandLineSettings) (go: Settings -> int) =
        match load cli with
        | Error problems ->
            for problem in problems do
                err.WriteLine $"ERROR: {problem}"

            ExitCode.UsageError
        | Ok settings -> go settings

    match parse argv with
    | Help usage ->
        out.WriteLine usage
        ExitCode.Success
    | Version ->
        out.WriteLine $"instar {version ()}"
        ExitCode.Success
    | Invalid message ->
        err.WriteLine message
        ExitCode.UsageError
    | Execute(Run(cli, ranking)) ->
        withSettings cli (fun settings ->
            match ranking with
            | None -> (host.Mutate (version ()) Run.Testing settings interrupt out err).ExitCode
            | Some options ->
                let prior = Rank.beforeRun host.Rank settings options err
                let outcome = host.Mutate (version ()) Run.Testing settings interrupt out err
                Rank.afterRun host.Rank settings options prior outcome interrupt out err
                outcome.ExitCode)
    | Execute(Estimate cli) ->
        withSettings cli (fun settings -> (host.Mutate (version ()) Run.Estimating settings interrupt out err).ExitCode)
    | Execute(Rank request) ->
        withSettings request.Settings (fun settings ->
            if request.Withdraw then
                Rank.withdraw host.Rank settings out err
            else
                Rank.rank host.Rank settings request.Options request.Reports interrupt out err)
    // Here a bad configuration is one more finding.
    | Execute(Doctor cli) -> Doctor.run host.Rank (version ()) workingDirectory (load cli) interrupt out err

/// Runs the command line in `workingDirectory`, writing to `out` and `err`, and returns the exit code. `interrupt`
/// (Ctrl+C) stops a run early.
let runInterruptible
    (interrupt: CancellationToken)
    (workingDirectory: string)
    (out: TextWriter)
    (err: TextWriter)
    (argv: string array)
    : int =
    runWith host interrupt workingDirectory out err argv

/// Runs the command line in `workingDirectory`, with nothing to interrupt it.
let runIn (workingDirectory: string) (out: TextWriter) (err: TextWriter) (argv: string array) : int =
    runInterruptible CancellationToken.None workingDirectory out err argv

/// Runs the command line in the current directory.
let run (out: TextWriter) (err: TextWriter) (argv: string array) : int =
    runIn Environment.CurrentDirectory out err argv
