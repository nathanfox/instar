/// Asking MSBuild for evaluated properties.
module Instar.Build.Msbuild

open System
open System.IO
open System.Text
open System.Text.Json
open System.Text.RegularExpressions

/// A property value as MSBuild's command line needs it: `;` and `,` would split it into several values, and `%XX`
/// would be unescaped, so those characters are escaped themselves. So is `'`: MSBuild keeps an escaped value escaped
/// inside expressions, and a raw apostrophe in `ArtifactsPath`, and so in `OutDir`, breaks the copy-local step's
/// `@(ReferenceCopyLocalPaths->'$(OutDir)...')` (MSB3094) as soon as a project has a copy-local reference, which the
/// switch is.
let escapeValue (value: string) =
    let sb = StringBuilder()

    for c in value do
        match c with
        | '%'
        | ';'
        | ','
        | '\'' -> sb.Append('%').Append((int c).ToString("X2")) |> ignore
        | c -> sb.Append(c) |> ignore

    sb.ToString()

/// Global properties as `-p:` arguments.
let propertyArguments (properties: (string * string) list) =
    properties |> List.map (fun (k, v) -> $"-p:{k}={escapeValue v}")

/// A part of a response file: a switch, or another response file, whose own parts follow it.
type private ResponsePart =
    | Switch of string
    | Another of file: string

/// The properties that the project's `Directory.Build.rsp` sets, as `-p:` arguments. MSBuild adds the nearest one's
/// switches to its command line by itself, a target or `-restore` too, and then a query isn't only that. An error for
/// what stops MSBuild whatever it's asked: a file that can't be read, or one named there that doesn't exist, or twice.
let internal responseFileProperties (workingDirectory: string) (project: string) : Result<string list, string> =
    let rec nearest (folder: string) =
        let file = Path.Combine(folder, "Directory.Build.rsp")

        if File.Exists file then
            Some file
        else
            match Path.GetDirectoryName folder with
            | null -> None
            | parent -> nearest parent

    let rec parts (parents: string list) (file: string) : ResponsePart list =
        let ofThisFile = Path.GetDirectoryName file + string Path.DirectorySeparatorChar

        File.ReadAllLines file
        |> List.ofArray
        |> List.map _.Trim()
        |> List.filter (fun line -> not (line.StartsWith '#'))
        |> List.map (fun line ->
            Environment.ExpandEnvironmentVariables(line.Replace("%MSBuildThisFileDirectory%", ofThisFile)))
        // Switches are separated by spaces, but for those within quotes.
        |> List.collect (fun line ->
            Regex.Matches(line, "(?:\\\\\"|\"(?:\\\\\"|[^\"])*\"|[^\\s\"])+")
            |> Seq.map _.Value
            |> List.ofSeq)
        // Quotes around a whole switch only hold it together. Those within one stay, as they keep a value's `;` from
        // starting another property.
        |> List.map (fun switch -> Regex.Replace(switch, "^\"([^\"]*)\"$", "$1"))
        // It can name others, whose switches come in its place.
        |> List.collect (fun switch ->
            if switch.StartsWith '@' then
                let other =
                    Path.GetFullPath(switch.Substring(1).Replace("\"", ""), workingDirectory)

                let read = file :: parents

                Another other
                :: (if File.Exists other && not (List.contains other read) then
                        parts read other
                    else
                        [])
            else
                [ Switch switch ])

    let read (file: string) =
        try
            Ok(Another file :: parts [] file)
        with
        | :? IOException
        | :? UnauthorizedAccessException as e ->
            Error $"{file} : error MSB1023: Cannot read the response file. {e.Message}"

    match nearest (Path.GetDirectoryName(Path.GetFullPath project)) with
    | None -> Ok []
    | Some file ->
        read file
        |> Result.bind (fun all ->
            let files =
                all
                |> List.choose (function
                    | Another file -> Some file
                    | Switch _ -> None)

            match
                files |> List.tryFind (File.Exists >> not),
                files |> List.countBy id |> List.tryFind (fun (_, n) -> n > 1)
            with
            | Some missing, _ -> Error $"{file} : error MSB1022: Response file does not exist: {missing}"
            | _, Some(twice, _) -> Error $"{file} : error MSB1013: The response file was specified twice: {twice}"
            | None, None ->
                all
                |> List.choose (function
                    | Switch switch ->
                        let m =
                            Regex.Match(switch, "^(?:--?|/)(?:p|property):(.*)$", RegexOptions.IgnoreCase)

                        if m.Success then Some m.Groups[1].Value else None
                    | Another _ -> None)
                // In `-p:"A=1;B=2"`, `1;B=2` is A's value in a file, but not in an argument.
                |> List.map (fun value -> "-p:" + Regex.Replace(value, "^\"([^\"=]*=)", "$1\""))
                |> Ok)

/// How long a property query may take.
let private queryTimeout = TimeSpan.FromMinutes 5.0

/// What an evaluation query returns: properties by name, and each item type's items, by their metadata (`Identity` and
/// `FullPath` among them).
type Evaluation =
    {
        Properties: Map<string, string>
        Items: Map<string, Map<string, string> list>
    }

/// An item's metadata, if it isn't blank. MSBuild gives its name as the project writes it, in any case.
let metadata (name: string) (item: Map<string, string>) =
    item
    |> Map.tryPick (fun key value ->
        if String.Equals(key, name, StringComparison.OrdinalIgnoreCase) then
            Some value
        else
            None)
    |> Option.filter (String.IsNullOrWhiteSpace >> not)

