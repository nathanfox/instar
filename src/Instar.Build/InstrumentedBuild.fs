/// Building the user's projects in Instar's own folder: restore, the plain build (which analysis needs, and which is
/// timed as the baseline), and the instrumented build with rollback rounds. Every step passes `ArtifactsPath`, so all
/// output (`project.assets.json`, `bin`, `obj`) lands under `<output>/build` and the user's own folders are never
/// written (M1 decision D2, proved on six repositories by spike T2).
module Instar.Build.InstrumentedBuild

open System
open System.IO
open Instar.FSharp.Generator

/// What to build, and where.
type Settings =
    {
        /// The repository folder: commands run there.
        Root: string
        /// Instar's output folder (`.instar`).
        Output: string
        /// The projects to build: the test projects, which build the projects they reference.
        Projects: string list
        /// `Debug` unless the user asks otherwise (M2 decision D13). Passed to restore too: a bare restore sets no configuration before
        /// `Directory.Build.props` runs (real-world trial: FSharpLint then made restore warnings errors).
        Configuration: string
        /// How long one restore or build of one project may take before it's stopped and counted as failed.
        Timeout: TimeSpan
    }

/// Where all build output goes.
let artifactsPath (settings: Settings) = Path.Combine(settings.Output, "build")

/// Where the generation and its glue go.
let generatedPath (settings: Settings) =
    Path.Combine(settings.Output, "generated")

/// The global properties of every MSBuild step: project loading must use them too.
let globalProperties (settings: Settings) =
    [
        "ArtifactsPath", artifactsPath settings
        "Configuration", settings.Configuration
        // A project that packs when it builds, often only in Release, with a `PackageOutputPath` of its own would leave
        // a package of the mutated library in the user's folder.
        "GeneratePackageOnBuild", "false"
    ]

/// One step over all projects: the commands it ran, and whether all succeeded.
type Step =
    {
        Runs: Dotnet.Run list
        Duration: TimeSpan
        /// What explains a failure beyond the commands' errors: for a restore, what a command a restore target ran
        /// printed before it failed, which MSB3073 doesn't say.
        Details: string list
        /// The commands run again to find the details, at normal verbosity: for the log.
        Again: Dotnet.Run list
    }

/// Every command of the step succeeded.
let succeeded (step: Step) =
    step.Runs |> List.forall Dotnet.succeeded

/// The output of the step's commands, in order.
let output (step: Step) = step.Runs |> List.collect _.Output

let private each (settings: Settings) (command: string) (extra: string list) =
    let runs =
        [
            for p in settings.Projects do
                Dotnet.run
                    settings.Root
                    settings.Timeout
                    [
                        command
                        p
                        "-nologo"
                        "-v:q"
                        "-clp:NoSummary"
                        yield! Msbuild.propertyArguments (globalProperties settings)
                        yield! extra
                    ]
        ]

    {
        Runs = runs
        Duration = runs |> List.sumBy (fun r -> r.Duration.Ticks) |> TimeSpan.FromTicks
        Details = []
        Again = []
    }

/// Creates Instar's output folder. A folder Instar creates, or its default `.instar`, gets a `.gitignore` of `*`, so
/// it's never committed (M1 decision D5). An existing folder by another name (`--output .`) is the user's: its
/// `.gitignore` is left alone.
let prepareOutput (output: string) =
    let isNew = not (Directory.Exists output)
    Directory.CreateDirectory output |> ignore
    let gitignore = Path.Combine(output, ".gitignore")
    let name = Path.GetFileName(Path.TrimEndingDirectorySeparator output)

    if (isNew || name = ".instar") && not (File.Exists gitignore) then
        File.WriteAllText(gitignore, "*\n")

/// What each command MSB3073 says failed printed first, from a log at normal verbosity on one node (so no other
/// project's lines come between): the lines between MSBuild's echo of the command and the error, the last 30 of them.
/// At quiet verbosity MSBuild gives only the error, that the command exited with a code (FSharpx's Paket under SDK 11,
/// M2 T12). The command is matched with its whitespace collapsed; one without its echo in the log (a command of
/// several lines) is left out.
let internal commandOutput (log: string list) =
    let failed =
        Text.RegularExpressions.Regex(@"error MSB3073: The command ""(.*)"" exited with code -?\d+")

    let collapsed (text: string) =
        Text.RegularExpressions.Regex.Replace(text.Trim(), @"\s+", " ")

    // A line as MSBuild writes it with several nodes: `1>` before it.
    let plain (line: string) =
        Text.RegularExpressions.Regex.Replace(line, @"^\s*\d+>", "").Trim()

    [
        for i, line in List.indexed log do
            let m = failed.Match line

            if m.Success then
                let command = collapsed m.Groups[1].Value
                let before = log |> List.take i |> List.map plain

                match before |> List.tryFindIndexBack (fun l -> collapsed l = command) with
                | Some echo ->
                    let printed =
                        before
                        |> List.skip (echo + 1)
                        |> List.filter (String.IsNullOrWhiteSpace >> not)
                        |> List.rev
                        |> List.truncate 30
                        |> List.rev

                    command, printed
                | None -> ()
    ]
    |> List.distinctBy fst

