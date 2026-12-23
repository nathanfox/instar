/// The `claude` CLI as a provider (M4 decision D3), with PoC 4's isolation applied by Instar, which no setting
/// removes: each call runs in an empty folder made for it and deleted after, the prompt goes on stdin, and the flags
/// are fixed: `-p --output-format stream-json --verbose --json-schema <schema> --system-prompt <prompt> --tools ""
/// --strict-mcp-config --setting-sources "" --no-session-persistence`, with `--max-budget-usd` as the call's ceiling.
/// Settings choose only the command, the model, the effort and the time limit. The stream, not `json`'s single result,
/// because only the stream says which model wrote the answer (M4, after T5's smoke calls).
module Instar.Ai.Claude

open System
open System.Globalization
open System.IO
open System.Text.Json
open System.Text.Json.Nodes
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
        "stream-json"
        // With -p, stream-json needs it.
        "--verbose"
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
    /// The judgement, the model that gave it, and every model's usage.
    | Answered of Verdict.Judgement * string * ModelUsage list
    | Failed of ErrorKind * string

/// What one attempt spent.
type Spent =
    /// As the CLI reported it.
    | Reported of decimal
    /// The CLI ended without its result and without a word from a model: no session ran, so nothing was spent (a flag
    /// it doesn't know, a start-up failure). It reports every session it ran, errors included.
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

/// A model id as the CLI names it: as asked for, or with a snapshot's date (`-20261101`) and a context window
/// (`[1m]`) after it.
let private isModel (asked: string) (reported: string) =
    let root = Regex.Replace(asked, @"\[[A-Za-z0-9]+\]$", "")

    Regex.IsMatch(reported, "^" + Regex.Escape root + @"(-\d{8})?(\[[A-Za-z0-9]+\])?$")

/// The output's lines, without empty ones.
let private linesOf (output: string) =
    output.Split('\n')
    |> Array.map (fun l -> l.Trim())
    |> Array.filter ((<>) "")
    |> List.ofArray

/// A line as a JSON object, if it is one.
let private objectOf (line: string) =
    try
        use document = JsonDocument.Parse line

        if document.RootElement.ValueKind = JsonValueKind.Object then
            Some(document.RootElement.Clone())
        else
            None
    with :? JsonException ->
        None

/// The stream's lines that are JSON objects, and whether every line is one. A line cut short (the CLI killed while it
/// wrote) leaves the lines before it readable.
let private streamOf (output: string) =
    let lines = linesOf output
    let parsed = lines |> List.map objectOf
    parsed |> List.choose id, not lines.IsEmpty && parsed |> List.forall Option.isSome

let private text (name: string) (element: JsonElement) =
    match property name element with
    | Some s when s.ValueKind = JsonValueKind.String -> s.GetString()
    | _ -> ""

/// A message of the conversation itself, not of a tool's own agent (none runs here, but such messages would name a
/// parent).
let private ofConversation (line: JsonElement) =
    match property "parent_tool_use_id" line with
    | Some p when p.ValueKind <> JsonValueKind.Null -> false
    | _ -> true

/// The model the API names for the message that gave the answer: the conversation's last assistant message calling
/// the CLI's `StructuredOutput` tool, whose input is the answer. The CLI's own work with other models (a small model
/// for its housekeeping) isn't in the conversation; it shows only in `modelUsage`.
let private answeringModel (lines: JsonElement list) =
    lines
    |> List.filter (fun l -> text "type" l = "assistant" && ofConversation l)
    |> List.choose (fun l ->
        match property "message" l with
        | Some message ->
            let callsStructuredOutput =
                match property "content" message with
                | Some content when content.ValueKind = JsonValueKind.Array ->
                    content.EnumerateArray()
                    |> Seq.exists (fun c -> text "type" c = "tool_use" && text "name" c = "StructuredOutput")
                | _ -> false

            if callsStructuredOutput then
                Some(text "model" message)
            else
                None
        | None -> None)
    |> List.tryLast

