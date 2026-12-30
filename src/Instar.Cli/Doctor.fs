/// `instar doctor`: why `instar run` wouldn't work here, and what to do about it (M5 decision D3). It restores, builds and
/// sends nothing (`Dotnet.reading`), so what only a restore or a build can tell, it says it can't.
module Instar.Cli.Doctor

open System
open System.IO
open System.Threading
open Instar.Ai
open Instar.Build
open Instar.Config
open Instar.Config.Discovery
open Instar.Config.Settings
open Instar.FSharp.Generator

type Level =
    | Fine
    /// It may not work, or not as expected.
    | Warning
    /// It would stop `instar run`.
    | Problem

type Finding =
    {
        Level: Level
        Text: string
        /// What to do about it: one step, or several in order.
        Fix: string list
    }

let private fine (text: string) = { Level = Fine; Text = text; Fix = [] }

let private warning (text: string) (fix: string list) =
    {
        Level = Warning
        Text = text
        Fix = fix
    }

let private problem (text: string) (fix: string list) =
    {
        Level = Problem
        Text = text
        Fix = fix
    }

/// The first numbers of a version: (10, 0) for `10.0.400`, (4, 0) for `4`. None for anything else.
let private leading (version: string) =
    let number (part: string) =
        match Int32.TryParse(part.Split('-')[0]) with
        | true, n -> Some n
        | _ -> None

    match version.Split('.') |> List.ofArray with
    | major :: minor :: _ -> Option.map2 (fun a b -> a, b) (number major) (number minor)
    | [ major ] -> number major |> Option.map (fun a -> a, 0)
    | [] -> None

let private isBefore (limit: int * int) (version: string) =
    leading version |> Option.exists (fun v -> v < limit)

// ---- The SDK ----

type Sdk =
    /// There's no `dotnet` on PATH.
    | NoDotnet
    /// `dotnet` finds no SDK to use: what it said, and the versions installed.
    | NoneUsable of error: string * installed: string list
    /// The global.json in effect can't be read: `dotnet` may ignore it, but MSBuild doesn't.
    | BadGlobalJson of file: string * error: string
    | Uses of version: string

let private download = "https://dotnet.microsoft.com/download"

let checkSdk (sdk: Sdk) : Finding =
    match sdk with
    | NoDotnet ->
        problem
            "There's no `dotnet` on PATH."
            [
                $"Install the .NET SDK, 10 or later ({download}), or add its folder to PATH."
            ]
    | BadGlobalJson(file, error) -> problem $"{file} can't be read: {error}" []
    | NoneUsable(error, installed) ->
        // With a global.json that asks for one that isn't there, `dotnet` names both.
        let after (label: string) =
            error.Split('\n')
            |> Array.map _.Trim()
            |> Array.tryFind _.StartsWith(label, StringComparison.Ordinal)
            |> Option.map (fun line -> line.Substring(label.Length).Trim())

        let have = String.concat ", " installed

        match after "Requested SDK version:", after "global.json file:" with
        | Some wanted, Some file when installed.IsEmpty ->
            // It can list the folders to look in (`sdk.paths`), and then only those count.
            problem
                $"{file} asks for .NET SDK {wanted}, and there's none where `dotnet` looks for it."
                [
                    $"Install that SDK ({download}), in a folder that global.json's \"paths\" lists if it has any."
                ]
        | _ when installed.IsEmpty ->
            problem "No .NET SDK is installed." [ $"Install the .NET SDK, 10 or later: {download}" ]
        | Some wanted, Some file ->
            problem
                $"{file} asks for .NET SDK {wanted}, which isn't installed (installed: {have})."
                [
                    $"Install that SDK ({download}), or have global.json accept one that's installed."
                ]
        | _ -> problem $"`dotnet` can't tell which SDK to use (installed: {have}): {error}" []
    | Uses version ->
        match leading version with
        | Some(major, _) when major < 8 ->
            problem
                $".NET SDK {version} is too old for Instar."
                [
                    $"Install the .NET SDK, 10 or later ({download}), and have global.json, if there's one, select it."
                ]
        | Some(major, _) when major < 10 ->
            warning
                $".NET SDK {version}: Instar is tested with SDK 10 and 11, and may not work with this one."
                [ "If a run fails, select SDK 10 or later in global.json." ]
        | Some(major, _) when major > 11 ->
            warning $".NET SDK {version} is newer than those Instar is tested with (10 and 11)." []
        | _ -> fine $".NET SDK {version}"

/// Whether the solution's projects can be evaluated with it: MSBuild answers questions about them since SDK 8.
let private canAsk (sdk: Sdk) =
    match sdk with
    | Uses version -> not (isBefore (8, 0) version)
    | _ -> false

// ---- The projects ----

/// A program's own `[<EntryPoint>]`, as it's compiled for a framework.
type OwnEntryPoint =
    {
        Framework: string
        File: string
        Line: int
        /// Whether the project has its file compiled after the usual ones (`Msbuild.sources`).
        IsLate: bool
    }

/// A project as a run would use it.
type Project =
    {
        Facts: ProjectFacts
        /// What its restore says. An error if that can't be read.
        Restored: Result<Restored.Restored, string>
        /// The configurations it lists, when the one to build isn't among them.
        Unlisted: string list option
        /// Its source files, when the settings choose among them and MSBuild can tell.
        Sources: string list option
        /// Of an F# test project: at most one for each framework.
        EntryPoints: OwnEntryPoint list
    }

/// Some names, and how many more there are.
let private listed (names: string list) =
    match names with
    | a :: b :: c :: d :: rest when not rest.IsEmpty -> $"{a}, {b}, {c}, {d} and {rest.Length} more"
    | _ -> String.concat ", " names

/// The projects a finding is about, as its subject: one in the line, several each on a line of their own.
let private about (names: string list) (one: string) (several: string) =
    match names with
    | [ name ] -> $"{name} {one}"
    | _ ->
        $"{names.Length} projects {several}"
        + (names |> List.map (fun name -> $"\n  {name}") |> String.concat "")

/// The frameworks a project builds for that need a newer SDK.
let private tooNew (sdk: string) (project: ProjectFacts) =
    match leading sdk with
    | None -> []
    | Some(major, _) ->
        (if project.TargetFramework = "" then
             project.TargetFrameworks
         else
             [ project.TargetFramework ])
        |> List.filter (fun framework ->
            let m = Text.RegularExpressions.Regex.Match(framework, @"^net(\d+)\.\d+")
            m.Success && int m.Groups[1].Value > major)

/// A project that targets a newer .NET than the SDK's stops the restore, and so the run.
let checkTargets (settings: Settings) (sdk: string) (projects: ProjectFacts list) : Finding list =
    projects
    |> List.map (fun p -> shown settings p.Path, tooNew sdk p)
    |> List.filter (fun (_, newer) -> not newer.IsEmpty)
    |> List.groupBy snd
    |> List.map (fun (newer, projects) ->
        let what = $"""{String.concat ", " newer}, which .NET SDK {sdk} can't build"""

        problem
            (about (List.map fst projects) $"targets {what}." $"target {what}:")
            [
                $"Install a newer SDK ({download}), or name the test projects to run with \"tests\" or --tests: only they and what they reference are built."
            ])

let private isMissing (project: Project) =
    match project.Restored with
    | Ok r -> r.State = Restored.Missing
    | Error _ -> true

/// Whether its restore says something else than the one a run does may.
let private isOutdated (project: Project) =
    match project.Restored with
    | Ok { State = Restored.Outdated _ }
    | Ok { State = Restored.Failed _ } -> true
    | _ -> false

/// The steps to restore these files, as a run does, and ask again.
let private restoring (settings: Settings) (toRestore: string list) : string list =
    let restores =
        [
            for path in toRestore do
                // A project's packages can depend on the configuration, and a restore sets none by itself.
                [
                    shown settings path
                    yield! Msbuild.propertyArguments [ "Configuration", settings.Configuration ]
                ]
                |> List.map (fun argument ->
                    if argument.Contains ' ' then
                        $"\"{argument}\""
                    else
                        argument)
                |> String.concat " "
                |> fun arguments -> $"dotnet restore {arguments}"
        ]

    match restores with
    | [ restore ] -> [ $"Run `{restore}`, then `instar doctor` again." ]
    | _ ->
        [
            for restore in restores do
                $"Run `{restore}`."
            "Run `instar doctor` again."
        ]

/// Projects not restored, or changed since, or whose last restore failed. Not a problem: a run restores them itself, and
/// what NuGet found then can have been corrected in many places, or depend on how it was restored. `toRestore` are the files that a run restores.
let checkRestored (settings: Settings) (sdk: string) (toRestore: string list) (projects: Project list) : Finding list =
    let again = restoring settings toRestore
    let name (p: Project) = shown settings p.Facts.Path

    let ofState (choose: Restored.State -> string option) =
        projects
        |> List.choose (fun p ->
            match p.Restored with
            | Ok r -> choose r.State |> Option.map (fun change -> p, change)
            | Error _ -> None)

    let missing =
        ofState (function
            | Restored.Missing -> Some ""
            | _ -> None)
        // These can't be restored either: `checkTargets` says so.
        |> List.filter (fun (p, _) -> (tooNew sdk p.Facts).IsEmpty)

    let outdated =
        ofState (function
            | Restored.Outdated change -> Some change
            | _ -> None)

    [
        for p in projects do
            match p.Restored with
            | Error e -> warning e again
            | Ok { State = Restored.NoFramework } ->
                problem
                    $"{name p} names no target framework, so a run can't restore it."
                    [
                        "Set <TargetFramework> in the project, or if it isn't one to build, leave it out of the solution."
                    ]
            | Ok _ -> ()

        if not missing.IsEmpty then
            warning
                $"Not restored: {missing |> List.map (fst >> name) |> listed}. Only the restored packages say which test platform a project uses."
                again

        if not outdated.IsEmpty then
            let changes =
                outdated |> List.map (fun (p, change) -> $"{name p} ({change})") |> listed

            warning $"Changed since the last restore, so what follows may be out of date: {changes}." again

        for p, error in
            ofState (function
                | Restored.Failed error -> Some error
                | _ -> None) do
            warning
                $"The last restore of {name p} failed, and unless that's corrected since, a run's will. {error}"
                ("Correct that, if it hasn't been since." :: again)
    ]

