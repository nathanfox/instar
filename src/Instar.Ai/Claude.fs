/// The `claude` CLI as a provider (M4 decision D3), with PoC 4's isolation applied by Instar, which no setting
/// removes: each call runs in an empty folder made for it and deleted after, the prompt goes on stdin, and the flags
/// are fixed: `-p --output-format json --json-schema <schema> --system-prompt <prompt> --tools "" --strict-mcp-config
/// --setting-sources "" --no-session-persistence`, with `--max-budget-usd` as the call's ceiling. Settings choose only
/// the command, the model, the effort and the time limit.
module Instar.Ai.Claude

open System
open System.Globalization
open System.IO
open System.Text.Json
open System.Text.RegularExpressions
open System.Threading
open Instar.Ai.Command
open Instar.Ai.Provider

type Settings =
    {
        /// The CLI: a name looked up on PATH, or a path (`ai.command`; default "claude").
        Command: string
        /// A full model id, not an alias (`ai.model`), so the verdict names one model.
        Model: string
        /// low, medium, high, xhigh or max (`ai.effort`; default medium, as PoC 4).
        Effort: string
        /// How long one attempt may take before its process tree is killed.
        TimeLimit: TimeSpan
    }

/// The settings' defaults, but for the model, which has none until M4's evaluation picks one (D10).
let defaults model =
    {
        Command = "claude"
        Model = model
        Effort = "medium"
        TimeLimit = TimeSpan.FromMinutes 5.0
    }

/// Attempts per request: the first and two more (D3, as PoC 4).
let attempts = 3

let private efforts = [ "low"; "medium"; "high"; "xhigh"; "max" ]

/// A model id as the CLI names models: letters, digits, `.`, `-`, `_`, `:` and a `[...]` suffix, starting with a letter
/// or digit, so it can't be read as a flag.
let private modelId = Regex(@"^[A-Za-z0-9][A-Za-z0-9._:\-]*(\[[A-Za-z0-9]+\])?$")

/// The settings' own problems, before anything runs: a model or effort the CLI could read as something else.
let validate (settings: Settings) : Result<Settings, string> =
    if String.IsNullOrWhiteSpace settings.Command then
        Error "ai.command is empty: name the claude CLI, or leave it out for `claude` on PATH"
    elif not (modelId.IsMatch settings.Model) then
        Error $"ai.model \"{settings.Model}\" isn't a model id (such as claude-sonnet-5-5)"
    elif not (List.contains settings.Effort efforts) then
        Error $"""ai.effort "{settings.Effort}" isn't one of {String.Join(", ", efforts)}"""
    elif settings.TimeLimit <= TimeSpan.Zero || settings.TimeLimit > Command.maxTimeLimit then
        Error $"the time limit for a call must be more than zero and at most {Command.maxTimeLimit}"
    else
        Ok settings

// ---------------------------------------------------------------- finding the command