/// Reads one finished call: its outcome and what it spent (`total_cost_usd`, else the sum of its models'). The CLI
/// writes a stream of JSON objects, one a line: the session's start, each message, and last the result, success or
/// error, as `--output-format json` would write it alone: `is_error`, a `subtype` (`error_max_budget_usd` when the
/// ceiling stopped it), `result` (its text, or the error), `structured_output` (the schema's answer), `total_cost_usd`
/// and `modelUsage`. The answer counts as the model's asked for only if the message that gave it names that model.
let interpret (model: string) (finished: Finished) : Attempt * Spent =
    let stderr = shown finished.StandardError

    let withError (message: string) =
        if stderr = "" then message else $"{message}: {stderr}"

    /// The stream read as it stands; `exitCode` is the process's, or 0 for one killed at its time limit, whose own
    /// code says nothing about a result it had already written.
    let read (exitCode: int) =
        let stream, whole = streamOf finished.StandardOutput

        let resultLine =
            stream |> List.filter (fun l -> text "type" l = "result") |> List.tryLast

        // Anything after the session's start (thinking, the plan's limits, a message) means the API was asked, so a
        // session ran and may have spent something the CLI didn't report. Only the start alone means none did.
        let sessionRan =
            stream
            |> List.exists (fun l -> not (text "type" l = "system" && text "subtype" l = "init"))

        let ranUnreported = if sessionRan then Unknown else NoSession

        match resultLine with
        | None when exitCode <> 0 ->
            Failed(CallFailed, withError $"the CLI exited with code {exitCode} without its result"), ranUnreported
        | None ->
            let output =
                match shown finished.StandardOutput with
                | "" -> "(none)"
                | text -> text

            let what =
                if whole then
                    "the CLI's stream has no result"
                else
                    "the CLI's output isn't a stream of JSON objects"

            Failed(BadOutput, $"{what}: {output}"), ranUnreported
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

            let subtype = text "subtype" result

            let isError =
                match property "is_error" result with
                | Some v when v.ValueKind = JsonValueKind.True -> true
                | _ -> false

            let described =
                [ subtype; shown (text "result" result) ]
                |> List.filter ((<>) "")
                |> String.concat ": "

            let outcome =
                if subtype = "error_max_budget_usd" then
                    Failed(OverBudget, $"the call reached its cost ceiling ({costText})")
                elif isError || exitCode <> 0 then
                    Failed(
                        CallFailed,
                        withError
                            $"""the CLI reported an error (exit code {exitCode}){(if described = "" then "" else ": " + described)}"""
                    )
                else
                    match property "structured_output" result with
                    | None -> Failed(BadOutput, "the CLI's result has no structured_output")
                    | Some answer ->
                        match Verdict.parse answer, answeringModel stream with
                        | Error e, _ -> Failed(BadOutput, $"the structured output isn't the schema's: {e}")
                        | Ok _, _ when models.IsEmpty ->
                            Failed(BadOutput, "the CLI's result names no model (modelUsage)")
                        | Ok _, None ->
                            Failed(BadOutput, "the CLI's stream has no message giving the answer (StructuredOutput)")
                        | Ok _, Some answeredBy when not (isModel model answeredBy) ->
                            let named = if answeredBy = "" then "no model" else answeredBy

                            Failed(WrongModel, $"the answer came from {named}, not {model}, the model asked for")
                        | Ok judgement, Some answeredBy -> Answered(judgement, answeredBy, models)

            // A session that ran but didn't say what it cost may have spent its ceiling.
            outcome, (cost |> Option.map Reported |> Option.defaultValue Unknown)

    if finished.TimedOut then
        // Killed at its time limit: an answer the CLI had written whole before it hung (on shutdown, say) is a verdict
        // at its reported cost. Anything less is a failed call of unknown cost, not tried again (D3).
        match read 0 with
        | Answered _ as answered, Reported cost -> answered, Reported cost
        | _ -> Failed(CallFailed, "the call took longer than its time limit and was stopped"), Unknown
    else
        read finished.ExitCode

