module Instar.Config.Tests.DiscoveryTests

open Xunit
open Instar.Config.Discovery
open Instar.Config.Settings

// Full and with / separators on every OS (on Windows, /repo becomes C:/repo).
let private root = System.IO.Path.GetFullPath("/repo").Replace('\\', '/')

let private project path isFSharp isTest references =
    {
        Path = $"{root}/{path}"
        IsFSharp = isFSharp
        IsTestProject = isTest
        IsTestApplication = isTest
        TestFrameworks = []
        Unevaluated = []
        TargetFramework = "net10.0"
        TargetFrameworks = []
        References = references |> List.map (fun r -> $"{root}/{r}")
    }

// A solution like the acceptance repositories: an F# library and a C# helper, referenced by two test projects; a
// sample app nobody tests; a test project that isn't on Microsoft.Testing.Platform.
let private core = project "src/Core/Core.fsproj" true false []
let private helper = project "src/Helper/Helper.csproj" false false []

let private sample =
    project "samples/App/App.fsproj" true false [ "src/Core/Core.fsproj" ]

let private unit =
    project "tests/Unit/Unit.fsproj" true true [ "src/Core/Core.fsproj"; "src/Helper/Helper.csproj" ]

let private props =
    project "tests/Props/Props.fsproj" true true [ "src/Core/Core.fsproj" ]

let private legacy =
    { project "tests/Legacy/Legacy.fsproj" true false [ "src/Core/Core.fsproj" ] with
        IsTestProject = true
    }

let private solution = [ core; helper; sample; unit; props; legacy ]

let private settings mutate tests =
    match
        merge
            root
            None
            Instar.Config.ConfigFile.empty
            { noCommandLineSettings with
                Projects = mutate
                Tests = tests
            }
    with
    | Ok s -> s
    | Error e -> failwith $"%A{e}"

let private names (ps: ProjectFacts list) =
    ps |> List.map (fun p -> System.IO.Path.GetFileNameWithoutExtension p.Path)

[<Fact>]
let ``by default: every MTP test project, and the F# projects they reach`` () =
    match select false (settings [] []) solution with
    | Ok s ->
        Assert.Equal<string list>([ "Props"; "Unit" ], names s.Tests)
        Assert.Equal<string list>([ "Core" ], names s.Mutate) // not the C# helper, not the untested sample
        let note = Assert.Single s.Notes // the VSTest project's tests don't run
        Assert.StartsWith("Note: tests/Legacy/Legacy.fsproj is marked as a test project but isn't on", note)
    | Error e -> failwith $"%A{e}"

[<Fact>]
let ``projects reached through other projects are mutated, whatever language the link is in`` () =
    // tests/Api -> src/Api -> src/Domain -> src/Shared, and tests/Api -> src/Interop (C#) -> src/Legacy (F#).
    let shared = project "src/Shared/Shared.fsproj" true false []

    let domain =
        project "src/Domain/Domain.fsproj" true false [ "src/Shared/Shared.fsproj" ]

    let api = project "src/Api/Api.fsproj" true false [ "src/Domain/Domain.fsproj" ]
    let legacy = project "src/Legacy/Legacy.fsproj" true false []

    let interop =
        project "src/Interop/Interop.csproj" false false [ "src/Legacy/Legacy.fsproj" ]

    let tests =
        project "tests/Api/Api.Tests.fsproj" true true [ "src/Api/Api.fsproj"; "src/Interop/Interop.csproj" ]

    // Untested: reached only from a project no test reaches.
    let tool =
        project "tools/Tool/Tool.fsproj" true false [ "src/Domain/Domain.fsproj" ]
    // Outside the solution: not known, so neither mutated nor followed.
    let outside =
        { domain with
            References = [ $"{root}/src/Shared/Shared.fsproj"; $"{root}/../other/Lib.fsproj" ]
        }

    match select false (settings [] []) [ shared; outside; api; legacy; interop; tests; tool ] with
    | Ok s ->
        Assert.Equal<string list>([ "Api.Tests" ], names s.Tests)
        Assert.Equal<string list>([ "Api"; "Domain"; "Legacy"; "Shared" ], names s.Mutate)
    | Error e -> failwith $"%A{e}"