/// The version of the first of the packages that a project gets.
let private versionOf (packages: Map<string, string>) (names: string list) = names |> List.tryPick packages.TryFind

let private xunit3 (packages: Map<string, string>) =
    packages
    |> Map.tryPick (fun name version ->
        if name.StartsWith("xunit.v3.core", StringComparison.Ordinal) then
            Some version
        else
            None)

/// What the frameworks' packages are called, in the order they're looked for.
let private testFrameworks =
    [
        "xUnit v3", xunit3
        "xUnit", (fun packages -> versionOf packages [ "xunit"; "xunit.core" ])
        "NUnit", (fun packages -> versionOf packages [ "nunit" ])
        "MSTest", (fun packages -> versionOf packages [ "mstest.testframework" ])
        "TUnit", (fun packages -> versionOf packages [ "tunit.core"; "tunit" ])
        "Expecto", (fun packages -> versionOf packages [ "expecto" ])
    ]

/// The test frameworks among a project's packages, each with its version.
let private frameworksIn (packages: Map<string, string>) =
    testFrameworks
    |> List.choose (fun (name, find) -> find packages |> Option.map (fun version -> name, version))

/// Whether this version of YoloDev.Expecto.TestSdk is from before Microsoft.Testing.Platform. So is 1.0.0, for .NET Core
/// 2.1, whatever its number.
let private isOldAdapter (version: string) =
    isBefore (0, 16) version || leading version = Some(1, 0)

/// Whether a project asks for a test framework's package, so that a restore can make it a test application.
let private asksForTests (project: Project) =
    match project.Restored with
    | Ok { Asked = Some packages } ->
        packages
        |> List.exists (fun package ->
            [ "xunit"; "nunit"; "mstest"; "expecto"; "tunit" ]
            |> List.exists (fun name -> package.Contains(name, StringComparison.OrdinalIgnoreCase)))
    // With Paket it can't be told.
    | Ok { Asked = None } -> true
    | Error _ -> false

let private restoredFrameworks (project: Project) =
    match project.Restored with
    | Ok r -> r.Frameworks
    | Error _ -> []

/// How to move a project with these test frameworks to Microsoft.Testing.Platform.
let private migration (project: Project) (packages: Map<string, string>) : string list =
    let restored = restoredFrameworks project
    let isProgram = not restored.IsEmpty && restored |> List.forall _.IsProgram
    let isMSTestSdk = restored |> List.exists _.IsMSTestSdkOnVSTest

    // Not when it comes with another, such as the package MSTest.
    let asksForTestSdk =
        packages.ContainsKey "microsoft.net.test.sdk"
        && (match project.Restored with
            | Ok { Asked = Some asked } ->
                asked
                |> List.exists (fun name -> name.Equals("Microsoft.NET.Test.Sdk", StringComparison.OrdinalIgnoreCase))
            | _ -> true)

    let frameworks = frameworksIn packages |> List.map fst

    let entryPoint =
        "Remove the project's own [<EntryPoint>], if it has one: the platform generates it."

    let dotnetTest =
        "To keep `dotnet test` working with SDK 10 or later, add \"test\": { \"runner\": \"Microsoft.Testing.Platform\" } to global.json."

    let needs (limit: int * int) (version: string option) =
        version |> Option.forall (isBefore limit)

    let forFramework (name: string) =
        match name with
        | "xUnit" ->
            [
                "Replace the packages xunit and xunit.runner.visualstudio with xunit.v3."
                if packages.ContainsKey "fscheck.xunit" then
                    "Replace FsCheck.Xunit with FsCheck.Xunit.v3."
            ]
        | "xUnit v3" ->
            [
                "Reference the package xunit.v3 itself, not a variant that leaves Microsoft.Testing.Platform out."
            ]
        | "NUnit" ->
            [
                if
                    needs (4, 0) (packages.TryFind "nunit")
                    || needs (6, 0) (packages.TryFind "nunit3testadapter")
                then
                    "Update NUnit to 4 or later, and NUnit3TestAdapter to 6 or later."
                "Set <EnableNUnitRunner>true</EnableNUnitRunner> in the project."
            ]
        | "MSTest" ->
            [
                if needs (3, 9) (packages.TryFind "mstest.testframework") then
                    "Update MSTest to 3.9 or later."
                "Set <EnableMSTestRunner>true</EnableMSTestRunner> in the project."
            ]
        | "Expecto" ->
            [
                if packages.TryFind "yolodev.expecto.testsdk" |> Option.forall isOldAdapter then
                    "Reference YoloDev.Expecto.TestSdk 0.16.1 (1.0.0 is an older one)."
                "Set <EnableExpectoTestingPlatformIntegration>true</EnableExpectoTestingPlatformIntegration> in the project."
            ]
        | _ -> []

    match frameworks |> List.collect forFramework with
    | _ when isMSTestSdk ->
        // It does the rest itself.
        [
            "Remove UseVSTest from the project: MSTest.Sdk then uses Microsoft.Testing.Platform."
            entryPoint
            dotnetTest
        ]
    | [] ->
        [
            "If it has tests, move them to Microsoft.Testing.Platform as their framework's documentation says: https://learn.microsoft.com/dotnet/core/testing/microsoft-testing-platform-intro"
        ]
    | steps ->
        [
            yield! steps
            if asksForTestSdk then
                // Which made it a program, so that isn't told by `isProgram`.
                "Remove Microsoft.NET.Test.Sdk, which is for VSTest, and set <OutputType>Exe</OutputType> in the project, if it isn't set."
            elif not isProgram then
                "Set <OutputType>Exe</OutputType> in the project."
            entryPoint
            "If the build then fails with FS0247, set <RootNamespace> in the project to a name that none of its modules has: the generated entry point is in that namespace."
            dotnetTest
        ]

/// Test projects that aren't on Microsoft.Testing.Platform, with the steps to get there: those marked as test projects,
/// and programs that use a test framework. `isNamed` is for those the settings name; the others matter only when no test
/// project is left. Each finding comes with the projects it's about, by their shown paths.
let checkPlatform
    (settings: Settings)
    (isNamed: ProjectFacts -> bool)
    (projects: Project list)
    : (Finding * string list) list =
    let candidates =
        if settings.Tests.IsEmpty then
            projects
        else
            projects |> List.filter (_.Facts >> isNamed)

    // One that isn't restored may be on it.
    let isAnyLeft =
        candidates |> List.exists (fun p -> p.Facts.IsTestApplication || isMissing p)

    candidates
    |> List.filter (fun p -> not p.Facts.IsTestApplication && not (isMissing p))
    |> List.choose (fun p ->
        let frameworks = restoredFrameworks p

        // The packages of all its frameworks: the first's version where they differ.
        let packages =
            (Map.empty, frameworks)
            ||> List.fold (fun all f ->
                (all, f.Packages)
                ||> Map.fold (fun all k v -> if all.ContainsKey k then all else all.Add(k, v)))

        let isProgram = not frameworks.IsEmpty && frameworks |> List.forall _.IsProgram
        let uses = frameworksIn packages

        if not (p.Facts.IsTestProject || (isProgram && not uses.IsEmpty)) then
            None
        else
            let using =
                match uses with
                | [] -> "marked as a test project, without a test framework that Instar knows"
                | _ ->
                    "using "
                    + (uses |> List.map (fun (name, version) -> $"{name} {version}") |> listed)

            let isNeeded = isNamed p.Facts || not isAnyLeft
            Some(shown settings p.Facts.Path, (isNeeded, using, migration p packages)))
    // The steps are said once for all the projects that need the same.
    |> List.groupBy snd
    |> List.map (fun ((isNeeded, using, steps), projects) ->
        let names = List.map fst projects

        let missing = $"on Microsoft.Testing.Platform ({using})"

        (if isNeeded then
             problem
                 (about
                     names
                     $"isn't {missing}, so Instar can't run its tests."
                     $"aren't {missing}, so Instar can't run their tests:")
                 steps
         else
             let left = "code only they reach counts as not covered"

             warning
                 (about
                     names
                     $"isn't {missing}, so a run leaves its tests out: {left}."
                     $"aren't {missing}, so a run leaves their tests out ({left}):")
                 steps),
        names)

/// A test framework on Microsoft.Testing.Platform, and whether Instar runs it.
let private checkVersion (packages: Map<string, string>) (name: string, version: string) =
    let untested (fix: string list) (text: string) =
        warning $"{text}, which Instar isn't tested with" fix

    match name with
    // As ProjectRunner.WarmRefusal, which stops the run after the builds.
    | "NUnit" when isBefore (4, 0) version ->
        problem
            $"NUnit {version}, which serves only one test run per process, so Instar can't run it"
            [ "Update NUnit to 4 or later, and NUnit3TestAdapter to 6 or later." ]
    | "NUnit" ->
        match packages.TryFind "nunit3testadapter" with
        | Some adapter when isBefore (6, 0) adapter ->
            $"NUnit {version} with NUnit3TestAdapter {adapter}"
            |> untested [ "Update NUnit3TestAdapter to 6 or later." ]
        | Some adapter -> fine $"NUnit {version} with NUnit3TestAdapter {adapter}"
        | None -> fine $"NUnit {version}"
    | "Expecto" ->
        match packages.TryFind "yolodev.expecto.testsdk" with
        | Some adapter when isOldAdapter adapter ->
            $"Expecto {version} with YoloDev.Expecto.TestSdk {adapter}"
            |> untested [ "Use YoloDev.Expecto.TestSdk 0.16.1." ]
        | Some adapter -> fine $"Expecto {version} with YoloDev.Expecto.TestSdk {adapter}"
        | None -> fine $"Expecto {version}"
    | "TUnit" -> $"TUnit {version}" |> untested []
    | "xUnit" ->
        $"xUnit {version}"
        |> untested [ "Replace the packages xunit and xunit.runner.visualstudio with xunit.v3." ]
    | _ -> fine $"{name} {version}"

