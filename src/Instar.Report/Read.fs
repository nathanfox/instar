/// Reads mutation-testing reports, Instar's and Stryker.NET's, of schema major versions 1 and 2 ("1.3" included),
/// for ranking their survivors (M4 decisions D8 and D9). Every optional field may be absent. Fields the reader doesn't
/// use are ignored, since nothing reads a report to rewrite it. Another schema version is refused, naming the report.
module Instar.Report.Read

open System
open System.IO
open System.Text.Json
open Instar.Report.Model

/// A test, as `testFiles` lists it.
type InputTest =
    {
        Id: string
        Name: string
        /// Where it is in its test file (Stryker.NET); the end may be absent.
        Start: Position option
        End: Position option
    }

/// Tests grouped by test file (Stryker.NET) or by test project (Instar).
type InputTestFile =
    {
        /// The test file's source (Stryker.NET 4.0 and later); Instar's groups have none.
        Source: string option
        Tests: InputTest list
    }

type InputMutant =
    {
        Id: string
        MutatorName: string
        Replacement: string option
        /// Stryker.NET's description of the mutation.
        Description: string option
        Location: Location
        Status: MutantStatus
        StatusReason: string option
        Static: bool option
        /// Ids of the tests that reach it; None when the report doesn't say.
        CoveredBy: string list option
        KilledBy: string list option
        /// Instar's `instar.binding`: the function, value or member it's in.
        Binding: string option
    }

type InputFile =
    {
        Language: string
        Source: string
        Mutants: InputMutant list
    }

type InputReport =
    {
        /// The report's path, as given: errors and the ranking's output name it.
        Path: string
        SchemaVersion: string
        ProjectRoot: string option
        /// By path as the report gives it (Stryker.NET: absolute; Instar: relative to its root), `\` read as `/`.
        Files: Map<string, InputFile>
        TestFiles: Map<string, InputTestFile>
    }

type ReadError =
    /// The file is missing, or isn't JSON.
    | CannotRead of path: string * reason: string
    /// A schema version other than 1 or 2, or none.
    | UnknownSchema of path: string * version: string option
    /// A field the schema requires is missing or of the wrong kind.
    | Invalid of path: string * reason: string

module ReadError =
    let message =
        function
        | CannotRead(path, reason) -> $"{path}: cannot read the report: {reason}"
        | UnknownSchema(path, Some version) ->
            $"{path}: schema version \"{version}\" isn't supported: Instar reads mutation-testing reports of schema version 1 or 2"
        | UnknownSchema(path, None) ->
            $"{path}: no schemaVersion: Instar reads mutation-testing reports of schema version 1 or 2"
        | Invalid(path, reason) -> $"{path}: not a valid mutation-testing report: {reason}"

/// Schema major versions 1 and 2: "1", "1.3", "2", "2.1"...
let isSupported (version: string) =
    match version.Split('.') with
    | parts when parts.Length > 0 && (parts[0] = "1" || parts[0] = "2") ->
        parts |> Array.forall (fun p -> p <> "" && p |> Seq.forall Char.IsDigit)
    | _ -> false

/// What makes a report invalid, raised inside the reader and turned into `Invalid`.
exception private Bad of string

/// A property of an object; None when absent or null, or when `e` isn't an object (then `required` says it's missing).
let private property (e: JsonElement) (name: string) =
    if e.ValueKind <> JsonValueKind.Object then
        None
    else
        match e.TryGetProperty name with
        | true, v when v.ValueKind <> JsonValueKind.Null -> Some v
        | _ -> None

let private required (e: JsonElement) (name: string) (where: string) =
    match property e name with
    | Some v -> v
    | None -> raise (Bad $"{where} has no {name}")

let private text (e: JsonElement) (where: string) =
    match e.ValueKind with
    | JsonValueKind.String -> e.GetString()
    // Ids are strings in the schema; a number is read as one.
    | JsonValueKind.Number -> e.GetRawText()
    | _ -> raise (Bad $"{where} isn't a string")

let private optionalText (e: JsonElement) (name: string) (where: string) =
    property e name |> Option.map (fun v -> text v $"{where}'s {name}")

let private texts (e: JsonElement) (name: string) (where: string) =
    property e name
    |> Option.map (fun v ->
        if v.ValueKind <> JsonValueKind.Array then
            raise (Bad $"{where}'s {name} isn't a list")

        [ for t in v.EnumerateArray() -> text t $"{where}'s {name}" ])

let private position (e: JsonElement) (where: string) =
    let number name =
        match property e name with
        | Some v when v.ValueKind = JsonValueKind.Number ->
            match v.TryGetInt32() with
            | true, n -> n
            | _ -> raise (Bad $"{where}'s {name} isn't a whole number")
        | _ -> raise (Bad $"{where} has no {name}")

    {
        Line = number "line"
        Column = number "column"
    }