/// Finds the command: a name is looked up in the PATH given, a path (one with a folder in it) is taken relative to the
/// current folder. On Unix the file must be executable. On Windows only a program (`.exe`, `.com`) is run: a batch
/// file such as npm's `claude.cmd` would pass the system prompt and the schema through cmd.exe, which can't carry
/// their quotes and line breaks safely.
let resolve (isWindows: bool) (pathVariable: string) (command: string) : Result<string, string> =
    let runnable (file: string) =
        File.Exists file
        && (isWindows
            || (File.GetUnixFileMode file
                &&& (UnixFileMode.UserExecute
                     ||| UnixFileMode.GroupExecute
                     ||| UnixFileMode.OtherExecute))
               <> UnixFileMode.None)

    let programs = [ ".exe"; ".com" ]
    let batches = [ ".cmd"; ".bat" ]

    let extension (file: string) =
        Path.GetExtension(file).ToLowerInvariant()

    /// The files a name may be in a folder, as Windows' PATHEXT would find them (programs only).
    let candidates (folder: string) =
        let file = Path.Combine(folder, command)

        if not isWindows then
            [ file ]
        elif List.contains (extension command) programs then
            [ file ]
        else
            programs |> List.map (fun e -> file + e)

    let batchIn (folder: string) =
        let file = Path.Combine(folder, command)

        if List.contains (extension command) batches then
            Some file |> Option.filter File.Exists
        else
            batches |> List.map (fun e -> file + e) |> List.tryFind File.Exists

    let refuseBatch (file: string) =
        Error
            $"{file} is a batch file, which can't be passed Instar's prompt safely: set ai.command to the claude program (claude.exe, the native install)"

    let hasFolder =
        command.Contains '/'
        || (isWindows && command.Contains '\\')
        || Path.IsPathRooted command

    if hasFolder then
        let file = Path.GetFullPath command

        if isWindows && List.contains (extension file) batches then
            refuseBatch file
        elif isWindows && not (List.contains (extension file) programs) then
            Error $"{file} isn't a program (.exe): set ai.command to the claude program"
        elif runnable file then
            Ok file
        elif File.Exists file then
            Error $"{file} (ai.command) can't be run: it isn't executable"
        else
            Error $"{file} (ai.command) doesn't exist"
    else
        let folders =
            pathVariable.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            |> List.ofArray

        match folders |> List.collect candidates |> List.tryFind runnable with
        | Some file -> Ok(Path.GetFullPath file)
        | None ->
            match (if isWindows then List.tryPick batchIn folders else None) with
            | Some batch -> refuseBatch batch
            | None ->
                Error
                    $"`{command}` isn't on PATH: install the claude CLI, or set ai.command in instar.json to where it is"

/// What the provider needs from the machine: running a command and finding one. Tests replace either.
type Machine =
    {
        Run: Runner
        /// The command's full path, or why it can't be found (`resolve` with this machine's PATH).
        Find: string -> Result<string, string>
    }

/// This machine: real processes, the command found on the current PATH.
let machine =
    {
        Run = Command.run
        Find =
            fun command ->
                resolve
                    (OperatingSystem.IsWindows())
                    (Environment.GetEnvironmentVariable "PATH"
                     |> Option.ofObj
                     |> Option.defaultValue "")
                    command
    }

// ---------------------------------------------------------------- the call

/// The ceiling as the CLI reads it: dollars, invariant culture, at most 6 decimals, rounded down.
let budgetText (usd: decimal) =
    (Math.Floor(usd * 1_000_000m) / 1_000_000m).ToString("0.######", CultureInfo.InvariantCulture)

/// The arguments of one call, in a fixed order, the isolation flags among them: no user setting adds or removes any.
let arguments (settings: Settings) (systemPrompt: string) (maxCostUsd: decimal) =
    [
        "-p"
        "--model"
        settings.Model
        "--effort"
        settings.Effort
        "--output-format"
        "json"
        "--json-schema"
        Verdict.schema
        "--system-prompt"
        systemPrompt
        "--tools"
        ""
        "--strict-mcp-config"
        "--setting-sources"
        ""
        "--no-session-persistence"
        "--max-budget-usd"
        budgetText maxCostUsd
    ]

/// What one attempt gave.
type Attempt =
    | Answered of Verdict.Judgement * ModelUsage list
    | Failed of ErrorKind * string

/// What one attempt spent.
type Spent =
    /// As the CLI reported it.
    | Reported of decimal
    /// The CLI ended without its JSON. In JSON mode it reports every session it ran, errors included, so none ran:
    /// nothing spent (a flag it doesn't know, a start-up failure).
    | NoSession
    /// Killed while it ran: it may have spent up to its ceiling, which the CLI itself enforces.
    | Unknown

/// At most this much of the CLI's text goes into an error.
let private shown (text: string) =
    let t = text.Trim()

    if t.Length > 500 then t.Substring(0, 500) + "..." else t

