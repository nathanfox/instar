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

/// A project's path as messages show it: relative to where instar runs.
let shown (settings: Settings) (project: string) =
    Path.GetRelativePath(settings.WorkingDirectory, project).Replace('\\', '/')

/// What `select` says of test projects that aren't on Microsoft.Testing.Platform. `instar doctor` says how to move them
/// there instead, so it leaves these out (`isOffPlatform`).
module private OffPlatform =
    [<Literal>]
    let NotRun = "is marked as a test project but isn't on Microsoft.Testing.Platform"

    [<Literal>]
    let NotApplication = "isn't a Microsoft.Testing.Platform test application"

    [<Literal>]
    let NoneFound = "no test projects found"

/// Whether a note or problem of `select`'s is about the test projects, by their shown paths, not being on
/// Microsoft.Testing.Platform, or about there being none that is.
let isOffPlatform (projects: string list) (message: string) =
    message.StartsWith(OffPlatform.NoneFound, System.StringComparison.Ordinal)
    || projects
       |> List.exists (fun p ->
           message.StartsWith($"Note: {p} {OffPlatform.NotRun}", System.StringComparison.Ordinal)
           || message = $"tests: {p} {OffPlatform.NotApplication}")

/// What `select` says of a pattern in `tests` or `mutate` (the setting) that matches no project.
let unmatched (setting: string) (pattern: PathPattern) =
    $"{setting}: \"{pattern.Pattern}\" matches no project in the solution"

/// The projects matching any of the patterns, each relative to its own base, and a problem for each pattern that matches
/// nothing: it's almost always a typo.
let private matching (ignoreCase: bool) (setting: string) (patterns: PathPattern list) (projects: ProjectFacts list) =
    let found =
        patterns
        |> List.map (fun pattern ->
            let regex = Glob.toRegex ignoreCase pattern.Pattern

            pattern,
            projects
            |> List.filter (fun p -> regex.IsMatch(Path.GetRelativePath(pattern.Base, p.Path).Replace('\\', '/'))))

    found |> List.collect snd |> List.distinctBy _.Path,
    found
    |> List.filter (snd >> List.isEmpty)
    |> List.map (fst >> unmatched setting)

let private notFSharp (settings: Settings) (p: ProjectFacts) =
    $"mutate: {shown settings p.Path} isn't an F# project (for C#, use Stryker.NET)"

/// Those of `select`'s problems that don't depend on which projects are test projects, which only their restored
/// packages say.
let mistakes (ignoreCase: bool) (settings: Settings) (projects: ProjectFacts list) : string list =
    let _, tests = matching ignoreCase "tests" settings.Tests projects
    let chosen, mutate = matching ignoreCase "mutate" settings.Mutate projects

    tests
    @ mutate
    @ (chosen |> List.filter (fun p -> not p.IsFSharp) |> List.map (notFSharp settings))

/// Selects the projects for a run. `ignoreCase` is for file systems that ignore case, as Windows does.
let select (ignoreCase: bool) (settings: Settings) (projects: ProjectFacts list) : Result<Selection, string list> =
    let shown (p: ProjectFacts) = shown settings p.Path

    let comparison =
        if ignoreCase then
            System.StringComparison.OrdinalIgnoreCase
        else
            System.StringComparison.Ordinal

    let problems = ResizeArray<string>()

    let matching (setting: string) (patterns: PathPattern list) =
        let found, mistaken = matching ignoreCase setting patterns projects
        problems.AddRange mistaken
        found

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
                    $"Note: {shown p} {OffPlatform.NotRun}, so any tests in it don't run: code only they reach counts as not covered."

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
                    problems.Add $"tests: {shown p} {OffPlatform.NotApplication}"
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
                    problems.Add(notFSharp settings p)

            chosen |> List.filter (fun p -> p.IsFSharp && not p.IsTestApplication)

    if problems.Count = 0 then
        if List.isEmpty tests then
            let others =
                if legacy.IsEmpty then
                    ""
                else
                    let names = legacy |> List.map shown |> String.concat ", "
                    $", and these aren't on it: {names}"

            problems.Add $"{OffPlatform.NoneFound}: Instar runs test projects on Microsoft.Testing.Platform{others}"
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
