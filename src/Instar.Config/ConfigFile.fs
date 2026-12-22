/// Reads instar.json into settings that may be partial: anything the file leaves out comes from the defaults or the
/// command line. Every problem is reported with its line and column, not just the first.
module Instar.Config.ConfigFile

open System
open Instar.Config.Json

/// A problem in a configuration file, printed in the `file(line,column): message` form editors can jump to.
type ConfigError =
    {
        File: string
        Line: int
        Column: int
        Message: string
    }

    override this.ToString() =
        $"{this.File}({this.Line},{this.Column}): {this.Message}"

type ThresholdSettings =
    {
        High: int option
        Low: int option
        Break: int option
    }

type TimeoutSettings =
    {
        BaselineSeconds: int option
        ExtraSeconds: int option
    }

/// The `ai` object: the ranking's provider and its limits (M4 decisions D2, D3 and D7). Consent is never among them:
/// it belongs to the person, not to a file in the repository (D2).
type AiFileSettings =
    {
        Command: string option
        Model: string option
        Effort: string option
        MaxCalls: int option
        MaxCostUsd: decimal option
        /// Files whose code is never sent.
        Exclude: string list option
    }

type FileSettings =
    {
        Mutate: string list option
        Exclude: string list option
        Tests: string list option
        TargetFramework: string option
        Configuration: string option
        Since: string option
        Parallel: int option
        SerialTests: string list option
        Mutators: Map<string, bool>
        Thresholds: ThresholdSettings
        Timeouts: TimeoutSettings
        Output: string option
        Ai: AiFileSettings
    }

let noAiSettings =
    {
        Command = None
        Model = None
        Effort = None
        MaxCalls = None
        MaxCostUsd = None
        Exclude = None
    }

let empty =
    {
        Mutate = None
        Exclude = None
        Tests = None
        TargetFramework = None
        Configuration = None
        Since = None
        Parallel = None
        SerialTests = None
        Mutators = Map.empty
        Thresholds =
            {
                High = None
                Low = None
                Break = None
            }
        Timeouts =
            {
                BaselineSeconds = None
                ExtraSeconds = None
            }
        Output = None
        Ai = noAiSettings
    }

/// The efforts the claude CLI takes (`--effort`).
let efforts = [ "low"; "medium"; "high"; "xhigh"; "max" ]

/// Keys that would mean consent, refused in the `ai` object with the reason: a file in the repository can't give it
/// (M4 decision D2).
let private consentKeys =
    set
        [
            "consent"
            "enabled"
            "enable"
            "allow"
            "allowed"
            "agree"
            "agreed"
            "optIn"
        ]

/// Every key the file accepts, with its JSON Schema type. The shipped schema must list exactly these (a test checks).
let keys =
    [
        "$schema", "string"
        "mutate", "array"
        "exclude", "array"
        "tests", "array"
        "targetFramework", "string"
        "configuration", "string"
        "since", "string"
        "parallel", "integer"
        "serialTests", "array"
        "mutators", "object"
        "thresholds", "object"
        "thresholds.high", "integer"
        "thresholds.low", "integer"
        "thresholds.break", "integer"
        "timeouts", "object"
        "timeouts.baselineSeconds", "integer"
        "timeouts.extraSeconds", "integer"
        "output", "string"
        "ai", "object"
        "ai.command", "string"
        "ai.model", "string"
        "ai.effort", "string"
        "ai.maxCalls", "integer"
        "ai.maxCostUsd", "number"
        "ai.exclude", "array"
    ]

/// The number of single-character edits between two strings, to suggest the key a typo meant.
let private distance (a: string) (b: string) =
    let d =
        Array2D.init (a.Length + 1) (b.Length + 1) (fun i j ->
            if i = 0 then j
            elif j = 0 then i
            else 0)

    for i in 1 .. a.Length do
        for j in 1 .. b.Length do
            let cost =
                if Char.ToLowerInvariant a[i - 1] = Char.ToLowerInvariant b[j - 1] then
                    0
                else
                    1

            d[i, j] <- min (min (d[i - 1, j] + 1) (d[i, j - 1] + 1)) (d[i - 1, j - 1] + cost)

    d[a.Length, b.Length]