let private property (name: string) (element: JsonElement) =
    match element.ValueKind with
    | JsonValueKind.Object ->
        match element.TryGetProperty name with
        | true, v -> Some v
        | _ -> None
    | _ -> None

let private number (element: JsonElement option) =
    match element with
    | Some v when v.ValueKind = JsonValueKind.Number ->
        match v.TryGetDecimal() with
        | true, d -> Some d
        | _ -> None
    | _ -> None

let private count (name: string) (element: JsonElement) =
    match property name element with
    | Some v when v.ValueKind = JsonValueKind.Number ->
        match v.TryGetInt64() with
        | true, n -> n
        | _ -> 0L
    | _ -> 0L

let private usages (result: JsonElement) =
    match property "modelUsage" result with
    | Some m when m.ValueKind = JsonValueKind.Object ->
        [
            for p in m.EnumerateObject() ->
                {
                    Model = p.Name
                    InputTokens = count "inputTokens" p.Value
                    OutputTokens = count "outputTokens" p.Value
                    CacheReadInputTokens = count "cacheReadInputTokens" p.Value
                    CacheCreationInputTokens = count "cacheCreationInputTokens" p.Value
                    CostUsd = number (property "costUSD" p.Value) |> Option.defaultValue 0m
                }
        ]
    | _ -> []

/// The model a usage is of, named as asked for or with a snapshot's date (`-20261101`) and a context window
/// (`[1m]`) after it.
let private isModel (model: string) (usage: ModelUsage) =
    let root = Regex.Replace(model, @"\[[A-Za-z0-9]+\]$", "")

    Regex.IsMatch(usage.Model, "^" + Regex.Escape root + @"(-\d{8})?(\[[A-Za-z0-9]+\])?$")

/// The model asked for wrote the answer: it has output, and no other model listed has more. The CLI uses a small
/// model for its own work beside the one asked for, with little output; a model that took over (a fallback, a plan
/// limit) would have the most, and its verdict must not be taken for the one asked for.
let private answeredBy (model: string) (models: ModelUsage list) =
    let asked, others = models |> List.partition (isModel model)

    let most (us: ModelUsage list) =
        us |> List.sumBy (fun u -> u.OutputTokens)

    most asked > 0L && others |> List.forall (fun u -> u.OutputTokens <= most asked)