/// A project's target frameworks, as `Run.testTargets` takes them.
let private targetFrameworks (project: ProjectFacts) =
    (if project.TargetFramework = "" then
         project.TargetFrameworks
     else
         [ project.TargetFramework ])
    |> List.map (fun f -> f, f)

/// The target frameworks that a run runs a test project for, as it was restored for them.
let private testedFor (settings: Settings) (project: Project) : Restored.ForFramework list =
    let targets =
        targetFrameworks project.Facts
        |> Run.testTargets settings.TargetFramework
        |> Run.testable project.Facts
        |> List.map fst

    restoredFrameworks project
    |> List.filter (fun f -> targets |> List.contains f.Framework)

/// The test projects that don't build for the framework asked for.
let checkTargetFramework (settings: Settings) (tests: Project list) : Finding list =
    [
        for p in tests do
            let all = targetFrameworks p.Facts

            match settings.TargetFramework with
            | Some framework when (all |> Run.testTargets settings.TargetFramework).IsEmpty && not all.IsEmpty ->
                problem
                    $"{shown settings p.Facts.Path} {Run.notBuiltFor framework (List.map fst all)}."
                    [ "Name one of those with --target-framework, or leave it out." ]
            | _ -> ()
    ]

/// The frameworks of the test projects a run would use, for the target frameworks it would run them for.
let checkFrameworks (settings: Settings) (tests: Project list) : Finding list =
    tests
    |> List.collect (fun p ->
        let tested = testedFor settings p

        tested
        |> List.collect (fun f ->
            match frameworksIn f.Packages with
            | [] ->
                [
                    f.Framework, warning "a test framework that Instar doesn't know, and isn't tested with" []
                ]
            | frameworks -> frameworks |> List.map (fun found -> f.Framework, checkVersion f.Packages found))
        |> List.append (
            tested
            |> List.filter (fun f -> not f.IsProgram)
            |> List.map (fun f ->
                f.Framework,
                problem
                    "a library, where a test project on Microsoft.Testing.Platform is a program"
                    [ "Set <OutputType>Exe</OutputType> in the project." ])
        )
        // One line for all the target frameworks it's the same for.
        |> List.groupBy snd
        |> List.map (fun (finding, targets) ->
            let targets = targets |> List.map fst |> String.concat ", "

            { finding with
                Text = $"{shown settings p.Facts.Path} ({targets}): {finding.Text}."
            }))

/// The entry points of the test projects that a run builds: on Microsoft.Testing.Platform something generates one while
/// it builds, and a program can have only one. All a project's frameworks are built, whichever is run.
let checkEntryPoints (settings: Settings) (tests: Project list) : Finding list =
    let ofFramework (project: Project) (f: Restored.ForFramework) : Finding option =
        let entryPoint = f.EntryPoint

        let own =
            project.EntryPoints |> List.tryFind (fun own -> own.Framework = f.Framework)

        let isXunit = (xunit3 f.Packages).IsSome

        // Otherwise the project starts the platform itself.
        let mayGenerate =
            isXunit || f.Packages.ContainsKey "microsoft.testing.platform.msbuild"

        // What turns the generated one off.
        let property =
            if isXunit then
                "XunitAutoGeneratedEntryPoint"
            else
                "GenerateTestingPlatformEntryPoint"

        let generator = if isXunit then "xUnit v3" else "the test platform"
        let clash = if project.Facts.IsFSharp then "FS0433" else "CS0017"

        match own with
        | Some own when entryPoint.IsGenerated ->
            problem
                $"has its own [<EntryPoint>], in {shown settings own.File}:{own.Line}, and {generator} generates one, so it doesn't compile ({clash})."
                [
                    "Remove the project's own, or the whole file if nothing else is in it: the generated one runs the tests."
                ]
            |> Some
        | Some own when entryPoint.IsVSTestsGenerated ->
            problem
                $"has its own [<EntryPoint>], in {shown settings own.File}:{own.Line}, and GenerateProgramFile set to true, so Microsoft.NET.Test.Sdk generates another, and it doesn't compile ({clash})."
                [
                    "Set GenerateProgramFile to false in the project, or remove the package Microsoft.NET.Test.Sdk, which is for VSTest: it sets that to true by default."
                ]
            |> Some
        // F# allows one only in the last file.
        | Some own when entryPoint.IsRegistrationGenerated && not own.IsLate ->
            problem
                $"has its own [<EntryPoint>], in {shown settings own.File}:{own.Line}, and a generated file is compiled after it, so it doesn't compile ({clash})."
                [
                    $"Remove the project's own, and the property {property}: the generated one then runs the tests."
                ]
            |> Some
        | Some own when
            entryPoint.Sources
            |> List.tryLast
            |> Option.exists (fun (last, _) -> last <> own.File)
            ->
            problem
                $"has its own [<EntryPoint>], in {shown settings own.File}:{own.Line}, which isn't the last file compiled, so it doesn't compile ({clash})."
                [
                    if mayGenerate then
                        $"Make it the last, or remove it, and the property {property}: the generated one then runs the tests."
                    else
                        "Make it the last."
                ]
            |> Some
        | Some _ when not mayGenerate -> None
        | Some own ->
            warning
                $"has its own [<EntryPoint>], in {shown settings own.File}:{own.Line}, in place of the one {generator} generates. Instar can run the tests only if it starts Microsoft.Testing.Platform."
                [
                    $"If a run can't, remove it, and the property {property}: the generated one then runs the tests."
                ]
            |> Some
        | None when entryPoint.IsGenerated && entryPoint.IsVSTestsGenerated ->
            problem
                $"has GenerateProgramFile set to true, so Microsoft.NET.Test.Sdk generates an entry point besides the one {generator} generates, and it doesn't compile ({clash})."
                [
                    "Set GenerateProgramFile to false in the project, or remove the package Microsoft.NET.Test.Sdk, which is for VSTest: it sets that to true by default."
                ]
            |> Some
        // C#'s own isn't looked for.
        | None when entryPoint.IsVSTestsGenerated && project.Facts.IsFSharp ->
            let what =
                "so its entry point is the one that Microsoft.NET.Test.Sdk generates, which does nothing: a run can't start its tests."

            if mayGenerate then
                problem
                    $"has {property} set to false and GenerateProgramFile to true, {what}"
                    [
                        $"Remove {property} from the project, and set GenerateProgramFile to false: the entry point that {generator} generates then runs the tests."
                    ]
            else
                problem
                    $"has no entry point that starts Microsoft.Testing.Platform, and GenerateProgramFile is true, {what}"
                    [
                        "Set GenerateProgramFile to false, and start the platform from an [<EntryPoint>] of the project's own."
                    ]
            |> Some
        | None when mayGenerate && not entryPoint.IsGenerated && project.Facts.IsFSharp ->
            warning
                $"has {property} set to false and no [<EntryPoint>] of its own. Instar can run its tests only if the code of its last file starts Microsoft.Testing.Platform."
                [
                    $"If it doesn't, remove {property} from the project: the generated entry point then runs the tests."
                ]
            |> Some
        | None -> None

    [
        for p in tests do
            let found =
                restoredFrameworks p
                |> List.filter (fun f ->
                    p.Facts.TestFrameworks.IsEmpty
                    || p.Facts.TestFrameworks |> List.contains f.Framework)
                |> List.choose (fun f -> ofFramework p f |> Option.map (fun finding -> finding, f.Framework))
                |> List.groupBy fst

            for finding, frameworks in found do
                let frameworks = frameworks |> List.map snd |> String.concat ", "

                { finding with
                    Text = $"{shown settings p.Facts.Path} ({frameworks}) {finding.Text}"
                }
    ]

