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
        /// Whether it's marked as a test project, for Microsoft.Testing.Platform or VSTest: mutated only when named.
        IsTestProject: bool
        /// Whether it is a Microsoft.Testing.Platform test application, for one of its frameworks at least.
        IsTestApplication: bool
        /// Of its `TargetFrameworks`, those it is one for: empty for a project with a `TargetFramework`, and for one that
        /// is no test application.
        TestFrameworks: string list
        /// Of its `TargetFrameworks`, those MSBuild can't evaluate it for, each with the error.
        Unevaluated: (string * string) list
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
        /// What to tell the user: tests that don't run though nothing in the settings leaves them out.
        Notes: string list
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

    let lists (framework: string) (frameworks: string list) =
        frameworks
        |> List.exists (fun f -> System.String.Equals(f, framework, System.StringComparison.OrdinalIgnoreCase))

    // The framework asked for, when it picks one of several of a project's that is no test application for it.
    let unsuited (p: ProjectFacts) =
        settings.TargetFramework
        |> Option.filter (fun f ->
            p.TargetFramework = ""
            && p.TargetFrameworks.Length > 1
            && lists f p.TargetFrameworks
            && not (lists f p.TestFrameworks))

    let notFor (framework: string) (p: ProjectFacts) =
        let others = String.concat ", " p.TestFrameworks
        $"{shown p} isn't a Microsoft.Testing.Platform test application for {framework} (it is for {others})"

    let legacy =
        projects |> List.filter (fun p -> p.IsTestProject && not p.IsTestApplication)

    let notes = ResizeArray<string>()

    let tests =
        if List.isEmpty settings.Tests then
            let found = projects |> List.filter (fun p -> p.IsTestApplication)
            let left, chosen = found |> List.partition (unsuited >> Option.isSome)

            for p in legacy do
                notes.Add
                    $"Note: {shown p} is marked as a test project but isn't on Microsoft.Testing.Platform, so any tests in it don't run: code only they reach counts as not covered."

            for p in left do
                let problem = notFor settings.TargetFramework.Value p

                // With other test projects the run goes on without it.
                if chosen.IsEmpty then
                    problems.Add problem
                else
                    notes.Add $"Note: {problem}, so its tests don't run."

            chosen
        else
            let chosen = matching "tests" settings.Tests

            for p in chosen do
                if not p.IsTestApplication then
                    problems.Add $"tests: {shown p} isn't a Microsoft.Testing.Platform test application"
                else
                    unsuited p |> Option.iter (fun f -> problems.Add $"tests: {notFor f p}")

            chosen |> List.filter (fun p -> p.IsTestApplication)

    // Without --target-framework, all of a test project's frameworks run that can.
    if settings.TargetFramework.IsNone then
        for p in tests do
            let left =
                p.TargetFrameworks |> List.filter (fun f -> not (lists f p.TestFrameworks))

            if p.TargetFramework = "" && not left.IsEmpty then
                let left = String.concat ", " left

                notes.Add
                    $"Note: {shown p} isn't a Microsoft.Testing.Platform test application for {left}, so its tests don't run there."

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

            let reached =
                reach [] (tests |> List.collect (fun t -> t.References))
                |> List.filter (fun p -> p.IsFSharp && not p.IsTestApplication)

            // A VSTest project's tests aren't code to mutate. But a helper library can be marked as one too, so say so,
            // and leave it in when the source files to mutate are named: they may be its.
            let marked, libraries =
                reached
                |> List.partition (fun p -> p.IsTestProject && settings.MutateFiles.IsEmpty)

            for p in marked |> List.sortBy (fun p -> p.Path) do
                notes.Add
                    $"Note: {shown p} isn't mutated, as it's marked as a test project (IsTestProject): \"mutate\" can name it."

            libraries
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
            let others =
                if legacy.IsEmpty then
                    ""
                else
                    let names = legacy |> List.map shown |> String.concat ", "
                    $", and these aren't on it: {names}"

            problems.Add $"no test projects found: Instar runs test projects on Microsoft.Testing.Platform{others}"
        elif List.isEmpty mutate then
            problems.Add "no F# projects to mutate: the test projects reach none (set \"mutate\" to choose them)"
            problems.AddRange notes

    if problems.Count = 0 then
        Ok
            {
                Tests = tests |> List.sortBy (fun p -> p.Path)
                Mutate = mutate |> List.sortBy (fun p -> p.Path)
                Notes = List.ofSeq notes
            }
    else
        Error(List.ofSeq problems)