/// Reads one finished call: its outcome and what it spent (`total_cost_usd`, else the sum of its models'). The CLI
/// writes one JSON object, success or error: `is_error`, a `subtype` (`error_max_budget_usd` when the ceiling stopped
/// it), `result` (its text, or the error), `structured_output` (the schema's answer), `total_cost_usd` and
/// `modelUsage`.
let interpret (model: string) (finished: Finished) : Attempt * Spent =
    let stderr = shown finished.StandardError

    let withError (message: string) =
        if stderr = "" then message else $"{message}: {stderr}"

    if finished.TimedOut then
        Failed(CallFailed, "the call took longer than its time limit and was stopped"), Unknown
    else
        let parsed =
            try
                use document = JsonDocument.Parse finished.StandardOutput

                if document.RootElement.ValueKind = JsonValueKind.Object then
                    Some(document.RootElement.Clone())
                else
                    None
            with :? JsonException ->
                None

        match parsed with
        | None when finished.ExitCode <> 0 ->
            Failed(CallFailed, withError $"the CLI exited with code {finished.ExitCode}"), NoSession
        | None ->
            let output =
                match shown finished.StandardOutput with
                | "" -> "(none)"
                | text -> text

            Failed(BadOutput, $"the CLI's output isn't a JSON object: {output}"), NoSession
        | Some result ->
            let models = usages result

            let cost =
                match number (property "total_cost_usd" result) with
                | Some c -> Some c
                | None when not models.IsEmpty -> Some(models |> List.sumBy (fun u -> u.CostUsd))
                | None -> None

            let costText =
                cost
                |> Option.map (fun c -> $"${c.ToString CultureInfo.InvariantCulture} spent")
                |> Option.defaultValue "its cost not reported"

            let subtype =
                match property "subtype" result with
                | Some s when s.ValueKind = JsonValueKind.String -> s.GetString()
                | _ -> ""

            let isError =
                match property "is_error" result with
                | Some v when v.ValueKind = JsonValueKind.True -> true
                | _ -> false

            let text =
                match property "result" result with
                | Some s when s.ValueKind = JsonValueKind.String -> shown (s.GetString())
                | _ -> ""

            let described = [ subtype; text ] |> List.filter ((<>) "") |> String.concat ": "

            let outcome =
                if subtype = "error_max_budget_usd" then
                    Failed(OverBudget, $"the call reached its cost ceiling ({costText})")
                elif isError || finished.ExitCode <> 0 then
                    Failed(
                        CallFailed,
                        withError
                            $"""the CLI reported an error (exit code {finished.ExitCode}){(if described = "" then "" else ": " + described)}"""
                    )
                else
                    match property "structured_output" result with
                    | None -> Failed(BadOutput, "the CLI's output has no structured_output")
                    | Some answer ->
                        match Verdict.parse answer with
                        | Error e -> Failed(BadOutput, $"the structured output isn't the schema's: {e}")
                        | Ok _ when models.IsEmpty -> Failed(BadOutput, "the CLI's output names no model (modelUsage)")
                        | Ok _ when not (answeredBy model models) ->
                            let names = models |> List.map (fun u -> u.Model)

                            Failed(
                                WrongModel,
                                $"""the CLI reports {String.Join(", ", names)}, not {model}, the model asked for"""
                            )
                        | Ok judgement -> Answered(judgement, models)

            // A session that ran but didn't say what it cost may have spent its ceiling.
            outcome, (cost |> Option.map Reported |> Option.defaultValue Unknown)