/// The fields of each kind of line an attempt's kept output has: the conversation and the result, as Instar reads
/// them.
let private keptFields =
    let messageFields = [ "model"; "role"; "content"; "stop_reason"; "usage" ]

    Map.ofList
        [
            "assistant", ([ "type"; "message"; "parent_tool_use_id" ], messageFields)
            "user", ([ "type"; "message"; "parent_tool_use_id" ], messageFields)
            "result",
            ([
                "type"
                "subtype"
                "is_error"
                "result"
                "structured_output"
                "total_cost_usd"
                "modelUsage"
                "usage"
                "num_turns"
                "duration_ms"
                "duration_api_ms"
                "stop_reason"
                "terminal_reason"
                "api_error_status"
             ],
             [])
        ]

/// An attempt's output as a ranking keeps it, so a refused answer can be read: the conversation's messages and the
/// result, each with only the fields Instar reads. The CLI's lines about the session and the plan (its folders,
/// plugins, usage limits) and the result's other fields (the credential's expiry, the plan's state) say nothing about
/// the answer and more than the user may mean to share. A line that isn't JSON is kept, unless it starts as an object
/// and was cut short, which could be any line.
let withoutSession (output: string) =
    let only (fields: string list) (o: JsonObject) =
        let kept = JsonObject()

        for f in fields do
            if o.ContainsKey f then
                kept[f] <-
                    match o[f] with
                    | null -> null
                    | v -> v.DeepClone()

        kept

    linesOf output
    |> List.choose (fun line ->
        match objectOf line with
        | Some l ->
            keptFields
            |> Map.tryFind (text "type" l)
            |> Option.map (fun (fields, messageFields) ->
                let o = JsonNode.Parse(l.GetRawText()).AsObject()
                let kept = only fields o

                match kept["message"] with
                | :? JsonObject as m -> kept["message"] <- only messageFields m
                | _ -> ()

                kept.ToJsonString())
        | None when line.StartsWith "{" -> Some "(a line cut short, left out)"
        | None -> Some line)
    |> String.concat "\n"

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

    let failure kind errors spent unreported (output: string option) =
        Error
            {
                Kind = kind
                Errors = List.rev errors
                CostUsd = spent
                UnreportedUpToUsd = unreported
                Duration = watch.Elapsed
                Output = output
            }

    // The CLI reads the ceiling at 6 decimals: one that rounds to nothing is no ceiling to send.
    let nothingIn (usd: decimal) = Math.Floor(usd * 1_000_000m) <= 0m

    let rec attempt n (errors: string list) (spent: decimal) (unreported: decimal) =
        stop.ThrowIfCancellationRequested()
        let left = request.MaxCostUsd - spent - unreported

        if nothingIn left then
            let message =
                $"there is no cost ceiling to spend (${budgetText request.MaxCostUsd})"

            failure OverBudget (message :: errors) spent unreported None
        else
            match machine.Find settings.Command with
            | Error e -> failure NotStarted (e :: errors) spent unreported None
            | Ok program ->
                let outcome, output =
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
                            | Error e -> (Failed(NotStarted, e), NoSession), None
                            | Ok finished ->
                                let output =
                                    match withoutSession finished.StandardOutput with
                                    | "" -> None
                                    | kept -> Some kept

                                interpret settings.Model finished, output)
                    with
                    | :? OperationCanceledException -> reraise ()
                    // Whatever else went wrong, the runner has killed the command: what it spent isn't known.
                    | e -> (Failed(CallFailed, $"the call failed: {e.Message}"), Unknown), None

                let spent, unreported =
                    match snd outcome with
                    | Reported cost -> spent + cost, unreported
                    | NoSession -> spent, unreported
                    | Unknown -> spent, unreported + left

                match fst outcome with
                | Answered(judgement, answeredBy, models) ->
                    Ok
                        {
                            Judgement = judgement
                            AnsweredBy = answeredBy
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

                        failure kind ($"{message} (not tried again: {why})" :: errors) spent unreported output
                    else
                        failure kind (message :: errors) spent unreported output

    match validate settings with
    | Error e -> failure NotStarted [ e ] 0m 0m None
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