/// Restores the projects into the artifacts folder, and marks Instar's output folder as never to be committed. A
/// project whose restore failed with MSB3073 is restored again, at normal verbosity on one node, for what the failing
/// command printed (`commandOutput`), in the step's details: a restore target's command then runs a second time, once.
let restore (settings: Settings) =
    prepareOutput settings.Output
    let step = each settings "restore" []

    let again =
        [
            for r in step.Runs do
                if not (Dotnet.succeeded r) && r.Output |> List.exists _.Contains("error MSB3073") then
                    let normal =
                        (r.Arguments |> List.map (fun a -> if a = "-v:q" then "-v:n" else a))
                        @ [ "-m:1" ]

                    Dotnet.run settings.Root settings.Timeout normal
        ]

    let details =
        [
            for a in again do
                for command, printed in commandOutput a.Output do
                    if printed.IsEmpty then
                        $"`{command}` printed nothing before it failed."
                    else
                        $"`{command}` printed:"
                        yield! printed |> List.map (fun l -> "  " + l)
        ]

    { step with
        Details = details
        Again = again
        Duration = step.Duration + (again |> List.sumBy _.Duration.Ticks |> TimeSpan.FromTicks)
    }

/// The plain build: the baseline for timing, and what analysis reads referenced projects' assemblies from.
let plainBuild (settings: Settings) =
    each settings "build" [ "--no-restore" ]

/// One instrumented build: what was dropped before it, and its errors.
type Round =
    {
        Dropped: Set<int>
        Step: Step
        Errors: Rollback.CompileError list
        Mapping: Rollback.Mapping
    }

/// How the instrumented build ended.
type Outcome =
    /// Built, with this generation (its dropped sites rolled back), by this step.
    | Built of Generation.Generation * Step
    /// No further site to drop, or out of rounds: the last round's errors that no site explains.
    | Failed of Rollback.Mapping

/// The instrumented build's rounds and outcome.
type Result =
    { Rounds: Round list; Outcome: Outcome }

/// Why each rolled-back site was dropped: the first compile error that mapped to it.
let rollbackCauses (result: Result) : Map<int, Rollback.CompileError> =
    result.Rounds
    |> List.rev
    |> List.fold (fun causes round -> Map.fold (fun m id e -> Map.add id e m) causes round.Mapping.Causes) Map.empty

/// The properties that make errors of warnings, off: the compiler's, and MSBuild's own pair, which make errors of the
/// warnings the compiler leaves as warnings. As global properties, no project file can set them again.
let private warningsNotErrors =
    [
        "TreatWarningsAsErrors", "false"
        "WarningsAsErrors", ""
        "MSBuildTreatWarningsAsErrors", "false"
        "MSBuildWarningsAsErrors", ""
    ]

/// Generates (with the sites dropped so far), writes the glue, and builds; on compile errors, drops the sites they map
/// to and tries again, at most `maxRounds` times after the first. `generate` must number sites the same way each
/// time (`Generation.generate` does), so a dropped id always names the same site. `ignoreCase` follows the file
/// system, for matching error paths.
///
/// Warnings aren't errors in it, whatever the projects set: a warning in instrumented code can come from Instar's own
/// wrapping, and can name no mutant to roll back, which failed the whole build (FSharpLint in Release: FS3569 at every
/// recursive call of a `[<TailCall>]` function; M5 T4). The user's code is checked under the user's settings by the plain
/// build, which comes first. `Glue.instarTargets` undoes `--warnaserror+` in `OtherFlags`; codes listed there
/// (`--warnaserror:25`) and MSBuild's own `-warnaserror` in a `Directory.Build.rsp` still hold.
let build (settings: Settings) (ignoreCase: bool) (maxRounds: int) (generate: Set<int> -> Generation.Generation) =
    let generated = generatedPath settings

    let rec round (dropped: Set<int>) (rounds: Round list) =
        let generation = generate dropped
        let targets = Glue.write generated generation

        let step =
            each
                settings
                "build"
                [
                    "--no-restore"
                    yield!
                        Msbuild.propertyArguments (("CustomAfterMicrosoftCommonTargets", targets) :: warningsNotErrors)
                ]

        if succeeded step then
            {
                Rounds = List.rev rounds
                Outcome = Built(generation, step)
            }
        else
            let errors = Rollback.parse (output step)
            let mapping = Rollback.map ignoreCase generation errors

            let this =
                {
                    Dropped = dropped
                    Step = step
                    Errors = errors
                    Mapping = mapping
                }

            let fresh = set mapping.Sites - dropped

            if fresh.IsEmpty || rounds.Length >= maxRounds then
                {
                    Rounds = List.rev (this :: rounds)
                    Outcome = Failed mapping
                }
            else
                round (dropped + fresh) (this :: rounds)

    round Set.empty []
