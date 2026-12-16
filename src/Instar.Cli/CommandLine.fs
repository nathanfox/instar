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

    interface IArgParserTemplate with
        member this.Usage =
            match this with
            | Config _ -> $"the configuration file (default: {DefaultConfigFile} in the current folder, if present)."
            | Project _ -> "mutate only these projects: a path or glob; repeat for more. Overrides \"mutate\"."
            | Mutate _ ->
                "mutate only these projects (.fsproj) or source files: a path or glob; repeat for more. Overrides \"mutate\"."
            | Full -> "mutate all the code, not just the code changed since the base branch."
            | Parallel _ ->
                $"run tests in at most this many processes at once (default: half the logical processors, {defaultParallel ()} here)."
            | Budget _ ->
                "stop after this time, such as 20m or 1h30m, builds included: changed code and cheap mutants go first, and the rest are reported as not run."
            | Since _ ->
                "mutate the code changed since this git ref's merge base with HEAD (default: origin/HEAD, main, master, origin/main or origin/master)."
            | Tests _ -> "run only these test projects: a path or glob; repeat for more. Overrides \"tests\"."
            | Target_Framework _ -> "the target framework to analyse and test when projects target several."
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

/// What Argu parses. Each command is a subcommand; M1+ give them options of their own.
[<RequireQualifiedAccess; HelpFlags("--help", "-h")>]
type Arguments =
    | [<SubCommand; CliPrefix(CliPrefix.None)>] Run of ParseResults<RunArguments>
    | [<SubCommand; CliPrefix(CliPrefix.None)>] Estimate of ParseResults<EstimateArguments>
    | [<SubCommand; CliPrefix(CliPrefix.None)>] Rank
    | [<SubCommand; CliPrefix(CliPrefix.None)>] Report
    | [<SubCommand; CliPrefix(CliPrefix.None)>] Doctor
    | Version

    interface IArgParserTemplate with
        member this.Usage =
            match this with
            | Run _ -> "mutation-test the F# projects, and merge Stryker.NET's C# reports."
            | Estimate _ -> "estimate how long a run would take: all the code, the changed code and each project."
            | Rank -> "rank surviving mutants with AI, as advice (opt-in)."
            | Report -> "write or merge reports: Stryker schema JSON and HTML."
            | Doctor -> "check the environment: .NET SDK, test frameworks, Stryker.NET."
            | Version -> "print the version and exit."

type Command =
    | Run of CommandLineSettings
    | Estimate of CommandLineSettings
    | Rank
    | Report
    | Doctor

module Command =
    let name =
        function
        | Run _ -> "run"
        | Estimate _ -> "estimate"
        | Rank -> "rank"
        | Report -> "report"
        | Doctor -> "doctor"

    /// The milestone in the product plan that delivers the command.
    let plannedFor =
        function
        | Run _ -> "M1"
        | Estimate _ -> "M2"
        | Report -> "M3"
        | Rank -> "M4"
        | Doctor -> "M5"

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

let parse (argv: string array) : ParseOutcome =
    try
        let results = parser.ParseCommandLine(argv, raiseOnUsage = true)

        match results.GetAllResults() with
        | all when List.contains Arguments.Version all -> Version
        | [] -> Invalid("ERROR: no command given.\n" + parser.PrintUsage())
        | [ Arguments.Run r ] -> Execute(Run(runSettings r))
        | [ Arguments.Estimate r ] -> Execute(Estimate(estimateSettings r))
        | [ Arguments.Rank ] -> Execute Rank
        | [ Arguments.Report ] -> Execute Report
        | [ Arguments.Doctor ] -> Execute Doctor
        // Argu rejects a second subcommand itself ("cannot run multiple subcommands"), so nothing else gets here.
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

let private notImplemented (err: TextWriter) command =
    err.WriteLine $"instar {Command.name command}: not implemented yet (planned for {Command.plannedFor command})."
    ExitCode.NotImplemented

/// A folder's path with every symbolic link in it resolved, as the shell's current folder is. MSBuild and NuGet
/// record project paths as they're given, and one repository reached by two spellings (`/var/...` and
/// `/private/var/...` on macOS) can lose project references between restore and build. `..` is applied before links
/// are resolved, unlike `cd -P`; working folders don't contain it. If a folder can't be read, its path is used as it
/// is.
let rec physicalPath (folder: string) =
    try
        resolveLinks folder
    with
    | :? IOException
    | :? UnauthorizedAccessException -> Path.GetFullPath folder

and private resolveLinks (folder: string) =
    let full = Path.GetFullPath folder
    let root = Path.GetPathRoot full

    full
        .Substring(root.Length)
        .Split([| Path.DirectorySeparatorChar; Path.AltDirectorySeparatorChar |], StringSplitOptions.RemoveEmptyEntries)
    |> Array.fold
        (fun (current: string) part ->
            let next = Path.Combine(current, part)

            match DirectoryInfo(next).ResolveLinkTarget true with
            | null -> next
            // The target's own folders may be links too.
            | target -> physicalPath target.FullName)
        root

/// Runs the command line in `workingDirectory`, writing to `out` and `err`, and returns the exit code. `interrupt`
/// (Ctrl+C) stops a run early.
let runInterruptible
    (interrupt: CancellationToken)
    (workingDirectory: string)
    (out: TextWriter)
    (err: TextWriter)
    (argv: string array)
    : int =
    let workingDirectory = physicalPath workingDirectory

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
    | Execute(Run cli as command)
    | Execute(Estimate cli as command) ->
        // A bad configuration is a usage error, reported in full before anything runs.
        match Settings.load workingDirectory Instar.FSharp.Generator.Mutators.names cli with
        | Error problems ->
            for problem in problems do
                err.WriteLine $"ERROR: {problem}"

            ExitCode.UsageError
        | Ok settings ->
            let purpose =
                match command with
                | Estimate _ -> Run.Estimating
                | _ -> Run.Testing

            Run.run (version ()) purpose settings interrupt out err
    | Execute command -> notImplemented err command

/// Runs the command line in `workingDirectory`, with nothing to interrupt it.
let runIn (workingDirectory: string) (out: TextWriter) (err: TextWriter) (argv: string array) : int =
    runInterruptible CancellationToken.None workingDirectory out err argv

/// Runs the command line in the current directory.
let run (out: TextWriter) (err: TextWriter) (argv: string array) : int =
    runIn Environment.CurrentDirectory out err argv