/// As `query`, with these arguments as well.
let private ask
    (workingDirectory: string)
    (globalProperties: (string * string) list)
    (project: string)
    (properties: string list)
    (items: string list)
    (arguments: string list)
    : Result<Evaluation, string> =
    // Asking for two or more values makes MSBuild answer in JSON, {"Properties": {"A": "...", ...}, "Items": {...}},
    // which can't be confused with any other line it prints.
    let asked = properties @ [ "MSBuildProjectFullPath" ] |> List.distinct

    let run =
        Dotnet.run
            workingDirectory
            queryTimeout
            [
                "msbuild"
                project
                "-nologo"
                yield! arguments
                yield! propertyArguments globalProperties
                for n in asked do
                    $"-getProperty:{n}"
                for n in items do
                    $"-getItem:{n}"
            ]

    let failure () =
        Error $"evaluating {project} failed:\n{String.concat Environment.NewLine run.Output}"

    if not (Dotnet.succeeded run) then
        failure ()
    else
        let text = String.concat "\n" run.StandardOutput
        let start = text.IndexOf '{'
        let finish = text.LastIndexOf '}'

        if start < 0 || finish < start then
            failure ()
        else
            try
                use doc = JsonDocument.Parse(text.Substring(start, finish - start + 1))
                let root = doc.RootElement

                let itemsOf (name: string) =
                    match root.TryGetProperty "Items" with
                    | true, all ->
                        match all.TryGetProperty name with
                        | true, list ->
                            [
                                for item in list.EnumerateArray() ->
                                    item.EnumerateObject()
                                    |> Seq.map (fun p -> p.Name, p.Value.GetString())
                                    |> Map.ofSeq
                            ]
                        | _ -> []
                    | _ -> []

                Ok
                    {
                        Properties =
                            root.GetProperty("Properties").EnumerateObject()
                            |> Seq.map (fun p -> p.Name, p.Value.GetString())
                            |> Map.ofSeq
                        Items = items |> List.map (fun n -> n, itemsOf n) |> Map.ofList
                    }
            with
            | :? JsonException
            | :? InvalidOperationException
            | :? Collections.Generic.KeyNotFoundException -> failure ()

/// Evaluates `project` with the global properties and returns the named properties and items. An error carries
/// MSBuild's output when the project can't be evaluated.
let query
    (workingDirectory: string)
    (globalProperties: (string * string) list)
    (project: string)
    (properties: string list)
    (items: string list)
    =
    let fromFile =
        if Dotnet.isReading () then
            responseFileProperties workingDirectory project
            |> Result.map (fun properties -> "-noAutoResponse" :: properties)
        else
            Ok []

    fromFile
    |> Result.bind (ask workingDirectory globalProperties project properties items)

/// The evaluated values of `names` in `project`, with the global properties. An error carries MSBuild's output when the
/// project can't be evaluated.
let properties
    (workingDirectory: string)
    (globalProperties: (string * string) list)
    (project: string)
    (names: string list)
    =
    query workingDirectory globalProperties project names []
    |> Result.map _.Properties

/// The items that hold an F# project's sources. The SDK declares `CompileFirst` and `CompileLast` too, but compiles neither:
/// a file's place at either end is the `CompileOrder` of a `Compile` item.
let sourceItems = [ "CompileBefore"; "Compile"; "CompileAfter" ]

/// The items of `sourceItems` in the order that F#'s SDK compiles them (its target FSharpSourceCodeCompileOrder), each with
/// whether it comes after the usual ones, those of `Compile` that name no order.
let sources (evaluated: Evaluation) : (Map<string, string> * bool) list =
    let ordered (order: string) =
        evaluated.Items["Compile"]
        |> List.filter (fun item ->
            String.Equals(
                metadata "CompileOrder" item |> Option.defaultValue "",
                order,
                StringComparison.OrdinalIgnoreCase
            ))

    [
        for item in
            ordered "CompileFirst"
            @ evaluated.Items["CompileBefore"]
            @ ordered "CompileBefore"
            @ ordered "" do
            item, false
        for item in ordered "CompileAfter" @ evaluated.Items["CompileAfter"] @ ordered "CompileLast" do
            item, true
    ]

/// The entries of a property that holds a list, such as `TargetFrameworks`: trimmed, without empty ones, each once, as
/// MSBuild reads them.
let entries (value: string) =
    value.Split(';', StringSplitOptions.RemoveEmptyEntries ||| StringSplitOptions.TrimEntries)
    |> List.ofArray
    |> List.distinct

/// The assemblies a project builds, with the framework of each: its `TargetPath`, or, for a project with
/// `<TargetFrameworks>` (even listing one framework, its outer evaluation has no `TargetPath`), one per framework. An
/// error when it builds none.
let targets (workingDirectory: string) (globalProperties: (string * string) list) (project: string) =
    properties workingDirectory globalProperties project [ "TargetPath"; "TargetFramework"; "TargetFrameworks" ]
    |> Result.bind (fun outer ->
        match outer["TargetPath"] with
        | "" ->
            let frameworks = entries outer["TargetFrameworks"]

            if frameworks.IsEmpty then
                Error $"{project} has neither a TargetPath nor TargetFrameworks: it builds no assembly"
            else
                frameworks
                |> List.map (fun framework ->
                    properties
                        workingDirectory
                        (globalProperties @ [ "TargetFramework", framework ])
                        project
                        [ "TargetPath" ]
                    |> Result.map (fun p -> framework, p["TargetPath"]))
                |> List.fold
                    (fun acc r ->
                        match acc, r with
                        | Ok paths, Ok p -> Ok(paths @ [ p ])
                        | Error e, _
                        | _, Error e -> Error e)
                    (Ok [])
        | path -> Ok [ outer["TargetFramework"], path ])

/// The assemblies a project builds (see `targets`).
let targetPaths (workingDirectory: string) (globalProperties: (string * string) list) (project: string) =
    targets workingDirectory globalProperties project |> Result.map (List.map snd)
