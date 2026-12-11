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

/// The evaluated values of `names` in `project`, with the global properties. An error carries MSBuild's output when the
/// project can't be evaluated.
let properties
    (workingDirectory: string)
    (globalProperties: (string * string) list)
    (project: string)
    (names: string list)
    =
    // Asking for two or more properties makes MSBuild answer in JSON, {"Properties": {"A": "...", ...}}, which can't be
    // confused with any other line it prints.
    let asked = names @ [ "MSBuildProjectFullPath" ] |> List.distinct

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
            ]

    let failure () =
        Error $"evaluating {project} failed:\n{String.concat Environment.NewLine run.Output}"

    if not run.Succeeded then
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

                Ok(
                    doc.RootElement.GetProperty("Properties").EnumerateObject()
                    |> Seq.map (fun p -> p.Name, p.Value.GetString())
                    |> Map.ofSeq
                )
            with
            | :? JsonException
            | :? InvalidOperationException
            | :? Collections.Generic.KeyNotFoundException -> failure ()

/// The assemblies a project builds: its `TargetPath`, or, for a project with `<TargetFrameworks>` (even listing one
/// framework, its outer evaluation has no `TargetPath`), one per framework. An error when it builds none.
let targetPaths (workingDirectory: string) (globalProperties: (string * string) list) (project: string) =
    properties workingDirectory globalProperties project [ "TargetPath"; "TargetFrameworks" ]
    |> Result.bind (fun outer ->
        match outer["TargetPath"] with
        | "" ->
            let frameworks =
                outer["TargetFrameworks"]
                    .Split(';', StringSplitOptions.RemoveEmptyEntries ||| StringSplitOptions.TrimEntries)
                |> List.ofArray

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
                    |> Result.map (fun p -> p["TargetPath"]))
                |> List.fold
                    (fun acc r ->
                        match acc, r with
                        | Ok paths, Ok p -> Ok(paths @ [ p ])
                        | Error e, _
                        | _, Error e -> Error e)
                    (Ok [])
        | path -> Ok [ path ])