/// Whether a path is among those that `Run.built` gives.
let private isAmong (ignoreCase: bool) (built: Map<string, 'a>) (path: string) =
    built.ContainsKey(if ignoreCase then path.ToLowerInvariant() else path)

let private isInScope (ignoreCase: bool) (settings: Settings) (solution: string list) (facts: ProjectFacts list) =
    match Run.matching ignoreCase settings.Tests solution with
    | [] -> fun _ -> true // `mistakes` has the patterns that match nothing
    | named ->
        isAmong ignoreCase (Run.built ignoreCase facts (named @ Run.matching ignoreCase settings.Mutate solution))

/// The projects a run restores and builds, or may: all the solution's, or the test projects the settings name with what
/// they reference, and the projects to mutate. `solution` are the paths of the solution's, which the settings' patterns
/// choose from; `facts` are of others too, that those reference.
let scope
    (ignoreCase: bool)
    (settings: Settings)
    (solution: string list)
    (facts: ProjectFacts list)
    : ProjectFacts list =
    let isInScope = isInScope ignoreCase settings solution facts
    facts |> List.filter (_.Path >> isInScope)

/// The files a run restores.
let filesToRestore
    (ignoreCase: bool)
    (settings: Settings)
    (solution: string)
    (facts: ProjectFacts list)
    (failed: string list)
    : string list =
    match Run.matching ignoreCase settings.Tests ((facts |> List.map _.Path) @ failed) with
    | [] -> [ solution ]
    | named -> named

/// A run without "tests" restores the solution, which fails for a configuration it doesn't have. `known` are those it
/// has, if that can be told.
let checkConfiguration (settings: Settings) (known: string list option) : Finding list =
    match known with
    | Some known when
        settings.Tests.IsEmpty
        && not (
            known
            |> List.exists (fun name -> String.Equals(name, settings.Configuration, StringComparison.OrdinalIgnoreCase))
        )
        ->
        [
            problem
                $"""The solution has no configuration {settings.Configuration} (it has {String.concat ", " known})."""
                [
                    "Name one of those with --configuration, or \"configuration\" in instar.json."
                ]
        ]
    | _ -> []

/// By default a run mutates the code changed since the base branch, which it can't find without git's history. A warning,
/// as one with --full doesn't need it, nor perhaps one with another --since.
let changedCode (settings: Settings) (problem: Changes.Problem) : Finding =
    warning
        $"By default a run mutates the code that changed, which can't be found: {Run.noChange Run.Testing settings.WorkingDirectory problem}."
        []

/// MSBuild's error lines from a failed evaluation, or all it said if it has none.
let private evaluationError (error: string) =
    let lines = error.Split('\n') |> Array.map _.Trim() |> Array.filter ((<>) "")

    match lines |> Array.filter _.Contains(" error ") |> Array.distinct with
    | [||] -> String.concat " " lines
    | errors -> errors |> Array.truncate 3 |> String.concat " "

/// The errors of an evaluation that a restore goes on after: a project that lacks an import (MSB4019), or has an unreadable
/// one (MSB4024), or one of Visual Studio's, as a C++ project's (MSB4278). An SDK that isn't found (MSB4236) can stop it or
/// not, by which of MSBuild's processes reads the project. Any other stops it, but for a file that isn't
/// MSBuild's (MSB4025), such as Visual Studio's installer projects: it's left out.
let private isTolerated (path: string) (error: string) =
    let has (code: string) =
        error.Contains(code, StringComparison.Ordinal)

    let isDotnets =
        [ ".fsproj"; ".csproj"; ".vbproj" ]
        |> List.exists (fun extension -> path.EndsWith(extension, StringComparison.OrdinalIgnoreCase))

    [ "MSB4019"; "MSB4024"; "MSB4236"; "MSB4278" ] |> List.exists has
    || (has "MSB4025" && not isDotnets)

/// Whether MSBuild may evaluate the project once it's restored: it lacks an import, which can be a package's file.
let awaitsRestore (isRestored: string -> bool) (path: string, error: string) =
    error.Contains("MSB4019", StringComparison.Ordinal) && not (isRestored path)

let private samePath (ignoreCase: bool) (a: string) (b: string) =
    String.Equals(
        a,
        b,
        if ignoreCase then
            StringComparison.OrdinalIgnoreCase
        else
            StringComparison.Ordinal
    )

let private sameText (a: string) (b: string) =
    String.Equals(a, b, StringComparison.OrdinalIgnoreCase)

/// The projects that one restored for a framework uses, each with the framework it uses it for.
let private uses (ignoreCase: bool) (facts: ProjectFacts list) (user: Restored.ForFramework) : (string * string) list =
    // `net10.0-windows10.0.19041.0`: its platform, and that one's version if it has one.
    let platformOf (framework: string) =
        let m =
            Text.RegularExpressions.Regex.Match(framework, @"^([^-]+)-([A-Za-z]+)([\d.]*)$")

        if m.Success then
            // `10.0.19041` is `10.0.19041.0`.
            let version =
                match m.Groups[3].Value with
                | "" -> None
                | version ->
                    version.Split('.')
                    |> List.ofArray
                    |> List.map (fun part ->
                        match Int32.TryParse part with
                        | true, n -> n
                        | _ -> 0)
                    |> fun parts -> Some(List.truncate 4 (parts @ [ 0; 0; 0; 0 ]))

            Some(m.Groups[1].Value, m.Groups[2].Value, version)
        else
            None

    // NuGet records `net10.0` for a reference's `net10.0-windows` too, which one for that platform uses if there's one, and
    // not for a later version of it.
    let withPlatform (path: string) (framework: string) =
        match platformOf user.Framework with
        | Some(_, platform, version) ->
            let isUsable (own: int list option) =
                match own, version with
                | None, _ -> true
                | Some own, Some version -> own <= version
                // The SDK's default: 7.0 for Windows, and the newest it knows for the others.
                | Some own, None -> not (sameText platform "windows") || own <= [ 7; 0; 0; 0 ]

            facts
            |> List.filter (fun f -> samePath ignoreCase f.Path path)
            |> List.collect _.TargetFrameworks
            |> List.choose (fun candidate ->
                match platformOf candidate with
                | Some(net, on, own) when sameText net framework && sameText on platform && isUsable own ->
                    Some(own, candidate)
                | _ -> None)
            // The nearest.
            |> List.sortByDescending fst
            |> List.tryHead
            |> Option.map snd
            |> Option.defaultValue framework
        | None -> framework

    [
        for path, framework in Map.toList user.References do
            path, withPlatform path framework
    ]

let private sameFramework = sameText

/// The framework that each project to mutate with several is analyzed for, against those that the tests use: its mutants
/// are of the code compiled for the one, and the tests run the others.
let checkAnalysis
    (ignoreCase: bool)
    (settings: Settings)
    (facts: ProjectFacts list)
    (tests: Project list)
    (mutated: ProjectFacts list)
    : Finding list =
    let analysis (settings: Settings) (p: ProjectFacts) =
        Run.analysisFramework (shown settings) settings.TargetFramework p

    let framework (settings: Settings) (p: ProjectFacts) =
        (analysis settings p).Load |> Option.defaultValue p.TargetFramework

    // The frameworks that the tests use a project for.
    let used (settings: Settings) (p: ProjectFacts) =
        tests
        |> List.collect (testedFor settings >> List.collect (uses ignoreCase facts))
        |> List.filter (fun (path, _) -> samePath ignoreCase path p.Path)
        |> List.map snd
        |> List.distinct

    let fits (settings: Settings) (p: ProjectFacts) =
        // One that's built for a single framework has no other to use, whatever name NuGet gives it.
        let isSingle = p.TargetFramework <> "" || p.TargetFrameworks.Length < 2
        let used = used settings p

        isSingle
        || used.IsEmpty
        || used |> List.exists (sameFramework (framework settings p))

    let fitting, misfits = mutated |> List.partition (fits settings)

    // Whether these fit with a framework, for which all the test projects would run too.
    let suits (projects: ProjectFacts list) (framework: string) =
        let asked =
            { settings with
                TargetFramework = Some framework
            }

        tests
        |> List.forall (fun t ->
            not
                (targetFrameworks t.Facts
                 |> Run.testTargets (Some framework)
                 |> Run.testable t.Facts)
                    .IsEmpty)
        && projects
           |> List.forall (fun p ->
               fits asked p
               // The tests can use it for some of their frameworks only.
               && ((used settings p).IsEmpty || not (used asked p).IsEmpty))

    // A run takes one, for all its projects: the best is one that suits them all, then one that's no worse for the others.
    let shared = misfits |> List.collect (used settings) |> List.tryFind (suits mutated)

    let better (p: ProjectFacts) =
        shared
        |> Option.orElseWith (fun () -> used settings p |> List.tryFind (suits (p :: fitting)))

    let needsSeveralRuns = (misfits |> List.choose better |> List.distinct).Length > 1

    let checkedProjects =
        [
            for p in mutated do
                if fits settings p then
                    match (analysis settings p).Note with
                    | Some note -> Choice1Of2(fine (note.Substring "Note: ".Length))
                    | None -> ()
                else
                    Choice2Of2((used settings p, better p), $"{shown settings p.Path} (for {framework settings p})")
        ]

    [
        for found in checkedProjects do
            match found with
            | Choice1Of2 finding -> finding
            | Choice2Of2 _ -> ()

        let others =
            checkedProjects
            |> List.choose (function
                | Choice2Of2 other -> Some other
                | Choice1Of2 _ -> None)
            |> List.groupBy fst

        for (used, better), projects in others do
            let used = String.concat ", " used

            let what =
                $"analyzed for another framework than the tests use, {used}. Mutants in code compiled only for one of them are missing, or count as not covered"

            warning
                (about (List.map snd projects) $"would be {what}." $"would be {what}:")
                [
                    match better with
                    | Some framework when needsSeveralRuns ->
                        let which = if projects.Length = 1 then "it" else "them"

                        $"Pass --target-framework {framework} in a run of its own, with --project for {which}: no framework suits every project."
                    | Some framework ->
                        $"Pass --target-framework {framework}, or set \"targetFramework\" to it in instar.json."
                    | None -> ()
                ]
    ]

/// Whether a run's build of its tests builds a project, by its path: `solution` are the paths of the solution's projects,
/// and `facts` those of all that can be evaluated.
let private isBuiltByTests
    (ignoreCase: bool)
    (settings: Settings)
    (solution: string list)
    (facts: ProjectFacts list)
    : string -> bool =
    let tests =
        if settings.Tests.IsEmpty then
            facts |> List.filter _.IsTestApplication |> List.map _.Path
        else
            facts
            |> List.map _.Path
            |> List.filter (fun path -> solution |> List.contains path)
            |> Run.matching ignoreCase settings.Tests

    isAmong ignoreCase (Run.built ignoreCase facts tests)

/// Why a run stops without a project that can't be evaluated, which it leaves out, if it does.
let private needed
    (ignoreCase: bool)
    (settings: Settings)
    (solution: string list)
    (facts: ProjectFacts list)
    (path: string)
    : string option =
    let paths =
        facts |> List.map _.Path |> List.filter (fun p -> solution |> List.contains p)

    // A pattern that matches no other stops it.
    let isNamedBy (patterns: PathPattern list) =
        solution |> List.contains path
        && patterns
           |> List.exists (fun p ->
               not (Run.matching ignoreCase [ p ] [ path ]).IsEmpty
               && (Run.matching ignoreCase [ p ] paths).IsEmpty)

    if isBuiltByTests ignoreCase settings solution facts path then
        Some "the tests need"
    elif isNamedBy settings.Tests then
        Some "\"tests\" names"
    elif isNamedBy settings.Mutate then
        Some "\"mutate\" names"
    else
        None

/// The projects that MSBuild can't evaluate, wholly (`failed`, each with the error) or for one of their frameworks. One
/// that a run restores or builds stops it. `inScope` are those that `scope` gives.
let checkEvaluated
    (ignoreCase: bool)
    (settings: Settings)
    (solution: string list)
    (facts: ProjectFacts list)
    (inScope: Project list)
    (failed: (string * string) list)
    : Finding list =
    // Whether every test project's restore says that it's one.
    let isKnown = not (inScope |> List.exists (fun p -> isMissing p || isOutdated p))

    let isInSolution (path: string) = solution |> List.contains path
    let isBuilt = isBuiltByTests ignoreCase settings solution facts

    // The projects that the tests use, each with a framework they use it for.
    let used =
        [
            for project in inScope do
                if isBuilt project.Facts.Path then
                    yield! restoredFrameworks project |> List.collect (uses ignoreCase facts)
        ]

    let isUsed (project: ProjectFacts) (framework: string) =
        // A run also analyzes one that it mutates for a framework, whatever the tests use.
        let isMutated =
            project.IsFSharp
            && (settings.Mutate.IsEmpty
                || not (Run.matching ignoreCase settings.Mutate [ project.Path ]).IsEmpty)

        (isMutated
         && (Run.analysisFramework (shown settings) settings.TargetFramework project).Load
            |> Option.exists (sameFramework framework))
        || used
           |> List.exists (fun (path, f) -> samePath ignoreCase path project.Path && sameFramework framework f)

    let matches (patterns: PathPattern list) (path: string) =
        isInSolution path && not (Run.matching ignoreCase patterns [ path ]).IsEmpty

    [
        for path, error in failed do
            let what = $"MSBuild can't evaluate {shown settings path}"

            let need = needed ignoreCase settings solution facts path

            if need.IsSome then
                problem $"{what}, which {need.Value}. {evaluationError error}" []
            elif matches settings.Tests path && not (isTolerated path error) then
                problem $"{what}, so a run can't restore it, and \"tests\" names it. {evaluationError error}" []
            elif settings.Tests.IsEmpty && not (isTolerated path error) then
                problem
                    $"{what}, so a run can't restore the solution. {evaluationError error}"
                    [
                        "Correct the project, or name the test projects to run with \"tests\" or --tests: only they and what they reference are restored."
                    ]
            elif
                (settings.Tests.IsEmpty || matches settings.Tests path)
                && error.Contains("MSB4236", StringComparison.Ordinal)
            then
                warning
                    $"{what}, so a run leaves it out, or stops as it can't restore it: MSBuild isn't consistent in this. {evaluationError error}"
                    []
            elif settings.Tests.IsEmpty && not isKnown then
                warning $"{what}, so a run leaves it out, or stops if the tests need it. {evaluationError error}" []
            else
                warning $"{what}, so a run leaves it out. {evaluationError error}" []

        for f in facts do
            for framework, error in f.Unevaluated do
                let what = $"MSBuild can't evaluate {shown settings f.Path} for {framework}"

                let isRestored (path: string) =
                    not (inScope |> List.exists (fun p -> p.Facts.Path = path && isMissing p))

                if awaitsRestore isRestored (f.Path, error) then
                    warning $"{what}, but it isn't restored, which a run does first. {evaluationError error}" []
                // A test project is built for all its frameworks, a library for those that are used.
                elif f.IsTestApplication && isBuilt f.Path then
                    problem $"{what}, and a run builds it for that too. {evaluationError error}" []
                // One that "mutate" names is analyzed even if no test reaches it.
                elif (isBuilt f.Path || not settings.Mutate.IsEmpty) && isUsed f framework then
                    problem $"{what}, which the run needs. {evaluationError error}" []
                // A restore is for all its frameworks.
                elif (isBuilt f.Path || settings.Tests.IsEmpty) && not (isTolerated f.Path error) then
                    problem $"{what}, so a run can't restore it. {evaluationError error}" []
                elif not isKnown then
                    // Only the restore says which are the tests, and what they use.
                    warning $"{what}, and a run stops if the tests need that. {evaluationError error}" []
                elif isBuilt f.Path then
                    warning $"{what}. The tests don't seem to use that. {evaluationError error}" []
                else
                    warning $"{what}, so any tests it has only there don't run. {evaluationError error}" []
    ]

/// The projects that can't be evaluated before a restore, which a run does first.
let checkAwaiting (settings: Settings) (toRestore: string list) (awaiting: (string * string) list) : Finding list =
    [
        for path, error in awaiting do
            warning
                $"MSBuild can't evaluate {shown settings path}, which doesn't look restored. {evaluationError error}"
                (restoring settings toRestore
                 @ [ "If it says the same after that, correct the import: a run stops." ])
    ]

/// Whether a project can't be evaluated for want of the file that Paket adds to a repository, which `dotnet restore`
/// doesn't bring back: Paket's own restore is what that file runs.
let lacksPaket (error: string) =
    error.Contains("MSB4019", StringComparison.Ordinal)
    && error.Contains("Paket.Restore.targets", StringComparison.OrdinalIgnoreCase)

let private paketIn (tools: (string * string) list) =
    tools
    |> List.tryFind (fun (name, _) -> name.Equals("paket", StringComparison.OrdinalIgnoreCase))
    |> Option.map snd

/// Projects without Paket's file (`lacksPaket`), which a run leaves out. `isNeeded` is whether it then has too few, if
/// that can be told before a restore.
/// `tools` are those of the tool manifests.
let checkPaketTargets
    (settings: Settings)
    (tools: (string * string) list)
    (isNeeded: bool option)
    (paths: string list)
    : Finding list =
    if paths.IsEmpty then
        []
    else
        let missing = "Paket's file .paket/Paket.Restore.targets, which isn't there"
        let names = paths |> List.map (shown settings)

        let steps =
            [
                match paketIn tools with
                | Some _ -> "Run `dotnet tool restore`, then `dotnet paket restore`, which adds it."
                | None -> "Run Paket's restore, which adds it, the way this repository runs Paket."
                "Run `instar doctor` again."
            ]

        [
            match isNeeded with
            | Some true ->
                problem (about names $"imports {missing}, so a run stops." $"import {missing}, so a run stops:") steps
            | None ->
                let stops = "or stops if the tests need"

                warning
                    (about
                        names
                        $"imports {missing}, so a run leaves it out, {stops} it."
                        $"import {missing}, so a run leaves them out, {stops} them:")
                    steps
            | Some false ->
                warning
                    (about
                        names
                        $"imports {missing}, so a run leaves it out."
                        $"import {missing}, so a run leaves them out:")
                    steps
        ]

/// The .NET versions that Paket didn't know at first, each with the first release that does. Its prereleases before that one
/// know it too (tried: 8.0.0-alpha001, 9.0.0-alpha001,
/// 10.0.0-alpha011, 12.0.0-alpha001), so only the first two numbers count.
let private paketLimits = [ 8, "8.0.0"; 9, "9.0.0"; 10, "10.0.1"; 11, "12.0.0" ]

/// The projects with Paket that target a newer .NET than it knows, for which its restore fails, and so a run's.
let checkPaketVersion (settings: Settings) (tools: (string * string) list) (projects: Project list) : Finding list =
    let usesPaket (p: Project) =
        match p.Restored with
        | Ok { Asked = None } -> true
        | _ -> false

    match paketIn tools with
    | None -> []
    | Some paket ->
        let tooOld (framework: string) =
            let net = Text.RegularExpressions.Regex.Match(framework, @"^net(\d+)\.\d")

            paketLimits
            |> List.filter (fun (dotnet, first) ->
                net.Success
                && int net.Groups[1].Value >= dotnet
                && leading first |> Option.exists (fun limit -> isBefore limit paket))
            |> List.tryLast
            |> Option.map (fun (_, first) -> framework, first)

        projects
        |> List.filter usesPaket
        |> List.choose (fun p ->
            targetFrameworks p.Facts
            |> List.map fst
            |> List.choose tooOld
            // The one that needs the newest.
            |> List.sortBy (snd >> leading)
            |> List.tryLast
            |> Option.map (fun needs -> shown settings p.Facts.Path, needs))
        |> List.groupBy snd
        |> List.map (fun ((framework, first), projects) ->
            let what = $"{framework}, which Paket {paket} doesn't know, so its restore fails"

            problem
                (about (List.map fst projects) $"targets {what}." $"target {what}:")
                [
                    $"Update Paket to {first} or later: `dotnet tool update paket`, then `dotnet paket restore`."
                ])

/// For the C# projects of a mixed solution, which Instar doesn't mutate: whether Stryker.NET is there. `tools` are those
/// of the tool manifests, `globals` the user's own, unless they can't be listed.
let checkStryker
    (settings: Settings)
    (tools: Result<(string * string) list, string>)
    (globals: Result<(string * string) list, string>)
    (csharp: string list)
    : Finding list =
    let find =
        Result.defaultValue []
        >> List.tryFind (fun (name: string, _) -> name.Equals("dotnet-stryker", StringComparison.OrdinalIgnoreCase))

    let projects = csharp |> List.map (shown settings) |> listed

    match csharp, find tools |> Option.orElse (find globals) with
    | [], _ -> []
    | _, Some(_, version) -> [ fine $"Stryker.NET {version}, for C# ({projects}): Instar mutates only F#." ]
    | _, None when tools.IsError || globals.IsError ->
        [
            fine
                $"Instar mutates only F#. For C# ({projects}) there's Stryker.NET; whether it's installed can't be told."
        ]
    | _, None ->
        // Not a warning: a run doesn't need it.
        [
            fine
                $"Instar mutates only F#. For C# ({projects}) there's Stryker.NET, which isn't installed: `dotnet tool install dotnet-stryker` adds it."
        ]

/// What `doctor` can say of the command that ranks survivors (`ai.command`).
type RankingCommand =
    /// A setting that it needs is wrong.
    | Misconfigured of error: string
    | NotFound of error: string
    /// Found, and not asked its version, as that runs it.
    | Found of command: string
    | Answered of command: string * version: string
    /// It couldn't say its version.
    | NoAnswer of error: string

/// The command for ranking with AI, which is optional: never a problem, and one that isn't there is nothing to warn of
/// unless instar.json asks for another than the default.
let checkRanking (isDefault: bool) (command: RankingCommand) : Finding =
    match command with
    | Misconfigured error -> warning $"Ranking with AI wouldn't work: {error}." []
    | NotFound error when isDefault -> fine $"Ranking with AI, which is optional, isn't set up: {error}."
    | NotFound error -> warning $"Ranking with AI wouldn't work: {error}." []
    | Found command ->
        fine
            $"Ranking with AI, which is optional, would use {command}. It wasn't asked its version: instar.json names it, or it's inside the repository, and you haven't consented to it."
    | Answered(command, version) -> fine $"Ranking with AI, which is optional, would use {command} ({version})."
    | NoAnswer error -> warning $"Ranking with AI may not work: {error}." []

/// Everything about the projects: `facts` are all the solution's that MSBuild can evaluate, `failed` the others, and
/// `inScope` those that `scope` gives. `isAwaiting` is whether one of the others may be evaluated after a restore.
let checkProjects
    (ignoreCase: bool)
    (settings: Settings)
    (sdk: string)
    (solution: string)
    (facts: ProjectFacts list)
    (failed: string list)
    (isAwaiting: bool)
    (inScope: Project list)
    : Finding list =
    let named =
        Run.matching ignoreCase settings.Tests (facts |> List.map _.Path) |> Set.ofList

    // Those in scope can be outside the solution. A run doesn't choose them, but it restores and builds them.
    let ofSolution =
        let paths = facts |> List.map _.Path |> Set.ofList
        inScope |> List.filter (fun p -> paths.Contains p.Facts.Path)

    let isBuiltFor (roots: string list) =
        isAmong ignoreCase (Run.built ignoreCase (inScope |> List.map _.Facts) roots)

    // A run doesn't restore a project to mutate that the tests named don't reference: it tells little of its mutants anyway.
    let restored =
        if named.IsEmpty then
            inScope
        else
            inScope |> List.filter (_.Facts.Path >> isBuiltFor (List.ofSeq named))

    let platform = checkPlatform settings (fun p -> named.Contains p.Path) ofSolution

    // A pattern that matches only projects that can't be evaluated isn't mistaken: `checkEvaluated` has those.
    let explained =
        [
            for setting, patterns in [ "tests", settings.Tests; "mutate", settings.Mutate ] do
                for pattern in patterns do
                    if not (Run.matching ignoreCase [ pattern ] failed).IsEmpty then
                        unmatched setting pattern
        ]

    let mistaken = mistakes ignoreCase settings facts |> List.except explained

    // `platform` says this of them with the steps to take.
    let isSaid (message: string) =
        List.contains message explained
        || (not platform.IsEmpty && isOffPlatform (platform |> List.collect snd) message)

    // A run restores the packages anew. So what a restore said isn't certain of a project that changed since, nor of one
    // that references it, and can get its packages from it.
    let isUncertain (p: Project) =
        let isReached = isBuiltFor [ p.Facts.Path ]

        inScope
        |> List.exists (fun other -> isOutdated other && isReached other.Facts.Path)

    // One of these can turn out to be a test project, and then the others aren't needed.
    let mayBecomeTests (p: Project) =
        let isReached = isBuiltFor [ p.Facts.Path ]

        (settings.Tests.IsEmpty || named.Contains p.Facts.Path)
        && isUncertain p
        && (p.Facts.IsTestProject
            || restoredFrameworks p
               |> List.exists (_.Packages >> frameworksIn >> List.isEmpty >> not)
            || inScope
               |> List.exists (fun other -> isOutdated other && isReached other.Facts.Path && asksForTests other))

    let areTestsUncertain = isAwaiting || ofSolution |> List.exists mayBecomeTests

    let asUncertain (isUncertain: bool) (finding: Finding) =
        if finding.Level = Problem && isUncertain then
            { finding with Level = Warning }
        else
            finding

    let applications =
        ofSolution
        |> List.filter (fun p ->
            p.Facts.IsTestApplication
            && (settings.Tests.IsEmpty || named.Contains p.Facts.Path))

    // What a run would choose can't be told while a project may turn out to be a test project. The last of these are
    // the findings that don't depend on the packages restored.
    let tests, selected, certain =
        if isAwaiting || restored |> List.exists isMissing then
            applications, [], []
        else
            let asWarning (note: string) =
                warning (if note.StartsWith "Note: " then note.Substring 6 else note) []

            match select ignoreCase settings facts with
            | Error problems ->
                applications,
                [
                    for p in problems do
                        if isSaid p || List.contains p mistaken then ()
                        elif p.StartsWith "Note: " then asWarning p
                        else problem p []
                ],
                []
            | Ok selection ->
                let selectedTests =
                    applications
                    |> List.filter (fun p -> selection.Tests |> List.exists (fun t -> t.Path = p.Facts.Path))

                let names (ps: ProjectFacts list) =
                    ps
                    |> List.map (_.Path >> Path.GetFileNameWithoutExtension)
                    |> String.concat ", "

                selectedTests,
                [
                    fine $"A run tests with {names selection.Tests}, and mutates {names selection.Mutate}."

                    for note in selection.Notes do
                        if not (isSaid note) then
                            asWarning note

                    yield!
                        checkAnalysis ignoreCase settings (inScope |> List.map _.Facts) selectedTests selection.Mutate

                    let isReached = isBuiltFor (selection.Tests |> List.map _.Path)

                    match selection.Mutate |> List.filter (_.Path >> isReached >> not) with
                    | [] -> ()
                    | unreached ->
                        warning
                            $"No test project of the run references {names unreached}, so its mutants count as not covered."
                            [
                                "Name test projects that do with \"tests\" or --tests, or leave it out of \"mutate\"."
                            ]

                    for p in inScope do
                        match p.Unlisted with
                        | Some listed when
                            selection.Tests @ selection.Mutate
                            |> List.exists (fun chosen -> chosen.Path = p.Facts.Path)
                            ->
                            warning (Run.unlistedNote settings.Configuration (shown settings p.Facts.Path) listed) []
                        | _ -> ()
                ],
                [
                    let sources =
                        inScope
                        |> List.filter (fun p ->
                            selection.Mutate |> List.exists (fun chosen -> chosen.Path = p.Facts.Path))
                        |> List.map _.Sources

                    if sources |> List.forall _.IsSome then
                        let files = sources |> List.collect Option.get

                        match Run.unmatchedFile ignoreCase settings.MutateFiles files with
                        // Not a problem for certain: what a target adds while building isn't among these.
                        | Some p ->
                            warning
                                $"{p}, so a run stops, unless a target in the project adds it."
                                [ "Correct the path or pattern, if it's mistaken." ]
                        | None when
                            not files.IsEmpty
                            && not (files |> List.exists (Run.isFileWanted ignoreCase settings))
                            ->
                            warning
                                "\"mutate\" and \"exclude\" filter out every source file, so a run stops, unless a target in a project adds one."
                                [ "Correct them in instar.json, or on the command line." ]
                        | None -> ()

                    match Run.checkNames ignoreCase facts selection.Tests with
                    | Ok() -> ()
                    | Error problems ->
                        for p in problems do
                            problem p [ "Rename one of the projects, or leave one out of the run." ]
                ]

    [
        yield! checkTargets settings sdk (inScope |> List.map _.Facts)
        yield! checkRestored settings sdk (filesToRestore ignoreCase settings solution facts failed) restored

        for p in mistaken do
            problem p []

        yield! checkTargetFramework settings tests
        yield! certain

        for finding, names in platform do
            let areUncertain =
                inScope
                |> List.filter (fun p -> names |> List.contains (shown settings p.Facts.Path))
                |> List.forall isUncertain

            asUncertain (areUncertain || (settings.Tests.IsEmpty && areTestsUncertain)) finding

        for p in tests do
            yield!
                checkFrameworks settings [ p ] @ checkEntryPoints settings [ p ]
                |> List.map (asUncertain (isUncertain p))

        yield! selected |> List.map (asUncertain areTestsUncertain)
    ]

// ---- Reading them ----

/// The global.json for a folder, the nearest one up from it, with what's wrong with it if it isn't a JSON object.
let private badGlobalJson (folder: string) : (string * string) option =
    let rec nearest (folder: string) =
        match folder with
        | null -> None
        | _ when File.Exists(Path.Combine(folder, "global.json")) -> Some(Path.Combine(folder, "global.json"))
        | _ -> nearest (Path.GetDirectoryName folder)

    nearest folder
    |> Option.bind (fun file ->
        try
            let options =
                Text.Json.JsonDocumentOptions(
                    CommentHandling = Text.Json.JsonCommentHandling.Skip,
                    AllowTrailingCommas = true
                )

            use document = Text.Json.JsonDocument.Parse(File.ReadAllText file, options)

            if document.RootElement.ValueKind = Text.Json.JsonValueKind.Object then
                None
            else
                Some(file, "it isn't a JSON object.")
        with
        | :? Text.Json.JsonException
        | :? IOException
        | :? UnauthorizedAccessException as e -> Some(file, e.Message))

let private readSdk (folder: string) : Sdk =
    try
        match badGlobalJson folder, Dotnet.sdkVersion folder with
        | Some bad, _ -> BadGlobalJson bad
        | None, Ok version -> Uses version
        | None, Error e -> NoneUsable(e, Dotnet.installedSdks folder)
    with :? ComponentModel.Win32Exception ->
        NoDotnet

/// A few evaluations at once, in the order given.
let private each (f: 'a -> 'b) (items: 'a list) : 'b list =
    items
    |> List.map (fun item -> async { return f item })
    |> fun jobs -> Async.Parallel(jobs, max 1 (Environment.ProcessorCount / 2))
    |> Async.RunSynchronously
    |> List.ofArray

/// The project's own source files, for the framework that a run analyzes it for.
let private sources (settings: Settings) (globals: (string * string) list) (facts: ProjectFacts) =
    let root = settings.WorkingDirectory

    let framework =
        (Run.analysisFramework (shown settings) settings.TargetFramework facts).Load
        |> Option.map (fun framework -> "TargetFramework", framework)
        |> Option.toList

    Msbuild.query root (globals @ framework) facts.Path [ "TargetFramework" ] Msbuild.sourceItems
    |> Result.map (fun e ->
        Msbuild.sources e
        |> List.map (fun (item, _) -> item["FullPath"])
        |> List.filter (Projects.isUserSource (Run.ignoreCaseIn root) root [ settings.Output ]))
    |> Result.toOption

/// The `[<EntryPoint>]` that an F# test project has of its own, for each framework.
let private ownEntryPoints (project: Project) : OwnEntryPoint list =
    if not (project.Facts.IsFSharp && project.Facts.IsTestApplication) then
        []
    else
        [
            for f in restoredFrameworks project do
                let symbols = f.EntryPoint.Symbols @ EntryPoints.frameworkSymbols f.Framework

                let found =
                    f.EntryPoint.Sources
                    |> List.tryPick (fun (file, isLate) ->
                        // One that isn't there, or can't be read, is the build's to report.
                        let text =
                            try
                                File.ReadAllText file
                            with
                            | :? IOException
                            | :? UnauthorizedAccessException -> ""

                        EntryPoints.find symbols file text
                        |> Option.map (fun line ->
                            {
                                Framework = f.Framework
                                File = file
                                Line = line
                                IsLate = isLate
                            }))

                yield! Option.toList found
        ]

/// The properties a run builds with, for the restore it left in Instar's folder, if it did.
let private runsProperties (settings: Settings) : (string * string) list option =
    let build: InstrumentedBuild.Settings =
        {
            Root = settings.WorkingDirectory
            Output = settings.Output
            Projects = []
            Configuration = settings.Configuration
            Timeout = TimeSpan.Zero // nothing is built
        }

    if Directory.Exists(InstrumentedBuild.artifactsPath build) then
        Some(InstrumentedBuild.globalProperties build)
    else
        None

/// A project with its restore: the user's own, in the project's `obj`, or if that's missing or outdated, the one a run
/// left in Instar's folder.
let private readProject
    (settings: Settings)
    (own: (string * string) list)
    (runs: (string * string) list option)
    (facts: ProjectFacts)
    : Project =
    let root = settings.WorkingDirectory

    let users =
        {
            Facts = facts
            Restored = Restored.read root own facts
            // An evaluation that fails is found already.
            Unlisted =
                Run.unlisted settings.Configuration root own facts.Path
                |> Result.defaultValue None
            Sources =
                if settings.MutateFiles.IsEmpty && settings.Exclude.IsEmpty then
                    None
                else
                    sources settings own facts
            EntryPoints = []
        }

    let isCurrent (p: Project) =
        match p.Restored with
        | Ok r -> r.State = Restored.Current
        | Error _ -> false

    let read =
        match runs with
        | None -> users
        | _ when isCurrent users -> users
        | Some globals ->
            match Solution.facts root globals facts.Path with
            | Error _ -> users
            | Ok facts ->
                let runs =
                    { users with
                        Facts = facts
                        Restored = Restored.read root globals facts
                    }

                if isCurrent runs || (isMissing users && not (isMissing runs)) then
                    runs
                else
                    users

    { read with
        EntryPoints = ownEntryPoints read
    }

/// The projects outside the solution that these reference, directly or not, each as `evaluate` gives it: a run restores
/// and builds them too. `known` are the solution's.
let rec private outside
    (ignoreCase: bool)
    (evaluate: string -> Result<ProjectFacts, string>)
    (known: string list)
    (projects: ProjectFacts list)
    : (string * Result<ProjectFacts, string>) list =
    let key (path: string) =
        if ignoreCase then path.ToLowerInvariant() else path

    let isKnown = known |> List.map key |> Set.ofList

    let others =
        projects
        |> List.collect _.References
        |> List.distinctBy key
        // MSBuild only warns of one that isn't there.
        |> List.filter (fun path -> not (isKnown.Contains(key path)) && File.Exists path)

    if others.IsEmpty then
        []
    else
        let read = others |> each (fun p -> p, evaluate p)

        read
        @ outside ignoreCase evaluate (others @ known) (read |> List.choose (snd >> Result.toOption))

let private readAndCheckProjects (settings: Settings) (sdk: string) (solution: string) : Finding list =
    let root = settings.WorkingDirectory
    let ignoreCase = Run.ignoreCaseIn root

    match Solution.projects solution with
    | Error e -> [ problem e [] ]
    | Ok paths ->
        let own = [ "Configuration", settings.Configuration ]
        let runs = runsProperties settings

        let evaluate (path: string) =
            match Solution.facts root own path, runs with
            | Error e, Some globals ->
                // It may import a file that only the run's restore gave.
                Solution.facts root globals path |> Result.mapError (fun _ -> e)
            | facts, _ -> facts

        let ofRead (read: (string * Result<ProjectFacts, string>) list) =
            read |> List.choose (snd >> Result.toOption),
            read
            |> List.choose (function
                | path, Error e -> Some(path, e)
                | _ -> None)

        let facts, failed = paths |> each (fun p -> p, evaluate p) |> ofRead
        let othersFacts, othersFailed = facts |> outside ignoreCase evaluate paths |> ofRead
        let unevaluated = failed @ othersFailed

        let inScope =
            scope ignoreCase settings paths (facts @ othersFacts)
            |> each (readProject settings own runs)

        // Those in scope have the facts of the restore they were read from.
        let asRestored =
            List.map (fun (f: ProjectFacts) ->
                inScope
                |> List.tryFind (fun p -> p.Facts.Path = f.Path)
                |> Option.map _.Facts
                |> Option.defaultValue f)

        let facts = asRestored facts
        let all = facts @ asRestored othersFacts

        // MSBuild can't say where the restore of these is: beside the project, with UseArtifactsOutput in a folder above, or
        // where a run leaves it.
        let isRestored (path: string) =
            let rec above (folder: string) =
                match folder with
                | null -> []
                | _ -> folder :: above (Path.GetDirectoryName folder)

            let folder = Path.GetDirectoryName path
            let name = Path.GetFileNameWithoutExtension path

            Path.Combine(folder, "obj")
            :: Path.Combine(settings.Output, "build", "obj", name)
            :: (above folder |> List.map (fun f -> Path.Combine(f, "artifacts", "obj", name)))
            |> List.exists (fun f -> File.Exists(Path.Combine(f, "project.assets.json")))

        // Whether the repository's `.paket` has a file, if there is one: the nearest, from the solution's folder up.
        let inPaketFolder (file: string) =
            let rec from (folder: string) =
                match folder with
                | null -> false
                | _ when Directory.Exists(Path.Combine(folder, ".paket")) ->
                    File.Exists(Path.Combine(folder, ".paket", file))
                | _ -> from (Path.GetDirectoryName folder)

            from root

        // With the file there, the project imports it by a wrong path, which MSBuild's error has.
        let withoutPaket, others =
            unevaluated
            |> List.partition (fun (path, error) ->
                isInScope ignoreCase settings paths all path
                && lacksPaket error
                && not (inPaketFolder "Paket.Restore.targets"))

        let awaiting, broken =
            others
            |> List.partition (fun (path, error) ->
                isInScope ignoreCase settings paths all path
                && awaitsRestore isRestored (path, error))

        let failed = List.map fst failed

        let isFSharp =
            facts |> List.exists _.IsFSharp
            || failed
               |> List.exists (fun path -> path.EndsWith(".fsproj", StringComparison.OrdinalIgnoreCase))

        let toRestore = filesToRestore ignoreCase settings solution facts failed

        let csharp =
            facts
            |> List.filter (fun f ->
                f.Path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
                && not f.IsTestProject)
            |> List.map _.Path

        let usesPaket =
            not withoutPaket.IsEmpty
            || inScope
               |> List.exists (fun p ->
                   match p.Restored with
                   | Ok r -> r.Asked.IsNone
                   | Error _ -> false)

        // Each takes a moment. A manifest that can't be read is an error for whoever uses the tools: a run with Paket.
        let tools =
            if usesPaket || not csharp.IsEmpty then
                Dotnet.tools root false
            else
                Ok []

        let localTools = tools |> Result.defaultValue []

        // Paket before 12 runs one that's installed as a file rather than the manifests' tool, so which it is isn't told.
        let hasPaketFile =
            [ "paket"; "paket.exe"; "../paket"; "../paket.exe" ]
            |> List.exists inPaketFolder

        // A restore can show that one of these is a test project, which a run does first.
        let maybeTests =
            inScope
            |> List.filter (fun p -> (isMissing p || isOutdated p) && asksForTests p)

        let hasTests = facts |> List.exists _.IsTestApplication || not maybeTests.IsEmpty
        // Known, but not on the platform: that's what stops a run, whatever the projects without Paket's file are.
        let hasOthers = inScope |> List.exists _.Facts.IsTestProject

        let isPaketNeeded =
            // One of those awaiting a restore can be a test project too.
            not (hasTests || hasOthers || not awaiting.IsEmpty)
            || withoutPaket
               |> List.exists (fst >> needed ignoreCase settings paths all >> Option.isSome)

        let mayNeedPaket =
            not hasTests
            || maybeTests
               |> List.exists (fun p ->
                   let isBuilt = isAmong ignoreCase (Run.built ignoreCase all [ p.Facts.Path ])
                   withoutPaket |> List.exists (fst >> isBuilt))

        if not isFSharp then
            // Nothing else matters then, least of all how to move the tests.
            [ problem "The solution has no F# projects, and Instar mutates only F#." [] ]
        else
            [
                yield! checkEvaluated ignoreCase settings paths all inScope broken
                yield! checkAwaiting settings toRestore awaiting

                match tools with
                | Error e -> warning $"The repository's .NET tools can't be listed. {e}" []
                | Ok _ -> ()

                yield!
                    checkPaketTargets
                        settings
                        localTools
                        (if isPaketNeeded then Some true
                         elif mayNeedPaket then None
                         else Some false)
                        (List.map fst withoutPaket)

                yield!
                    inScope
                    // With "tests", a run restores only what those need.
                    |> List.filter (fun p ->
                        settings.Tests.IsEmpty
                        || isBuiltByTests ignoreCase settings paths all p.Facts.Path)
                    |> checkPaketVersion settings (if hasPaketFile then [] else localTools)

                yield! checkConfiguration settings (Solution.configurations solution)

                yield!
                    checkProjects
                        ignoreCase
                        settings
                        sdk
                        solution
                        facts
                        failed
                        // Without those that lack Paket's file, a run chooses among the others, unless it needs them.
                        (not awaiting.IsEmpty || (isPaketNeeded && not withoutPaket.IsEmpty))
                        inScope

                if not csharp.IsEmpty then
                    yield! checkStryker settings tools (Dotnet.tools root true) csharp
            ]

/// Whether the system passes through `folder`, a physical path, on its way to a file. A link in the folder is enough,
/// even one that leads out of it again: whoever wrote the folder decides where to.
let internal leadsThrough (folder: string) (file: string) : bool =
    let inside =
        // A root ends in one already.
        if Path.EndsInDirectorySeparator folder then
            folder
        else
            folder + string Path.DirectorySeparatorChar

    let parts (path: string) =
        path
            .Substring(Path.GetPathRoot(path).Length)
            .Split(
                [| Path.DirectorySeparatorChar; Path.AltDirectorySeparatorChar |],
                StringSplitOptions.RemoveEmptyEntries
            )
        |> List.ofArray

    let link (path: string) =
        try
            FileInfo(path).LinkTarget |> Option.ofObj
        with
        | :? IOException
        | :? UnauthorizedAccessException -> None

    // `current` has no links left in it. `links` is how many more to follow: they can go round.
    let rec walk (links: int) (current: string) (rest: string list) =
        match rest with
        | [] -> false
        | "." :: rest -> walk links current rest
        | ".." :: rest -> walk links (Path.GetFullPath(Path.Combine(current, ".."))) rest
        | part :: rest ->
            let next = Path.Combine(current, part)

            next.StartsWith(inside, StringComparison.OrdinalIgnoreCase)
            || match link next with
               | None -> walk links next rest
               | Some _ when links = 0 -> false
               | Some target ->
                   let from =
                       if Path.IsPathRooted target then
                           Path.GetPathRoot target
                       else
                           current

                   walk (links - 1) from (parts target @ rest)

    let file = Path.GetFullPath file
    walk 40 (Path.GetPathRoot file) (parts file)

/// The repository's root and those of the checkouts it belongs to. A submodule or a worktree has a file for `.git`, which
/// names a folder in the main one's: a worktree can be anywhere, and a submodule is in the folders above too.
let rec internal enclosing (repository: string) : string list =
    let file = Path.Combine(repository, ".git")

    let main =
        try
            if File.Exists file then
                let named = (File.ReadAllText file).Replace("gitdir:", "").Trim()

                Path.GetFullPath(named, repository)
                |> List.unfold (fun folder ->
                    match Path.GetDirectoryName folder with
                    | null -> None
                    | parent -> Some((folder, parent), parent))
                |> List.tryPick (fun (folder, parent) ->
                    if Path.GetFileName folder = ".git" then
                        Some(Paths.physical parent)
                    else
                        None)
            else
                None
        with
        | :? IOException
        | :? UnauthorizedAccessException
        | :? ArgumentException -> None

    [
        repository
        yield! Option.toList main

        match Path.GetDirectoryName repository with
        | null -> ()
        | parent when File.Exists file ->
            let outer = Consent.repositoryRoot parent

            // Without one it gives the folder itself.
            if Path.Exists(Path.Combine(outer, ".git")) then
                yield! enclosing outer
        | _ -> ()
    ]
    |> List.distinct

/// The command that ranks survivors, asked its version if that needs no consent (M4 decision D2). Only `claude`, found on
/// PATH, does: instar.json comes with a clone, and can name any program, by its path or as one on PATH that takes
/// `--version` for something else. So does a program inside the repository.
let private readRanking (world: Rank.World) (settings: Settings) (interrupt: CancellationToken) : RankingCommand =
    let world =
        { world with
            Machine =
                { world.Machine with
                    Run =
                        fun program arguments folder input limit _ ->
                            world.Machine.Run program arguments folder input limit interrupt
                }
        }

    let provider = Rank.provider world settings
    let repository = Consent.repositoryRoot settings.WorkingDirectory

    let hasConsent (command: string) =
        world.ConsentFolder()
        |> Result.bind (fun folder ->
            (Consent.store folder).Has
                {
                    Repository = repository
                    Command = command
                })
        |> Result.defaultValue false

    match Claude.validate (Rank.claudeSettings settings), provider.Locate() with
    | Error e, _ -> Misconfigured e
    | _, Error e -> NotFound e
    | _, Ok command when
        (settings.Ai.Command <> DefaultCommand
         || enclosing repository |> List.exists (fun folder -> leadsThrough folder command))
        && not (hasConsent command)
        ->
        Found command
    | _, Ok _ ->
        match provider.Check() with
        | Ok available -> Answered(available.Command, available.Version)
        | Error e -> NoAnswer e

// ---- The command ----

/// A finding as the console shows it.
let internal render (finding: Finding) : string list =
    let label =
        match finding.Level with
        | Fine -> "ok       "
        | Warning -> "warning  "
        | Problem -> "problem  "

    let indent = String(' ', label.Length)

    [
        match finding.Text.Split('\n') |> List.ofArray |> List.map _.TrimEnd() with
        | first :: rest ->
            label + first
            yield! rest |> List.map (fun line -> indent + line)
        | [] -> label

        match finding.Fix with
        | [] -> ()
        | [ step ] -> $"{indent}Fix: {step}"
        | steps ->
            $"{indent}Fix:"
            yield! steps |> List.mapi (fun i step -> $"{indent}  {i + 1}. {step}")
    ]

/// `run` is the command that would work, if anything does: with --full where the changed code can't be found.
let internal summary (run: string) (findings: Finding list) =
    let count (level: Level) (noun: string) =
        match findings |> List.filter (fun f -> f.Level = level) |> List.length with
        | 0 -> None
        | 1 -> Some $"1 {noun}"
        | n -> Some $"{n} {noun}s"

    match count Problem "problem", count Warning "warning" with
    | None, None -> $"Nothing found that would stop `{run}`."
    | None, Some warnings -> $"Nothing found that would stop `{run}`: {warnings}."
    | Some problems, None -> $"{problems} would stop `{run}`."
    | Some problems, Some warnings -> $"{problems} would stop `{run}`, and {warnings}."

/// Runs `instar doctor` in `workingDirectory`, whose settings loaded or didn't, writing what it finds to `out`. `world` is
/// the ranking's, to find its command. Returns
/// the exit code: 4 if a problem would stop a run. It builds, restores and sends nothing, but MSBuild itself, to read a
/// project whose SDK is a package (`Sdk="MSTest.Sdk/3.9.3"`), downloads that if it isn't in the user's package folder.
let run
    (world: Rank.World)
    (version: string)
    (workingDirectory: string)
    (settings: Result<Settings, string list>)
    (interrupt: CancellationToken)
    (out: TextWriter)
    (err: TextWriter)
    : int =
    // Written as they're found: the projects take a few seconds.
    let report (findings: Finding list) =
        // A terminal sends Ctrl+C to the command that failed too, perhaps before Instar has seen it.
        if interrupt.CanBeCanceled && findings |> List.exists (fun f -> f.Level = Problem) then
            interrupt.WaitHandle.WaitOne Run.interruptWait |> ignore

        interrupt.ThrowIfCancellationRequested()
        findings |> List.collect render |> List.iter out.WriteLine
        findings

    let check () =
        out.WriteLine $"Instar {version.Split('+')[0]}"
        let sdk = readSdk workingDirectory
        let sdkFound = report [ checkSdk sdk ]

        let solution = Solution.find workingDirectory

        let solutionFound =
            report
                [
                    match solution with
                    | Ok file -> fine $"Solution: {Path.GetFileName file}"
                    | Error e -> problem e []
                ]

        let unchanged =
            match settings with
            | Ok s ->
                match Changes.findBase workingDirectory s.Since with
                | Ok _ -> None
                | Error problem -> Some(changedCode s problem)
            | Error _ -> None

        let settingsFound =
            report
                [
                    match settings with
                    | Error problems ->
                        for p in problems do
                            problem p []
                    | Ok s ->
                        match s.ConfigFile with
                        | Some file -> fine $"Settings: {shown s file}"
                        | None -> fine $"Settings: no {DefaultConfigFile}, so the defaults"

                        yield! Option.toList unchanged
                ]

        let projectsFound =
            report (
                match sdk, solution, settings with
                | Uses version, Ok solution, Ok settings when canAsk sdk ->
                    readAndCheckProjects settings version solution
                | _ ->
                    [
                        warning
                            "The projects weren't checked: that needs the SDK, the solution and the settings."
                            [ "Correct the problems above, then run `instar doctor` again." ]
                    ]
            )

        let rankingFound =
            report
                [
                    match settings with
                    | Ok s -> checkRanking (s.Ai.Command = DefaultCommand) (readRanking world s interrupt)
                    | Error _ -> ()
                ]

        let run =
            if unchanged.IsSome then
                "instar run --full"
            else
                "instar run"

        run, sdkFound @ solutionFound @ settingsFound @ projectsFound @ rankingFound

    try
        let run, findings = Dotnet.stoppable interrupt (fun () -> Dotnet.reading check)
        out.WriteLine()
        out.WriteLine(summary run findings)

        if findings |> List.exists (fun f -> f.Level = Problem) then
            ExitCode.CannotRun
        else
            ExitCode.Success
    with
    | _ when interrupt.IsCancellationRequested ->
        err.WriteLine "Interrupted."
        ExitCode.Interrupted
    | e ->
        err.WriteLine $"ERROR: Instar failed unexpectedly: {e}"
        ExitCode.CannotRun