[<Fact>]
let ``a test project reached from another is run, not mutated`` () =
    let helpers =
        project "tests/Helpers/Helpers.fsproj" true true [ "src/Core/Core.fsproj" ]

    let main =
        project "tests/Main/Main.fsproj" true true [ "tests/Helpers/Helpers.fsproj" ]

    match select false (settings [] []) [ core; helpers; main ] with
    | Ok s ->
        Assert.Equal<string list>([ "Helpers"; "Main" ], names s.Tests)
        Assert.Equal<string list>([ "Core" ], names s.Mutate)
    | Error e -> failwith $"%A{e}"

[<Fact>]
let ``a project marked as a test project is mutated only when named, and that's said`` () =
    let main =
        project "tests/Main/Main.fsproj" true true [ "tests/Legacy/Legacy.fsproj" ]

    let notMutated =
        "Note: tests/Legacy/Legacy.fsproj isn't mutated, as it's marked as a test project (IsTestProject): \"mutate\" can name it."

    // Said whether the test projects are chosen or found; when found, its own tests get a note too.
    for tests, notes in [ [ "tests/Main/*.fsproj" ], 1; [], 2 ] do
        match select false (settings [] tests) [ core; legacy; main ] with
        | Ok s ->
            Assert.Equal<string list>([ "Main" ], names s.Tests)
            Assert.Equal<string list>([ "Core" ], names s.Mutate)
            Assert.Equal(notes, s.Notes.Length)
            Assert.Contains(notMutated, s.Notes)
        | Error e -> failwith $"%A{e}"

    // With nothing else to mutate, it's part of why the run stops.
    let alone = { legacy with References = [] }

    match select false (settings [] [ "tests/Main/*.fsproj" ]) [ alone; main ] with
    | Error [ problem; note ] ->
        Assert.StartsWith("no F# projects to mutate", problem)
        Assert.Equal(notMutated, note)
    | other -> failwith $"%A{other}"

    match select false (settings [ "tests/Legacy/*.fsproj" ] []) solution with
    | Ok s -> Assert.Equal<string list>([ "Legacy" ], names s.Mutate)
    | Error e -> failwith $"%A{e}"

    // Naming source files alone keeps it: they may be its files.
    match select false (settings [ "tests/Legacy/**" ] [ "tests/Main/*.fsproj" ]) [ core; legacy; main ] with
    | Ok s ->
        Assert.Equal<string list>([ "Core"; "Legacy" ], names s.Mutate)
        Assert.Empty s.Notes
    | Error e -> failwith $"%A{e}"

/// A test project for net9.0 and net10.0, on Microsoft.Testing.Platform for those given.
let private several name testFrameworks =
    { project $"tests/{name}/{name}.fsproj" true true [ "src/Core/Core.fsproj" ] with
        TargetFramework = ""
        TargetFrameworks = [ "net9.0"; "net10.0" ]
        TestFrameworks = testFrameworks
    }

