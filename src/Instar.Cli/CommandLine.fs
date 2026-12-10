/// Parses the command line and dispatches to a command.
module Instar.Cli.CommandLine

open System.IO
open System.Reflection
open Argu

/// What Argu parses. Each command is a subcommand; M1+ give them options of their own.
[<RequireQualifiedAccess; HelpFlags("--help", "-h")>]
type Arguments =
    | [<SubCommand; CliPrefix(CliPrefix.None)>] Run
    | [<SubCommand; CliPrefix(CliPrefix.None)>] Estimate
    | [<SubCommand; CliPrefix(CliPrefix.None)>] Rank
    | [<SubCommand; CliPrefix(CliPrefix.None)>] Report
    | [<SubCommand; CliPrefix(CliPrefix.None)>] Doctor
    | Version

    interface IArgParserTemplate with
        member this.Usage =
            match this with
            | Run -> "mutation-test the F# projects, and merge Stryker.NET's C# reports."
            | Estimate -> "estimate a run's cost before spending it."
            | Rank -> "rank surviving mutants with AI, as advice (opt-in)."
            | Report -> "write or merge reports: Stryker schema JSON and HTML."
            | Doctor -> "check the environment: .NET SDK, test frameworks, Stryker.NET."
            | Version -> "print the version and exit."

type Command =
    | Run
    | Estimate
    | Rank
    | Report
    | Doctor

module Command =
    let name =
        function
        | Run -> "run"
        | Estimate -> "estimate"
        | Rank -> "rank"
        | Report -> "report"
        | Doctor -> "doctor"

    /// The milestone in the product plan that delivers the command.
    let plannedFor =
        function
        | Run
        | Report -> "M1"
        | Estimate -> "M2"
        | Rank -> "M4"
        | Doctor -> "M5"

type ParseOutcome =
    | Help of usage: string
    | Version
    | Execute of Command
    | Invalid of message: string

let private parser = ArgumentParser.Create<Arguments>(programName = "instar")

let parse (argv: string array) : ParseOutcome =
    try
        let results = parser.ParseCommandLine(argv, raiseOnUsage = true)

        match results.GetAllResults() with
        | all when List.contains Arguments.Version all -> Version
        | [] -> Invalid("ERROR: no command given.\n" + parser.PrintUsage())
        | [ Arguments.Run ] -> Execute Run
        | [ Arguments.Estimate ] -> Execute Estimate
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

/// Runs the command line, writing to `out` and `err`, and returns the exit code.
let run (out: TextWriter) (err: TextWriter) (argv: string array) : int =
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
    | Execute command ->
        err.WriteLine $"instar {Command.name command}: not implemented yet (planned for {Command.plannedFor command})."
        ExitCode.NotImplemented
