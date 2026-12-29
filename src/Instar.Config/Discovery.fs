/// Chooses the test projects and the projects to mutate (M1 decision D4). Works on facts about the solution's
/// projects, which the caller reads from MSBuild, so the rules can be tested without building anything.
module Instar.Config.Discovery

open System.IO
open Instar.Config.Settings

type ProjectFacts =
    {
        /// The project file's full path.
        Path: string
        IsFSharp: bool
        /// Whether it is a Microsoft.Testing.Platform test application.
        IsTestApplication: bool
        /// Its `TargetFramework`: empty for a project MSBuild builds for each of its `TargetFrameworks`.
        TargetFramework: string
        /// The entries of its `TargetFrameworks`, in order: empty for a project with only a `TargetFramework`.
        TargetFrameworks: string list
        /// Full paths of the projects it references directly.
        References: string list
    }

type Selection =
    {
        Tests: ProjectFacts list
        Mutate: ProjectFacts list
    }

/// Selects the projects for a run. `ignoreCase` is for file systems that ignore case, as Windows does.
let select (ignoreCase: bool) (settings: Settings) (projects: ProjectFacts list) : Result<Selection, string list> =
    let shown (p: ProjectFacts) =
        Path.GetRelativePath(settings.WorkingDirectory, p.Path).Replace('\\', '/')

    let comparison =
        if ignoreCase then
            System.StringComparison.OrdinalIgnoreCase
        else
            System.StringComparison.Ordinal

    let problems = ResizeArray<string>()

    // Projects matching any of the patterns, each relative to its own base. A pattern that matches nothing is
    // reported: it's almost always a typo.
    let matching (setting: string) (patterns: PathPattern list) =
        [
            for pattern in patterns do
                let regex = Glob.toRegex ignoreCase pattern.Pattern

                let found =
                    projects
                    |> List.filter (fun p ->
                        regex.IsMatch(Path.GetRelativePath(pattern.Base, p.Path).Replace('\\', '/')))

                if List.isEmpty found then
                    problems.Add $"{setting}: \"{pattern.Pattern}\" matches no project in the solution"

                yield! found
        ]
        |> List.distinctBy (fun p -> p.Path)

    let tests =
        if List.isEmpty settings.Tests then
            projects |> List.filter (fun p -> p.IsTestApplication)
        else
            let chosen = matching "tests" settings.Tests

            for p in chosen |> List.filter (fun p -> not p.IsTestApplication) do
                problems.Add $"tests: {shown p} isn't a Microsoft.Testing.Platform test application"

            chosen |> List.filter (fun p -> p.IsTestApplication)

    let mutate =
        if List.isEmpty settings.Mutate then
            // Every project the tests reach, through any chain of references (M1 T9's revision of D4: a library the
            // tests use only through another is tested code too). Only the solution's projects are known, so the
            // walk stops at projects outside it.
            let find (path: string) =
                projects
                |> List.tryFind (fun p -> System.String.Equals(p.Path, path, comparison))

            let rec reach (seen: ProjectFacts list) (pending: string list) =
                match pending with
                | [] -> seen
                | path :: rest ->
                    match find path with
                    | Some p when not (seen |> List.exists (fun s -> s.Path = p.Path)) ->
                        reach (p :: seen) (p.References @ rest)
                    | _ -> reach seen rest

            reach [] (tests |> List.collect (fun t -> t.References))
            |> List.filter (fun p -> p.IsFSharp && not p.IsTestApplication)
        else
            let chosen = matching "mutate" settings.Mutate

            for p in chosen do
                if p.IsTestApplication then
                    problems.Add $"mutate: {shown p} is a test project"
                elif not p.IsFSharp then
                    problems.Add $"mutate: {shown p} isn't an F# project (for C#, use Stryker.NET)"

            chosen |> List.filter (fun p -> p.IsFSharp && not p.IsTestApplication)

    if problems.Count = 0 then
        if List.isEmpty tests then
            problems.Add "no test projects found: Instar runs test projects on Microsoft.Testing.Platform"
        elif List.isEmpty mutate then
            problems.Add "no F# projects to mutate: the test projects reach none (set \"mutate\" to choose them)"

    if problems.Count = 0 then
        Ok
            {
                Tests = tests |> List.sortBy (fun p -> p.Path)
                Mutate = mutate |> List.sortBy (fun p -> p.Path)
            }
    else
        Error(List.ofSeq problems)
