/// The repository's solution and the facts discovery needs about its projects (M1 decision D4).
module Instar.Build.Solution

open System
open System.IO
open System.Xml
open System.Xml.Linq
open Instar.Config.Discovery

/// The solution file in `folder`: there must be exactly one `.sln` or `.slnx`.
let find (folder: string) =
    let found =
        [ "*.sln"; "*.slnx" ]
        |> List.collect (fun pattern -> Directory.GetFiles(folder, pattern) |> List.ofArray)
        // `*.sln` also matches `.slnx` on Windows, whose wildcards match 8.3 names too.
        |> List.distinct
        |> List.sort

    match found with
    | [ one ] -> Ok one
    | [] -> Error $"no solution file (.sln or .slnx) in {folder}: run instar in the solution's folder"
    | several ->
        let names = several |> List.map Path.GetFileName |> String.concat ", "
        Error $"several solution files in {folder} ({names}): Instar needs exactly one"

/// How long listing a solution's projects may take.
let private listTimeout = TimeSpan.FromMinutes 2.0

/// The solution's projects, as full paths, in the solution's order (`dotnet sln list`).
let projects (solution: string) =
    let folder = Path.GetDirectoryName solution
    let run = Dotnet.run folder listTimeout [ "sln"; solution; "list" ]

    if not (Dotnet.succeeded run) then
        Error $"listing the projects of {solution} failed:\n{String.concat Environment.NewLine run.Output}"
    else
        // A header ("Project(s)") and a rule of dashes come before the paths, which are relative to the solution.
        run.StandardOutput
        |> List.skipWhile (fun l -> not (l.Trim().StartsWith "---"))
        |> function
            | [] -> []
            | _rule :: paths -> paths
        |> List.map _.Trim()
        |> List.filter (fun l -> l.EndsWith("proj", StringComparison.OrdinalIgnoreCase))
        // A classic .sln stores Windows separators. SDK 10's `sln list` already prints the system's; this keeps a
        // backslash from becoming part of a file name if an SDK prints them as stored.
        |> List.map (fun l -> Path.GetFullPath(Path.Combine(folder, l.Replace('\\', '/'))))
        |> function
            // Output that didn't end may be missing projects, or all of them (Windows CI, 2026-12-26): never taken for
            // the solution's. `sln list` starts no process that could hold the pipes.
            | _ when not run.OutputEnded -> Error $"listing the projects of {solution} failed: {Dotnet.cutShort run}"
            | projects -> Ok projects

/// The build configurations a solution has: a restore of it fails for any other. None if it can't be told.
let configurations (solution: string) : string list option =
    let text = File.ReadAllText solution

    let found =
        if solution.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase) then
            try
                (XDocument.Parse text).Descendants(XName.Get "BuildType")
                // Those inside a project map the solution's to the project's.
                |> Seq.filter (fun e -> e.Parent.Name.LocalName = "Configurations")
                |> Seq.choose (fun e -> e.Attribute(XName.Get "Name") |> Option.ofObj |> Option.map _.Value)
                |> List.ofSeq
                |> function
                    | [] -> [ "Debug"; "Release" ] // the format's defaults
                    | named -> named
            with :? XmlException ->
                []
        else
            // `Debug|Any CPU = Debug|Any CPU`, in a section of its own.
            text.Split('\n')
            |> List.ofArray
            |> List.map _.Trim()
            |> List.skipWhile (fun line ->
                not (line.StartsWith("GlobalSection(SolutionConfigurationPlatforms)", StringComparison.Ordinal)))
            |> List.takeWhile (fun line -> line <> "EndGlobalSection")
            |> List.filter _.Contains('|')
            |> List.map (fun line -> line.Split('|')[0])

    match List.distinct found with
    | [] -> None
    | names -> Some names

/// An MSBuild property's value read as a condition would: `true` in any case.
let private isTrue (value: string) =
    value.Trim().Equals("true", StringComparison.OrdinalIgnoreCase)

/// What one evaluation says of a project's tests: whether it's a Microsoft.Testing.Platform test application, and whether
/// it holds tests at all (`IsTestProject`, which Microsoft.NET.Test.Sdk sets, for VSTest).
type private Tests = { Application: bool; Project: bool }

let private testProperties = [ "IsTestingPlatformApplication"; "IsTestProject" ]

let private testsOf (properties: Map<string, string>) =
    let application = isTrue properties["IsTestingPlatformApplication"]

    {
        Application = application
        Project = application || isTrue properties["IsTestProject"]
    }

/// What a project built for each of its `TargetFrameworks` says of its tests for each, evaluated as its builds are. Its
/// evaluation as a whole doesn't get all its packages' build files, so it can be wrong either way. One that can't be
/// evaluated isn't the project's end: its build gives the error in full. An error if none can be.
let private testsForEach
    (workingDirectory: string)
    (globalProperties: (string * string) list)
    (project: string)
    (frameworks: string list)
    : Result<(string * Result<Tests, string>) list, string> =
    let answers =
        frameworks
        |> List.map (fun framework ->
            framework,
            Msbuild.properties
                workingDirectory
                (globalProperties @ [ "TargetFramework", framework ])
                project
                testProperties
            |> Result.map testsOf)

    match answers with
    | (_, Error e) :: _ when answers |> List.forall (snd >> Result.isError) -> Error e
    | _ -> Ok answers

/// What discovery needs to know about a project, read through MSBuild with the global properties. Whether it's a
/// test application comes from packages' build files, so the project must have been restored with the same
/// properties. For a project with several frameworks each is asked (`testsForEach`): as a whole, a VSTest-only project
/// (YoloDev.Expecto.TestSdk 0.15.3) called itself a test application, ran no test, and left every mutant NoCoverage in a
/// run that succeeded (M5 T5).
let facts (workingDirectory: string) (globalProperties: (string * string) list) (project: string) =
    Msbuild.query
        workingDirectory
        globalProperties
        project
        (testProperties @ [ "TargetFramework"; "TargetFrameworks" ])
        [ "ProjectReference" ]
    |> Result.bind (fun e ->
        let framework = e.Properties["TargetFramework"].Trim()
        let frameworks = Msbuild.entries e.Properties["TargetFrameworks"]

        let answers =
            if framework = "" && not frameworks.IsEmpty then
                testsForEach workingDirectory globalProperties project frameworks
            else
                Ok [ framework, Ok(testsOf e.Properties) ]

        answers
        |> Result.map (fun answers ->
            let isAny (holds: Tests -> bool) =
                answers |> List.exists (snd >> Result.exists holds)

            // A framework that couldn't be evaluated counts as one a test application is for: a test project is built
            // for all its frameworks, and that build says what's wrong.
            let testFrameworks =
                if isAny _.Application then
                    answers
                    |> List.filter (fun (_, tests) -> tests |> Result.forall _.Application)
                    |> List.map fst
                else
                    []

            {
                Path = project
                IsFSharp = project.EndsWith(".fsproj", StringComparison.OrdinalIgnoreCase)
                IsTestProject = isAny _.Project
                IsTestApplication = not testFrameworks.IsEmpty
                TestFrameworks = if framework = "" then testFrameworks else []
                Unevaluated =
                    answers
                    |> List.choose (function
                        | f, Error e -> Some(f, e)
                        | _ -> None)
                TargetFramework = framework
                TargetFrameworks = frameworks
                References = e.Items["ProjectReference"] |> List.map (fun reference -> reference["FullPath"])
            }))