[<Fact>]
let ``--target-framework leaves out a test project that is no test application for it`` () =
    let both = several "Both" [ "net9.0"; "net10.0" ]
    let one = several "One" [ "net10.0" ]

    let wanting framework tests =
        { settings [] tests with
            TargetFramework = framework
        }

    let problem =
        "tests/One/One.fsproj isn't a Microsoft.Testing.Platform test application for NET9.0 (it is for net10.0)"

    // Beside another that is, with a note; alone or named, it's a problem.
    match select false (wanting (Some "NET9.0") []) [ core; both; one ] with
    | Ok s ->
        Assert.Equal<string list>([ "Both" ], names s.Tests)
        Assert.Equal<string list>([ $"Note: {problem}, so its tests don't run." ], s.Notes)
    | Error e -> failwith $"%A{e}"

    Assert.Equal(Error [ problem ], select false (wanting (Some "NET9.0") []) [ core; one ])

    Assert.Equal(
        Error [ $"tests: {problem}" ],
        select false (wanting (Some "NET9.0") [ "tests/**/*.fsproj" ]) [ core; both; one ]
    )

    // The framework it is one for, and one it doesn't list at all (which stops the run later, as for any project).
    for framework in [ "net10.0"; "net8.0" ] do
        match select false (wanting (Some framework) []) [ core; both; one ] with
        | Ok s ->
            Assert.Equal<string list>([ "Both"; "One" ], names s.Tests)
            Assert.Empty s.Notes
        | Error e -> failwith $"%A{e}"

    // Without the option it runs where it can, and says where it doesn't.
    match select false (wanting None []) [ core; both; one ] with
    | Ok s ->
        Assert.Equal<string list>([ "Both"; "One" ], names s.Tests)

        Assert.Contains(
            "One.fsproj isn't a Microsoft.Testing.Platform test application for net9.0,",
            Assert.Single s.Notes
        )
    | Error e -> failwith $"%A{e}"

[<Fact>]
let ``patterns choose projects instead`` () =
    match select false (settings [ "samples/**/*.fsproj" ] [ "tests/Unit/*.fsproj" ]) solution with
    | Ok s ->
        Assert.Empty s.Notes // the tests were chosen: nothing to say of the others
        Assert.Equal<string list>([ "Unit" ], names s.Tests)
        Assert.Equal<string list>([ "App" ], names s.Mutate)
    | Error e -> failwith $"%A{e}"

[<Fact>]
let ``patterns that match nothing, or the wrong kind of project, are reported together`` () =
    match
        select
            false
            (settings [ "src/Nope.fsproj"; "src/Helper/*.csproj"; "tests/Unit/*.fsproj" ] [ "tests/Legacy/*.fsproj" ])
            solution
    with
    | Error problems ->
        Assert.Equal<string list>(
            [
                "tests: tests/Legacy/Legacy.fsproj isn't a Microsoft.Testing.Platform test application"
                "mutate: \"src/Nope.fsproj\" matches no project in the solution"
                "mutate: src/Helper/Helper.csproj isn't an F# project (for C#, use Stryker.NET)"
                "mutate: tests/Unit/Unit.fsproj is a test project"
            ],
            problems
        )
    | Ok s -> failwith $"expected problems: %A{s}"

[<Fact>]
let ``no test projects, or nothing to mutate, is explained`` () =
    match select false (settings [] []) [ core; legacy ] with
    | Error [ problem ] ->
        Assert.StartsWith("no test projects found", problem)
        Assert.EndsWith("these aren't on it: tests/Legacy/Legacy.fsproj", problem)
    | other -> failwith $"%A{other}"

    match
        select false (settings [] []) [ helper; project "tests/T/T.fsproj" true true [ "src/Helper/Helper.csproj" ] ]
    with
    | Error [ problem ] -> Assert.StartsWith("no F# projects to mutate", problem)
    | other -> failwith $"%A{other}"

[<Fact>]
let ``each pattern is matched relative to its own base`` () =
    // As from a configuration file in ci/: "../src/Core/Core.fsproj".
    let s =
        { settings [] [] with
            Mutate =
                [
                    {
                        Base = $"{root}/ci"
                        Pattern = "../src/Core/Core.fsproj"
                    }
                ]
        }

    match select false s solution with
    | Ok selection -> Assert.Equal<string list>([ "Core" ], names selection.Mutate)
    | Error e -> failwith $"%A{e}"

[<Fact>]
let ``references match paths case-insensitively only when asked`` () =
    let shouty =
        { unit with
            References = [ root.ToUpperInvariant() + "/src/Core/Core.fsproj" ]
        }

    match select true (settings [] []) [ core; shouty ] with
    | Ok s -> Assert.Equal<string list>([ "Core" ], names s.Mutate)
    | Error e -> failwith $"%A{e}"

    match select false (settings [] []) [ core; shouty ] with
    | Error [ problem ] -> Assert.StartsWith("no F# projects to mutate", problem)
    | other -> failwith $"%A{other}"
