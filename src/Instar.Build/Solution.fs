/// The repository's solution and the facts discovery needs about its projects (M1 decision D4).
module Instar.Build.Solution

open System
open System.IO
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

/// What discovery needs to know about a project, read through MSBuild with the global properties. Whether it's a
/// test application comes from packages' build files, so the project must have been restored with the same
/// properties.
let facts (workingDirectory: string) (globalProperties: (string * string) list) (project: string) =
    Msbuild.query
        workingDirectory
        globalProperties
        project
        [ "IsTestingPlatformApplication"; "TargetFramework"; "TargetFrameworks" ]
        [ "ProjectReference" ]
    |> Result.map (fun e ->
        {
            Path = project
            IsFSharp = project.EndsWith(".fsproj", StringComparison.OrdinalIgnoreCase)
            IsTestApplication =
                e.Properties["IsTestingPlatformApplication"].Equals("true", StringComparison.OrdinalIgnoreCase)
            TargetFramework = e.Properties["TargetFramework"].Trim()
            TargetFrameworks = Msbuild.entries e.Properties["TargetFrameworks"]
            References = e.Items["ProjectReference"]
        })