/// Runs `work` in an empty folder made for it, private to the user (mode 700 on Unix), and deletes the folder after,
/// whatever happens. A folder that can't be deleted (a process the call left still holding it) is left behind, as
/// failing the verdict for it would gain nothing.
let private inEmptyFolder (work: string -> 'a) =
    let folder = Directory.CreateTempSubdirectory("instar-judge-").FullName

    try
        work folder
    finally
        try
            Directory.Delete(folder, true)
        with _ ->
            ()

/// The judge, on the machine given: each attempt in a new empty folder, at most `attempts` of them, each with what is
/// left of the request's ceiling as its `--max-budget-usd`. An attempt killed while it ran reported no cost: its
/// ceiling counts as spent (in `UnreportedUpToUsd`), so the request's ceiling holds, and with nothing left it isn't
/// tried again.
let judgeWith (machine: Machine) (settings: Settings) (request: Request) (stop: CancellationToken) =
    let watch = Diagnostics.Stopwatch.StartNew()

    let failure kind errors spent unreported =
        Error
            {
                Kind = kind
                Errors = List.rev errors
                CostUsd = spent
                UnreportedUpToUsd = unreported
                Duration = watch.Elapsed
            }

    // The CLI reads the ceiling at 6 decimals: one that rounds to nothing is no ceiling to send.
    let nothingIn (usd: decimal) = Math.Floor(usd * 1_000_000m) <= 0m

    let rec attempt n (errors: string list) (spent: decimal) (unreported: decimal) =
        stop.ThrowIfCancellationRequested()
        let left = request.MaxCostUsd - spent - unreported

        if nothingIn left then
            let message =
                $"there is no cost ceiling to spend (${budgetText request.MaxCostUsd})"

            failure OverBudget (message :: errors) spent unreported
        else
            match machine.Find settings.Command with
            | Error e -> failure NotStarted (e :: errors) spent unreported
            | Ok program ->
                let outcome =
                    try
                        inEmptyFolder (fun folder ->
                            match
                                machine.Run
                                    program
                                    (arguments settings request.SystemPrompt left)
                                    folder
                                    request.Prompt
                                    settings.TimeLimit
                                    stop
                            with
                            | Error e -> Failed(NotStarted, e), NoSession
                            | Ok finished -> interpret settings.Model finished)
                    with
                    | :? OperationCanceledException -> reraise ()
                    // Whatever else went wrong, the runner has killed the command: what it spent isn't known.
                    | e -> Failed(CallFailed, $"the call failed: {e.Message}"), Unknown

                let spent, unreported =
                    match snd outcome with
                    | Reported cost -> spent + cost, unreported
                    | NoSession -> spent, unreported
                    | Unknown -> spent, unreported + left

                match fst outcome with
                | Answered(judgement, models) ->
                    Ok
                        {
                            Judgement = judgement
                            Models = models
                            CostUsd = spent
                            Attempts = n
                            Duration = watch.Elapsed
                        }
                | Failed(kind, message) ->
                    let retried = ErrorKind.isRetried kind && n < attempts

                    if retried && not (nothingIn (request.MaxCostUsd - spent - unreported)) then
                        attempt (n + 1) (message :: errors) spent unreported
                    elif retried then
                        let why =
                            if unreported > 0m then
                                $"killed while it ran, it may have spent the rest of the ceiling of ${budgetText request.MaxCostUsd}"
                            else
                                $"nothing is left of the ceiling of ${budgetText request.MaxCostUsd}"

                        failure kind ($"{message} (not tried again: {why})" :: errors) spent unreported
                    else
                        failure kind (message :: errors) spent unreported

    match validate settings with
    | Error e -> failure NotStarted [ e ] 0m 0m
    | Ok _ -> attempt 1 [] 0m 0m

/// How long `--version` may take.
let private versionLimit = TimeSpan.FromSeconds 30.0

/// `claude --version`, on the machine given, in an empty folder: the command found, its version, or why not.
let checkWith (machine: Machine) (settings: Settings) : Result<Available, string> =
    match validate settings |> Result.bind (fun s -> machine.Find s.Command) with
    | Error e -> Error e
    | Ok program ->
        let finished =
            try
                inEmptyFolder (fun folder ->
                    machine.Run program [ "--version" ] folder "" versionLimit CancellationToken.None)
            with e ->
                Error $"`{program} --version` failed: {e.Message}"

        match finished with
        | Error e -> Error $"{e} (ai.command)"
        | Ok f when f.TimedOut -> Error $"`{program} --version` didn't answer within {versionLimit.TotalSeconds} s"
        | Ok f when f.ExitCode <> 0 || String.IsNullOrWhiteSpace f.StandardOutput ->
            let said =
                [ shown f.StandardOutput; shown f.StandardError ]
                |> List.filter ((<>) "")
                |> String.concat "\n"

            Error $"""`{program} --version` failed (exit code {f.ExitCode}){(if said = "" then "" else ": " + said)}"""
        | Ok f ->
            Ok
                {
                    Command = program
                    Version = shown f.StandardOutput
                }

/// The provider, on the machine given (tests pass one that records calls).
let providerWith (machine: Machine) (settings: Settings) : Provider =
    {
        Name = "claude"
        Description =
            $"the claude CLI (`{settings.Command}`), model {settings.Model} at {settings.Effort} effort, each call in an empty folder made for it, with no tools, MCP servers, settings files or saved session, the prompt on stdin"
        Locate = fun () -> validate settings |> Result.bind (fun s -> machine.Find s.Command)
        Check = fun () -> checkWith machine settings
        CommandLine =
            fun request ->
                let program = machine.Find settings.Command |> Result.defaultValue settings.Command

                program :: arguments settings request.SystemPrompt request.MaxCostUsd
        Judge = judgeWith machine settings
    }

/// The `claude` CLI as a provider, running real processes.
let provider (settings: Settings) = providerWith machine settings