let private unknown (what: string) (name: string) (known: string list) =
    let suggestion =
        known
        |> List.map (fun k -> k, distance name k)
        |> List.filter (fun (_, d) -> d <= 2)
        |> List.sortBy snd
        |> List.tryHead

    match suggestion with
    | Some(k, _) -> $"unknown {what} \"{name}\". Did you mean \"{k}\"?"
    | None -> $"""unknown {what} "{name}". Known: {String.Join(", ", known)}"""

/// Parses a configuration file's text. `knownMutators` are the mutator names the `mutators` object may switch.
let parse (file: string) (knownMutators: Set<string>) (text: string) : Result<FileSettings, ConfigError list> =
    let errors = ResizeArray<ConfigError>()

    let fail (at: Position) message =
        errors.Add
            {
                File = file
                Line = at.Line
                Column = at.Column
                Message = message
            }

    // `label` is how the message names the value, such as "output" (quoted) or each item of "tests".
    let textAs (label: string) =
        function
        | JString(s, at) when String.IsNullOrWhiteSpace s ->
            fail at $"{label} must not be empty"
            None
        | JString(s, _) -> Some s
        | other ->
            fail (position other) $"{label} must be a string, not {kind other}"
            None

    let text' (key: string) = textAs $"\"{key}\""

    let texts (key: string) =
        function
        | JArray(items, _) -> Some(items |> List.choose (textAs $"each item of \"{key}\""))
        | other ->
            fail (position other) $"\"{key}\" must be an array of strings, not {kind other}"
            None

    let wholeNumber (key: string) (low: int) (high: int) =
        function
        | JNumber(n, _) when n = Math.Floor n && n >= float low && n <= float high -> Some(int n)
        | other ->
            fail (position other) $"\"{key}\" must be a whole number from {low} to {high}"
            None

    // Folds `onMember` over the members of an object value into the settings, or reports that the value isn't an
    // object and leaves them as they are.
    let foldMembers (key: string) (value: JsonValue) (settings: FileSettings) onMember =
        match value with
        | JObject(items, _) -> items |> List.fold onMember settings
        | other ->
            fail (position other) $"\"{key}\" must be an object, not {kind other}"
            settings

    match parse text with
    | Error(message, at) ->
        fail at message
        Error(List.ofSeq errors)
    | Ok(JObject(items, _), duplicates) ->
        for d in duplicates do
            fail d.At $"the key \"{d.Key}\" appears twice"

        let read (settings: FileSettings) (key: string, keyAt: Position, value: JsonValue) =
            match key with
            | "$schema" ->
                text' key value |> ignore
                settings
            | "mutate" ->
                { settings with
                    Mutate = texts key value
                }
            | "exclude" ->
                { settings with
                    Exclude = texts key value
                }
            | "tests" ->
                { settings with
                    Tests = texts key value
                }
            | "since" ->
                { settings with
                    Since = text' key value
                }
            | "parallel" ->
                { settings with
                    Parallel = wholeNumber key 1 1024 value
                }
            | "serialTests" ->
                { settings with
                    SerialTests = texts key value
                }
            | "targetFramework" ->
                { settings with
                    TargetFramework = text' key value
                }
            | "configuration" ->
                { settings with
                    Configuration = text' key value
                }
            | "output" ->
                { settings with
                    Output = text' key value
                }
            | "mutators" ->
                foldMembers key value settings (fun settings (name, nameAt, enabled) ->
                    if not (knownMutators.Contains name) then
                        fail nameAt (unknown "mutator" name (List.ofSeq knownMutators))
                        settings
                    else
                        match enabled with
                        | JBool(on, _) ->
                            { settings with
                                Mutators = settings.Mutators.Add(name, on)
                            }
                        | other ->
                            fail (position other) $"\"mutators.{name}\" must be true or false, not {kind other}"
                            settings)
            | "thresholds" ->
                foldMembers key value settings (fun settings (name, nameAt, v) ->
                    let t = settings.Thresholds
                    let percent = wholeNumber $"thresholds.{name}" 0 100

                    match name with
                    | "high" ->
                        { settings with
                            Thresholds = { t with High = percent v }
                        }
                    | "low" ->
                        { settings with
                            Thresholds = { t with Low = percent v }
                        }
                    | "break" ->
                        { settings with
                            Thresholds = { t with Break = percent v }
                        }
                    | _ ->
                        fail
                            nameAt
                            (unknown
                                "key"
                                $"thresholds.{name}"
                                [ "thresholds.high"; "thresholds.low"; "thresholds.break" ])

                        settings)
            | "timeouts" ->
                foldMembers key value settings (fun settings (name, nameAt, v) ->
                    let t = settings.Timeouts

                    match name with
                    | "baselineSeconds" ->
                        { settings with
                            Timeouts =
                                { t with
                                    BaselineSeconds = wholeNumber "timeouts.baselineSeconds" 1 86400 v
                                }
                        }
                    | "extraSeconds" ->
                        { settings with
                            Timeouts =
                                { t with
                                    ExtraSeconds = wholeNumber "timeouts.extraSeconds" 0 3600 v
                                }
                        }
                    | _ ->
                        fail
                            nameAt
                            (unknown "key" $"timeouts.{name}" [ "timeouts.baselineSeconds"; "timeouts.extraSeconds" ])

                        settings)
            | "ai" ->
                foldMembers key value settings (fun settings (name, nameAt, v) ->
                    let ai = settings.Ai
                    let set ai = { settings with Ai = ai }

                    match name with
                    | "command" ->
                        set
                            { ai with
                                Command = text' "ai.command" v
                            }
                    | "model" -> set { ai with Model = text' "ai.model" v }
                    | "effort" ->
                        match v with
                        | JString(s, _) when List.contains s efforts -> set { ai with Effort = Some s }
                        | JString(s, at) ->
                            fail at $"""ai.effort "{s}" must be one of {String.Join(", ", efforts)}"""
                            settings
                        | other ->
                            fail (position other) $"\"ai.effort\" must be a string, not {kind other}"
                            settings
                    | "maxCalls" ->
                        set
                            { ai with
                                MaxCalls = wholeNumber "ai.maxCalls" 1 100000 v
                            }
                    | "maxCostUsd" ->
                        match v with
                        | JNumber(n, _) when n > 0.0 && n <= 1000.0 -> set { ai with MaxCostUsd = Some(decimal n) }
                        | other ->
                            fail
                                (position other)
                                "\"ai.maxCostUsd\" must be a number of US dollars above 0 and at most 1000"

                            settings
                    | "exclude" ->
                        set
                            { ai with
                                Exclude = texts "ai.exclude" v
                            }
                    | _ when consentKeys.Contains name ->
                        fail
                            nameAt
                            $"\"ai.{name}\" can't be set: consent to send code is given by the person running Instar, on a terminal or with --consent, never by a file in the repository"

                        settings
                    | _ ->
                        fail
                            nameAt
                            (unknown
                                "key"
                                $"ai.{name}"
                                (keys |> List.map fst |> List.filter (fun k -> k.StartsWith "ai.")))

                        settings)
            | _ when consentKeys.Contains key ->
                fail
                    keyAt
                    $"\"{key}\" can't be set: consent to send code is given by the person running Instar, on a terminal or with --consent, never by a file in the repository"

                settings
            | _ ->
                fail keyAt (unknown "key" key (keys |> List.map fst |> List.filter (fun k -> not (k.Contains '.'))))
                settings

        let settings = items |> List.fold read empty

        if errors.Count = 0 then
            Ok settings
        else
            Error(List.ofSeq errors)
    | Ok(other, _) ->
        fail (position other) $"the configuration must be a JSON object, not {kind other}"
        Error(List.ofSeq errors)