let private statuses =
    [
        Killed
        Survived
        NoCoverage
        CompileError
        RuntimeError
        Timeout
        Ignored
        Pending
    ]
    |> List.map (fun s -> MutantStatus.name s, s)
    |> Map.ofList

let private mutant (m: JsonElement) (where: string) =
    let id = text (required m "id" where) $"{where}'s id"
    let where = $"{where}, mutant {id}"
    let location = required m "location" where

    let status =
        let name = text (required m "status" where) $"{where}'s status"

        match statuses.TryFind name with
        | Some s -> s
        | None -> raise (Bad $"{where} has the unknown status \"{name}\"")

    {
        Id = id
        MutatorName = text (required m "mutatorName" where) $"{where}'s mutatorName"
        Replacement = optionalText m "replacement" where
        Description = optionalText m "description" where
        Location =
            {
                Start = position (required location "start" $"{where}'s location") $"{where}'s location start"
                End = position (required location "end" $"{where}'s location") $"{where}'s location end"
            }
        Status = status
        StatusReason = optionalText m "statusReason" where
        Static =
            property m "static"
            |> Option.map (fun v ->
                match v.ValueKind with
                | JsonValueKind.True -> true
                | JsonValueKind.False -> false
                | _ -> raise (Bad $"{where}'s static isn't true or false"))
        CoveredBy = texts m "coveredBy" where
        KilledBy = texts m "killedBy" where
        Binding = property m "instar" |> Option.bind (fun own -> optionalText own "binding" where)
    }

let private objectEntries (e: JsonElement) (where: string) =
    if e.ValueKind <> JsonValueKind.Object then
        raise (Bad $"{where} isn't an object")

    e.EnumerateObject() |> Seq.toList

let private fileOf (name: string) (f: JsonElement) =
    let where = $"file {name}"
    let mutants = required f "mutants" where

    if mutants.ValueKind <> JsonValueKind.Array then
        raise (Bad $"{where}'s mutants isn't a list")

    {
        Language = text (required f "language" where) $"{where}'s language"
        Source = text (required f "source" where) $"{where}'s source"
        Mutants = [ for m in mutants.EnumerateArray() -> mutant m where ]
    }

let private testFileOf (name: string) (f: JsonElement) =
    let where = $"test file {name}"
    let tests = required f "tests" where

    if tests.ValueKind <> JsonValueKind.Array then
        raise (Bad $"{where}'s tests isn't a list")

    {
        Source = optionalText f "source" where
        Tests =
            [
                for t in tests.EnumerateArray() ->
                    let id = text (required t "id" where) $"{where}'s test id"
                    let at = property t "location"

                    {
                        Id = id
                        Name = text (required t "name" $"{where}, test {id}") $"{where}, test {id}'s name"
                        Start =
                            at
                            |> Option.bind (fun l -> property l "start")
                            |> Option.map (fun p -> position p where)
                        End =
                            at
                            |> Option.bind (fun l -> property l "end")
                            |> Option.map (fun p -> position p where)
                    }
            ]
    }

let private normalize (path: string) = path.Replace('\\', '/')

/// Reads a report from its text; `path` names it in errors.
let parse (path: string) (json: string) : Result<InputReport, ReadError> =
    try
        use doc = JsonDocument.Parse json
        let r = doc.RootElement

        if r.ValueKind <> JsonValueKind.Object then
            Error(CannotRead(path, "the JSON isn't an object"))
        else
            let version =
                property r "schemaVersion"
                |> Option.map (fun v ->
                    match v.ValueKind with
                    | JsonValueKind.String -> v.GetString()
                    | _ -> v.GetRawText())

            match version with
            | Some v when isSupported v ->
                try
                    Ok
                        {
                            Path = path
                            SchemaVersion = v
                            ProjectRoot = optionalText r "projectRoot" "the report"
                            Files =
                                objectEntries (required r "files" "the report") "files"
                                |> List.map (fun f -> normalize f.Name, fileOf f.Name f.Value)
                                |> Map.ofList
                            TestFiles =
                                match property r "testFiles" with
                                | Some tf ->
                                    objectEntries tf "testFiles"
                                    |> List.map (fun f -> normalize f.Name, testFileOf f.Name f.Value)
                                    |> Map.ofList
                                | None -> Map.empty
                        }
                with
                | Bad reason -> Error(Invalid(path, reason))
                // A value of a kind the checks above don't foresee.
                | :? InvalidOperationException as e -> Error(Invalid(path, e.Message))
            | other -> Error(UnknownSchema(path, other))
    with :? JsonException as e ->
        Error(CannotRead(path, $"invalid JSON: {e.Message}"))

/// Reads a report file.
let readFile (path: string) : Result<InputReport, ReadError> =
    let json =
        try
            Ok(File.ReadAllText path)
        with
        | :? IOException as e -> Error(CannotRead(path, e.Message))
        | :? UnauthorizedAccessException as e -> Error(CannotRead(path, e.Message))

    json |> Result.bind (parse path)
