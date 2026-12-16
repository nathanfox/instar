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
    }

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
