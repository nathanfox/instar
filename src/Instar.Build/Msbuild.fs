/// Asking MSBuild for evaluated properties.
module Instar.Build.Msbuild

open System
open System.Text
open System.Text.Json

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

/// How long a property query may take.
let private queryTimeout = TimeSpan.FromMinutes 5.0

/// What an evaluation query returns: properties by name, and each item type's items by their full paths.
type Evaluation =
    {
        Properties: Map<string, string>
        Items: Map<string, string list>
    }

/// Evaluates `project` with the global properties and returns the named properties and items. An error carries
/// MSBuild's output when the project can't be evaluated.
let query
    (workingDirectory: string)
    (globalProperties: (string * string) list)
    (project: string)
    (properties: string list)
    (items: string list)
    =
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
                        | true, list -> [ for i in list.EnumerateArray() -> i.GetProperty("FullPath").GetString() ]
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
