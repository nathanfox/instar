module Instar.Cli.Tests.DoctorTests

open System
open System.IO
open System.Threading
open Xunit
open Instar.Build
open Instar.Cli
open Instar.Cli.Doctor
open Instar.Config
open Instar.Config.Settings

// ---- The checks, on facts ----

// Full on every system (on Windows, /r becomes C:\r).
let private root = Path.GetFullPath "/r"

let private settingsWith (cli: CommandLineSettings) =
    merge root None ConfigFile.empty cli
    |> Result.defaultWith (fun e -> failwith $"%A{e}")

let private settings = settingsWith noCommandLineSettings

let private naming (tests: string list) =
    settingsWith
        { noCommandLineSettings with
            Tests = tests
        }

let private pathOf (name: string) =
    Path.Combine(root, name, $"{name}.fsproj")

/// A library for net10.0, restored, that gets these packages and references these projects.
let private library (name: string) (packages: (string * string) list) (references: string list) : Project =
    {
        Facts =
            {
                Path = pathOf name
                IsFSharp = true
                IsTestProject = false
                IsTestApplication = false
                TestFrameworks = []
                Unevaluated = []
                TargetFramework = "net10.0"
                TargetFrameworks = []
                References = references |> List.map pathOf
            }
        Restored =
            Ok
                {
                    State = Restored.Current
                    Asked = Some(List.map fst packages)
                    Frameworks =
                        [
                            {
                                Framework = "net10.0"
                                IsProgram = false
                                IsMSTestSdkOnVSTest = false
                                Packages = Map packages
                                References = Map.empty
                            }
                        ]
                }
        Unlisted = None
        Sources = None
    }

let private lib = library "Lib" [] []

/// A program that gets these packages and references Lib.
let private program (name: string) (packages: (string * string) list) =
    let project = library name packages [ "Lib" ]

    { project with
        Restored =
            project.Restored
            |> Result.map (fun r ->
                { r with
                    Frameworks = r.Frameworks |> List.map (fun f -> { f with IsProgram = true })
                })
    }

/// One on Microsoft.Testing.Platform.
let private onPlatform (name: string) (packages: (string * string) list) =
    let project = program name packages

    { project with
        Facts =
            { project.Facts with
                IsTestProject = true
                IsTestApplication = true
            }
    }

/// One for VSTest.
let private onVSTest (name: string) (packages: (string * string) list) =
    let project = program name (("microsoft.net.test.sdk", "18.0.1") :: packages)

    { project with
        Facts =
            { project.Facts with
                IsTestProject = true
            }
    }

let private withState (state: Restored.State) (project: Project) =
    { project with
        Restored =
            project.Restored
            |> Result.map (fun r ->
                {
                    State = state
                    Asked = r.Asked
                    Frameworks = if state = Restored.Missing then [] else r.Frameworks
                })
    }

let private targeting (frameworks: string list) (project: Project) =
    { project with
        Facts =
            { project.Facts with
                TargetFramework = ""
                TargetFrameworks = frameworks
            }
    }

let private nunit = [ "nunit", "5.0.0"; "nunit3testadapter", "6.4.0" ]
let private nunit3 = [ "nunit", "3.14.0"; "nunit3testadapter", "5.0.0" ]

/// What `doctor` finds in a solution of these projects.
let private findings (settings: Settings) (projects: Project list) =
    let facts = projects |> List.map _.Facts
    let inScope = scope false settings (facts |> List.map _.Path) facts

    projects
    |> List.filter (fun p -> inScope |> List.contains p.Facts)
    |> checkProjects false settings "10.0.400" (Path.Combine(root, "S.slnx")) facts [] false

/// What `checkEvaluated` finds in a solution of these projects and those that failed.
let private evaluated settings (facts: Discovery.ProjectFacts list) projects (failed: (string * string) list) =
    checkEvaluated false settings ((facts |> List.map _.Path) @ List.map fst failed) facts projects failed

let private at (level: Level) (findings: Finding list) =
    findings |> List.filter (fun f -> f.Level = level)

/// The only finding that isn't fine.
let private only (level: Level) (findings: Finding list) =
    let finding = Assert.Single(findings |> List.filter (fun f -> f.Level <> Fine))

    Assert.Equal(level, finding.Level)
    finding

[<Theory>]
[<InlineData("10.0.400", "fine")>]
[<InlineData("11.0.100-rc.1.26000.1", "fine")>]
[<InlineData("9.0.308", "warning")>]
[<InlineData("8.0.416", "warning")>]
[<InlineData("12.0.100", "warning")>]
[<InlineData("7.0.410", "problem")>]
let ``the SDK: 10 and 11 are fine, 8, 9 and a newer one untested, an older one too old``
    (version: string, level: string)
    =
    let finding = checkSdk (Uses version)

    let expected =
        match level with
        | "fine" -> Fine
        | "warning" -> Warning
        | _ -> Problem

    Assert.Equal(expected, finding.Level)
    Assert.Contains(version, finding.Text)

[<Fact>]
let ``the SDK: none at all, and one that global.json asks for and isn't installed`` () =
    let none = checkSdk NoDotnet
    Assert.Equal(Problem, none.Level)
    Assert.Contains("Install the .NET SDK", Assert.Single none.Fix)
    Assert.Equal(Problem, (checkSdk (NoneUsable("No .NET SDKs were found.", []))).Level)

    // As SDK 10's `dotnet --version` says it.
    let said =
        "finding the .NET SDK failed:\nA compatible .NET SDK was not found.\n\nRequested SDK version: 12.0.100\nglobal.json file: /r/global.json\n\nInstalled SDKs:\n"

    let missing = checkSdk (NoneUsable(said, [ "9.0.308"; "10.0.400" ]))
    Assert.Equal(Problem, missing.Level)

    Assert.Equal(
        "/r/global.json asks for .NET SDK 12.0.100, which isn't installed (installed: 9.0.308, 10.0.400).",
        missing.Text
    )

    // With `sdk.paths`, `dotnet` looks only there.
    let elsewhere = checkSdk (NoneUsable(said, []))
    Assert.StartsWith("/r/global.json asks for .NET SDK 12.0.100, and there's none where", elsewhere.Text)

    // `dotnet --version` may pass over one that MSBuild fails for.
    let bad = checkSdk (BadGlobalJson("/r/global.json", "it isn't a JSON object."))
    Assert.Equal((Problem, "/r/global.json can't be read: it isn't a JSON object."), (bad.Level, bad.Text))

    // Anything else is passed on.
    Assert.Contains("broken", (checkSdk (NoneUsable("broken", [ "10.0.400" ]))).Text)

[<Fact>]
let ``test projects on the platform with known frameworks are fine, and what a run would do is said`` () =
    let found =
        [
            lib
            onPlatform "A" nunit
            onPlatform "B" [ "xunit.v3.core.mtp-v2", "4.0.4"; "xunit.v3", "4.0.4" ]
            onPlatform "C" [ "expecto", "10.2.3"; "yolodev.expecto.testsdk", "0.16.1" ]
            onPlatform "D" [ "mstest.testframework", "4.5.3" ]
        ]
        |> findings settings

    Assert.Equal<string list>(
        [
            "A/A.fsproj (net10.0): NUnit 5.0.0 with NUnit3TestAdapter 6.4.0."
            "B/B.fsproj (net10.0): xUnit v3 4.0.4."
            "C/C.fsproj (net10.0): Expecto 10.2.3 with YoloDev.Expecto.TestSdk 0.16.1."
            "D/D.fsproj (net10.0): MSTest 4.5.3."
            "A run tests with A, B, C, D, and mutates Lib."
        ],
        found |> List.map _.Text
    )

    Assert.All(found, (fun f -> Assert.Equal(Fine, f.Level)))

[<Fact>]
let ``NUnit 3 on the platform is a problem, with the update as its fix`` () =
    let finding =
        [ lib; onPlatform "A" [ "nunit", "3.14.0"; "nunit3testadapter", "6.4.0" ] ]
        |> findings settings
        |> only Problem

    Assert.StartsWith("A/A.fsproj (net10.0): NUnit 3.14.0, which serves only one test run per process", finding.Text)
    Assert.Equal<string list>([ "Update NUnit to 4 or later, and NUnit3TestAdapter to 6 or later." ], finding.Fix)

[<Fact>]
let ``frameworks and adapters that Instar isn't tested with get a warning`` () =
    let warned packages =
        ([ lib; onPlatform "A" packages ] |> findings settings |> only Warning).Text

    Assert.Contains("NUnit3TestAdapter 5.2.0", warned [ "nunit", "4.4.0"; "nunit3testadapter", "5.2.0" ])
    Assert.Contains("TestSdk 0.15.3", warned [ "expecto", "10.2.3"; "yolodev.expecto.testsdk", "0.15.3" ])
    Assert.Contains("TUnit 1.0.0", warned [ "tunit.core", "1.0.0" ])
    // On the platform through an adapter of its own.
    Assert.Contains("xUnit 2.9.3", warned [ "xunit", "2.9.3" ])
    Assert.Contains("doesn't know", warned [ "mine", "1.0.0" ])

[<Fact>]
let ``VSTest projects are a problem when no test project is left, said once for all that need the same steps`` () =
    let finding =
        [ lib; onVSTest "A" nunit3; onVSTest "B" nunit3 ]
        |> findings settings
        |> only Problem

    Assert.Equal(
        "2 projects aren't on Microsoft.Testing.Platform (using NUnit 3.14.0), so Instar can't run their tests:\n  A/A.fsproj\n  B/B.fsproj",
        finding.Text
    )

    Assert.StartsWith("Update NUnit to 4 or later, and NUnit3TestAdapter to 6 or later.", finding.Fix[0])
    Assert.Contains("EnableNUnitRunner", finding.Fix[1])
    Assert.Contains("Remove Microsoft.NET.Test.Sdk", finding.Fix[2])

[<Fact>]
let ``a VSTest project beside one on the platform is a warning, unless "tests" names it`` () =
    let solution =
        [
            lib
            onPlatform "A" nunit
            onVSTest "B" [ "xunit", "2.9.3"; "fscheck.xunit", "2.16.6" ]
        ]

    let beside = solution |> findings settings |> only Warning

    Assert.StartsWith(
        "B/B.fsproj isn't on Microsoft.Testing.Platform (using xUnit 2.9.3), so a run leaves",
        beside.Text
    )

    Assert.Contains("with xunit.v3.", beside.Fix[0])
    Assert.Contains("FsCheck.Xunit.v3", beside.Fix[1])

    let named = solution |> findings (naming [ "B/B.fsproj" ]) |> only Problem
    Assert.StartsWith("B/B.fsproj isn't on Microsoft.Testing.Platform (using xUnit 2.9.3), so Instar can't", named.Text)
    // Not a word of it when another is named.
    Assert.All(solution |> findings (naming [ "A/A.fsproj" ]), (fun f -> Assert.Equal(Fine, f.Level)))

[<Fact>]
let ``a program with a test framework that nothing marks as a test project is told of too`` () =
    let expecto = [ "expecto", "10.2.3" ]
    let finding = [ lib; program "A" expecto ] |> findings settings |> only Problem
    Assert.StartsWith("A/A.fsproj isn't on Microsoft.Testing.Platform (using Expecto 10.2.3)", finding.Text)
    Assert.Contains("Reference YoloDev.Expecto.TestSdk", finding.Fix[0])

    // A library with one holds helpers for tests.
    let helped = [ lib; library "Helpers" expecto []; onPlatform "A" nunit ]
    Assert.All(helped |> findings settings, (fun f -> Assert.Equal(Fine, f.Level)))

    // With nothing like a test project, that's the problem.
    Assert.StartsWith("no test projects found", ([ lib ] |> findings settings |> only Problem).Text)

[<Fact>]
let ``a project named in "tests" that can't be one is told of beside a VSTest one`` () =
    let found =
        [ lib; onVSTest "A" nunit3 ]
        |> findings (naming [ "A/A.fsproj"; "Lib/Lib.fsproj" ])

    Assert.Equal<string list>(
        [
            "A/A.fsproj isn't on Microsoft.Testing.Platform (using NUnit 3.14.0), so Instar can't run its tests."
            "tests: Lib/Lib.fsproj isn't a Microsoft.Testing.Platform test application"
        ],
        found |> at Problem |> List.map _.Text
    )

[<Fact>]
let ``only the migration steps not taken yet are given`` () =
    let steps packages =
        String.concat "\n" ([ lib; onVSTest "A" packages ] |> findings settings |> only Problem).Fix

    Assert.DoesNotContain("Update NUnit", steps nunit)
    Assert.Contains("Update NUnit", steps [ "nunit", "4.4.0"; "nunit3testadapter", "5.0.0" ])
    Assert.Contains("Update MSTest", steps [ "mstest.testframework", "3.8.0" ])
    Assert.DoesNotContain("Update MSTest", steps [ "mstest.testframework", "3.9.0" ])
    Assert.Contains("Reference YoloDev", steps [ "expecto", "10.2.3"; "yolodev.expecto.testsdk", "0.15.3" ])
    Assert.DoesNotContain("Reference YoloDev", steps [ "expecto", "10.2.3"; "yolodev.expecto.testsdk", "0.16.1" ])
    // An older one, whatever its number.
    Assert.Contains("Reference YoloDev", steps [ "expecto", "10.2.3"; "yolodev.expecto.testsdk", "1.0.0" ])
    // The package MSTest brings that one itself.
    let stepsAsking packages asked =
        let project = onVSTest "A" packages

        let asking =
            { project with
                Restored = project.Restored |> Result.map (fun r -> { r with Asked = Some asked })
            }

        String.concat "\n" ([ lib; asking ] |> findings settings |> only Problem).Fix

    let mstest = [ "mstest", "4.5.3"; "mstest.testframework", "4.5.3" ]
    Assert.DoesNotContain("Microsoft.NET.Test.Sdk", stepsAsking mstest [ "MSTest" ])
    Assert.Contains("Remove Microsoft.NET.Test.Sdk", stepsAsking mstest [ "MSTest"; "Microsoft.NET.Test.Sdk" ])

    // MSTest.Sdk refuses the property when UseVSTest is set, and adds Microsoft.NET.Test.Sdk itself.
    let withSdk = onVSTest "A" [ "mstest.testframework", "4.5.3" ]

    let withSdk =
        { withSdk with
            Restored =
                withSdk.Restored
                |> Result.map (fun r ->
                    { r with
                        Frameworks = r.Frameworks |> List.map (fun f -> { f with IsMSTestSdkOnVSTest = true })
                    })
        }

    let fix = ([ lib; withSdk ] |> findings settings |> only Problem).Fix
    Assert.StartsWith("Remove UseVSTest", fix.Head)
    Assert.DoesNotContain("EnableMSTestRunner", String.concat "\n" fix)
    Assert.DoesNotContain("Microsoft.NET.Test.Sdk", String.concat "\n" fix)
    // Without a framework that it knows, there's still where to read about it.
    Assert.Contains("https://learn.microsoft.com", steps [ "mine", "1.0.0" ])

[<Fact>]
let ``a project that isn't restored gets a warning, and nothing is concluded from it`` () =
    let finding =
        [ lib; onVSTest "A" nunit3 |> withState Restored.Missing ]
        |> findings settings
        |> only Warning

    Assert.StartsWith("Not restored: A/A.fsproj.", finding.Text)
    Assert.Contains("dotnet restore", Assert.Single finding.Fix)

    // But what doesn't depend on the restore is.
    let mistaken =
        [ lib; library "A" [] [] |> withState Restored.Missing ]
        |> findings (naming [ "A/A.fsproj"; "Tets/*" ])

    Assert.Equal("tests: \"Tets/*\" matches no project in the solution", (Assert.Single(at Problem mistaken)).Text)

    // A VSTest project stops a run only if the other turns out not to be on the platform.
    let both =
        [ lib; library "A" [] [] |> withState Restored.Missing; onVSTest "B" nunit3 ]
        |> findings settings

    Assert.Empty(at Problem both)
    Assert.Equal(2, (at Warning both).Length)

    // Nor does one matter that the run wouldn't build.
    let elsewhere =
        [
            lib
            onPlatform "A" nunit
            library "Other" [] [] |> withState Restored.Missing
        ]

    Assert.All(elsewhere |> findings (naming [ "A/*" ]), (fun f -> Assert.Equal(Fine, f.Level)))

[<Fact>]
let ``a project changed since its restore gets a warning, and is still checked`` () =
    let found =
        [
            lib
            onPlatform "A" nunit |> withState (Restored.Outdated "NUnit is now 5.0.1")
        ]
        |> findings settings

    Assert.Contains("A/A.fsproj (NUnit is now 5.0.1)", (only Warning found).Text)
    Assert.Contains(found, (fun f -> f.Text.Contains "NUnit 5.0.0 with"))

[<Fact>]
let ``what an outdated restore says stops no run, which restores anew`` () =
    let outdated = withState (Restored.Outdated "NUnit is now 5.0.0")

    let warnings settings projects =
        let found = projects |> findings settings
        Assert.Empty(at Problem found)
        at Warning found |> List.map _.Text

    let onIt =
        onPlatform "A" [ "nunit", "3.14.0"; "nunit3testadapter", "6.4.0" ] |> outdated

    Assert.Contains("NUnit 3.14.0, which serves", (warnings settings [ lib; onIt ])[1])

    let vsTest = [ lib; onVSTest "A" nunit3 |> outdated ]
    Assert.Contains("so Instar can't run its tests", (warnings settings vsTest)[1])
    Assert.Contains("so Instar can't run its tests", (warnings (naming [ "A/A.fsproj" ]) vsTest)[1])
    // Nor is it known then that no test project is left.
    Assert.Contains("so Instar can't run their tests", (warnings settings (onVSTest "B" nunit3 :: vsTest))[1])

    // Nor are a project's own packages, when it can get them from one that changed.
    let throughLib = [ lib |> outdated; onPlatform "A" [ "nunit", "3.14.0" ] ]
    Assert.Contains("NUnit 3.14.0, which serves", (warnings settings throughLib)[1])

    // But another project's change is none of theirs, unless that may turn out to be a test project.
    let app = library "App" [] []
    let changedApp = app |> withState (Restored.Outdated "Argu was added")

    let problem projects =
        (projects |> findings settings |> at Problem |> Assert.Single).Text

    Assert.Contains("so Instar can't run its tests", problem [ lib; onVSTest "A" nunit3; changedApp ])
    Assert.Contains("NUnit 3.14.0, which serves", problem [ lib; onPlatform "A" nunit3; changedApp ])

    let asking (packages: string list option) (project: Project) =
        { project with
            Restored = project.Restored |> Result.map (fun r -> { r with Asked = packages })
        }

    for becoming in
        [
            changedApp |> asking (Some [ "FsCheck"; "xunit.v3" ])
            // Paket's packages aren't known before the restore.
            changedApp |> asking None
            app
            |> withState (Restored.Failed "NU1301: Unreachable.")
            |> asking (Some [ "NUnit" ])
        ] do
        Assert.Contains("so Instar can't run its tests", (warnings settings [ lib; onVSTest "A" nunit3; becoming ])[1])
        Assert.Contains("no test projects found", (warnings settings [ lib; becoming ])[1])

    // Nor while one can't be evaluated before a restore.
    let vsTests = [ lib; onVSTest "A" nunit3 ]

    let awaiting =
        checkProjects
            false
            settings
            "10.0.400"
            (Path.Combine(root, "S.slnx"))
            (vsTests |> List.map _.Facts)
            [ pathOf "B" ]
            true
            vsTests

    Assert.Contains("so Instar can't run its tests", (only Warning awaiting).Text)

    // And a mistake that has nothing to do with it stops it.
    let mistakes (cli: CommandLineSettings) projects =
        (Assert.Single(projects |> findings (settingsWith cli) |> at Problem)).Text

    let several = onPlatform "A" nunit |> targeting [ "net9.0"; "net10.0" ] |> outdated

    Assert.Contains(
        "doesn't build for net8.0",
        [ lib; several ]
        |> mistakes
            { noCommandLineSettings with
                TargetFramework = Some "net8.0"
            }
    )

    let mistaken = vsTest |> findings (naming [ "A/A.fsproj"; "Tets/*" ])
    Assert.Contains("matches no project", (Assert.Single(at Problem mistaken)).Text)

[<Fact>]
let ``a restore that failed gets a warning, with NuGet's error, as it can have been corrected`` () =
    let failed =
        onPlatform "A" nunit
        |> withState (Restored.Failed "NU1201: Project Lib is not compatible.")

    let finding = [ lib; failed ] |> findings settings |> only Warning
    Assert.StartsWith("The last restore of A/A.fsproj failed", finding.Text)
    Assert.EndsWith("NU1201: Project Lib is not compatible.", finding.Text)

[<Fact>]
let ``a test project that isn't a program is a problem`` () =
    let library =
        { library "A" nunit [ "Lib" ] with
            Facts = (onPlatform "A" nunit).Facts
        }

    let finding = [ lib; library ] |> findings settings |> only Problem
    Assert.StartsWith("A/A.fsproj (net10.0): a library", finding.Text)
    Assert.Contains("<OutputType>Exe</OutputType>", Assert.Single finding.Fix)

[<Fact>]
let ``source files named to mutate must be among the projects'`` () =
    let mutating pattern =
        settingsWith
            { noCommandLineSettings with
                Mutate = [ pattern ]
            }

    let solution =
        [
            { lib with
                Sources = Some [ Path.Combine(root, "Lib", "Rules.fs") ]
            }
            onPlatform "A" nunit
        ]

    Assert.All(solution |> findings (mutating "Lib/Rules.fs"), (fun f -> Assert.Equal(Fine, f.Level)))

    Assert.Equal(
        "mutate: \"Lib/Rulse.fs\" matches no source file of the projects to mutate, so a run stops, unless a target in the project adds it.",
        (solution |> findings (mutating "Lib/Rulse.fs") |> only Warning).Text
    )

    // Nor may "exclude" leave none.
    let excluding (pattern: string) =
        { settings with
            Exclude = [ { Base = root; Pattern = pattern } ]
        }

    Assert.StartsWith(
        "\"mutate\" and \"exclude\" filter out every source file",
        (solution |> findings (excluding "**/*.fs") |> only Warning).Text
    )

    Assert.All(solution |> findings (excluding "Lib/Other.fs"), (fun f -> Assert.Equal(Fine, f.Level)))

    // They can't be told when the project can't be evaluated, which is said by itself.
    let unknown = [ lib; onPlatform "A" nunit ] |> findings (mutating "Lib/Rulse.fs")
    Assert.All(unknown, (fun f -> Assert.Equal(Fine, f.Level)))

[<Fact>]
let ``a named test project that can't be evaluated brings nothing else in`` () =
    let settings = naming [ "Broken/*" ]
    let newer = library "Other" [] [] |> targeting [ "net12.0" ]
    let facts = [ lib.Facts; newer.Facts ]
    let failed = [ pathOf "Broken" ]
    Assert.Empty(scope false settings ((facts |> List.map _.Path) @ failed) facts)
    // The pattern matches a project, whatever is wrong with it.
    Assert.Empty(
        checkProjects false settings "10.0.400" (Path.Combine(root, "S.slnx")) facts failed false []
        |> at Problem
    )

[<Fact>]
let ``a project that NuGet doesn't restore isn't waited for`` () =
    let shared = library "Shared" [] [] |> withState Restored.NotRestorable
    Assert.All([ lib; shared; onPlatform "A" nunit ] |> findings settings, (fun f -> Assert.Equal(Fine, f.Level)))

    // But a restore of one of the .NET SDK's fails without a framework.
    let nameless = library "Nameless" [] [] |> withState Restored.NoFramework

    Assert.StartsWith(
        "Nameless/Nameless.fsproj names no target framework",
        ([ lib; nameless; onPlatform "A" nunit ] |> findings settings |> only Problem).Text
    )

    let alone =
        [ lib; shared; onVSTest "A" nunit3 ] |> findings settings |> only Problem

    Assert.StartsWith("A/A.fsproj isn't on", alone.Text)

[<Fact>]
let ``the restore advised is the one a run does`` () =
    let fix (commandLine: CommandLineSettings) =
        let unrestored name =
            onPlatform name nunit |> withState Restored.Missing

        ([ lib; unrestored "A"; unrestored "B C" ]
         |> findings (settingsWith commandLine)
         |> only Warning)
            .Fix

    let release =
        { noCommandLineSettings with
            Configuration = Some "Release"
        }

    Assert.Equal<string list>(
        [
            "Run `dotnet restore S.slnx -p:Configuration=Debug`, then `instar doctor` again."
        ],
        fix noCommandLineSettings
    )

    Assert.Equal<string list>(
        [
            "Run `dotnet restore S.slnx -p:Configuration=Release`, then `instar doctor` again."
        ],
        fix release
    )

    Assert.Equal<string list>(
        [
            "Run `dotnet restore S.slnx \"-p:Configuration=My Own\"`, then `instar doctor` again."
        ],
        fix
            { release with
                Configuration = Some "My Own"
            }
    )

    // Only the test projects named: the solution may not have the configuration.
    Assert.Equal<string list>(
        [
            "Run `dotnet restore A/A.fsproj -p:Configuration=Release`, then `instar doctor` again."
        ],
        fix
            { release with
                Tests = [ "A/A.fsproj" ]
            }
    )

    Assert.Equal<string list>(
        [
            "Run `dotnet restore A/A.fsproj -p:Configuration=Debug`."
            "Run `dotnet restore \"B C/B C.fsproj\" -p:Configuration=Debug`."
            "Run `instar doctor` again."
        ],
        fix
            { noCommandLineSettings with
                Tests = [ "A/A.fsproj"; "B C/*" ]
            }
    )

[<Fact>]
let ``a project to mutate that no test project references gets a warning, whether it's restored or not`` () =
    let naming tests =
        settingsWith
            { noCommandLineSettings with
                Tests = tests
                Projects = [ "Lib/Lib.fsproj"; "Other/Other.fsproj" ]
            }

    let other = library "Other" [] []

    // A run that names the tests restores only them and what they reference.
    for other, tests in
        [
            other |> withState Restored.Missing, [ "A/A.fsproj" ]
            other, [ "A/A.fsproj" ]
            other, []
        ] do
        let finding =
            [ lib; onPlatform "A" nunit; other ] |> findings (naming tests) |> only Warning

        Assert.StartsWith("No test project of the run references Other,", finding.Text)

[<Fact>]
let ``a project that can't be evaluated is a problem if a run restores or builds it`` () =
    let tests = onPlatform "A" nunit
    let broken = "x.fsproj(1,9): error MSB4025: The project file could not be loaded."

    let missingImport =
        "x.fsproj(1,9): error MSB4019: The imported project was not found."

    let level settings name error =
        (Assert.Single(evaluated settings [ tests.Facts ] [ tests ] [ pathOf name, error ])).Level

    // A restore of the solution goes on after a missing import, but not after a broken project.
    Assert.Equal(Warning, level settings "Other" missingImport)
    Assert.Equal(Problem, level settings "Other" broken)
    Assert.Equal(Warning, level (naming [ "A/A.fsproj" ]) "Other" broken)
    // Lib is A's reference.
    Assert.Equal(Problem, level settings "Lib" missingImport)
    Assert.Equal(Problem, level (naming [ "A/A.fsproj" ]) "Lib" broken)
    Assert.Equal(Problem, level (naming [ "B/B.fsproj" ]) "B" missingImport)

    // Named to mutate.
    let mutating =
        settingsWith
            { noCommandLineSettings with
                Projects = [ "Other/Other.fsproj" ]
                Tests = [ "A/A.fsproj" ]
            }

    Assert.Equal(Problem, level mutating "Other" missingImport)
    // An installer's isn't MSBuild's, whatever its name.
    let installer =
        $"/r/Setup.vdproj", "Setup.vdproj(1,1): error MSB4025: The project file could not be loaded."

    Assert.Equal(Warning, (Assert.Single(evaluated settings [ tests.Facts ] [ tests ] [ installer ])).Level)

    // An SDK that isn't found: a restore can fail or not.
    let unresolved = "x.csproj : error MSB4236: The SDK 'Mine' could not be found."

    Assert.Contains(
        "or stops",
        (evaluated settings [ tests.Facts ] [ tests ] [ pathOf "Other", unresolved ]
         |> only Warning)
            .Text
    )

    Assert.Equal(Problem, level settings "Lib" unresolved)

    // A C++ project, say, without Visual Studio.
    Assert.Equal(Warning, level settings "Other" "x.vcxproj(3,3): error MSB4278: The imported file doesn't exist.")

    // Outside the solution, no pattern chooses it.
    let broken' = pathOf "Other", broken

    let outside settings =
        (Assert.Single(checkEvaluated false settings [ tests.Facts.Path ] [ tests.Facts ] [ tests ] [ broken' ])).Level

    Assert.Equal(Warning, outside (naming [ "**/*.fsproj" ]))
    Assert.Equal(Problem, outside settings)

    // By a pattern that matches others too, it's left out.
    let widely =
        settingsWith
            { noCommandLineSettings with
                Projects = [ "**/*.fsproj" ]
                Tests = [ "A/A.fsproj" ]
            }

    Assert.Equal(Warning, level widely "Other" broken)
    Assert.Equal(Warning, level (naming [ "**/*.fsproj" ]) "Other" missingImport)
    Assert.Equal(Problem, level (naming [ "**/*.fsproj" ]) "Other" broken)

    // While nothing says which are the test projects, it doesn't say that the run leaves it out.
    let unrestored = library "A" [] [ "Lib" ] |> withState Restored.Missing

    let unknown =
        evaluated settings [ unrestored.Facts ] [ unrestored ] [ pathOf "Lib", missingImport ]
        |> only Warning

    Assert.Contains("or stops if the tests need it", unknown.Text)

[<Fact>]
let ``a framework that a project can't be evaluated for is a problem if a run needs it`` () =
    let failingWith error framework (project: Project) =
        { project with
            Facts =
                { project.Facts with
                    Unevaluated = [ framework, error ]
                }
        }

    let failingFor =
        failingWith "x.fsproj(1,9): error MSB4019: The imported project was not found."

    let levelWith settings (projects: Project list) =
        (Assert.Single(evaluated settings (projects |> List.map _.Facts) projects [])).Level

    let level = levelWith settings

    let tests = onPlatform "A" nunit

    // Tests that use Lib for net9.0.
    let using =
        { tests with
            Restored =
                tests.Restored
                |> Result.map (fun r ->
                    { r with
                        Frameworks =
                            r.Frameworks
                            |> List.map (fun f ->
                                { f with
                                    References = Map [ pathOf "Lib", "net9.0" ]
                                })
                    })
        }

    // Tests for Windows, whose reference NuGet records without the platform.
    let forWindows =
        { using with
            Restored =
                using.Restored
                |> Result.map (fun r ->
                    { r with
                        Frameworks =
                            r.Frameworks
                            |> List.map (fun f ->
                                { f with
                                    Framework = "net9.0-windows7.0"
                                })
                    })
        }

    let both = lib |> targeting [ "net8.0"; "net9.0"; "net9.0-windows" ]
    Assert.Equal(Problem, level [ both |> failingFor "net9.0-windows"; forWindows ])
    Assert.Equal(Warning, level [ both |> failingFor "net9.0"; forWindows ])
    Assert.Equal(Problem, level [ both |> failingFor "net9.0"; using ])

    let several = lib |> targeting [ "net8.0"; "net9.0"; "net10.0" ]
    Assert.Equal(Problem, level [ lib; tests |> failingFor "net9.0" ])
    Assert.Equal(Problem, level [ several |> failingFor "net9.0"; using ])
    // The first is the one it's analyzed for.
    Assert.Equal(Problem, level [ several |> failingFor "net8.0"; using ])
    Assert.Equal(Warning, level [ several |> failingFor "net10.0"; using ])
    // A C# one isn't analyzed.
    let isCSharp (project: Project) =
        { project with
            Facts = { project.Facts with IsFSharp = false }
        }

    Assert.Equal(Warning, level [ several |> failingFor "net8.0" |> isCSharp; using ])
    Assert.Equal(Problem, level [ several |> failingFor "net9.0" |> isCSharp; using ])
    // The import can be a package's file.
    let unrestored = several |> failingFor "net8.0" |> withState Restored.Missing
    Assert.Equal(Warning, level [ unrestored; using ])

    // Without the tests' restore, it can't be told who uses it.
    let unknown =
        [
            several |> failingFor "net10.0"
            library "A" [] [ "Lib" ] |> withState Restored.Missing
        ]

    Assert.Contains(
        "a run stops if the tests need that",
        (evaluated settings (unknown |> List.map _.Facts) unknown [] |> only Warning).Text
    )

    // An error that stops the restore, whatever uses the framework.
    let invalid =
        failingWith "x.fsproj(1,9): error MSB4184: The expression cannot be evaluated."

    Assert.Equal(Problem, level [ several |> invalid "net10.0"; using ])
    let apart = library "Apart" [] [] |> targeting [ "net10.0"; "net9.0" ]
    Assert.Equal(Problem, level [ apart |> invalid "net9.0"; using ])
    Assert.Equal(Warning, levelWith (naming [ "A/A.fsproj" ]) [ apart |> invalid "net9.0"; using ])

    // No test reaches it.
    let other = library "Other" [] [] |> targeting [ "net10.0"; "net9.0" ]
    Assert.Equal(Warning, level [ other |> failingFor "net10.0"; using ])

    // But it's analyzed all the same when it's named.
    let mutating =
        settingsWith
            { noCommandLineSettings with
                Projects = [ "Other/Other.fsproj" ]
            }

    Assert.Equal(Problem, levelWith mutating [ other |> failingFor "net10.0"; using ])
    Assert.Equal(Warning, levelWith mutating [ other |> failingFor "net9.0"; using ])

[<Fact>]
let ``a project for a newer .NET than the SDK's is a problem, unless the run leaves it out`` () =
    let solution =
        [
            lib
            onPlatform "A" nunit
            onPlatform "B" nunit
            |> targeting [ "net10.0"; "net11.0" ]
            |> withState Restored.Missing
        ]

    // Only that: restoring it can't work.
    let finding = solution |> findings settings |> only Problem
    Assert.Equal("B/B.fsproj targets net11.0, which .NET SDK 10.0.400 can't build.", finding.Text)
    Assert.All(solution |> findings (naming [ "A/A.fsproj" ]), (fun f -> Assert.Equal(Fine, f.Level)))

    // Other frameworks, whatever their numbers, are packages' or the system's matter.
    let older =
        [
            lib |> targeting [ "netstandard2.0"; "net48"; "net8.0"; "net10.0-windows" ]
            onPlatform "A" nunit
        ]

    Assert.All(older |> findings settings, (fun f -> Assert.Equal(Fine, f.Level)))

[<Fact>]
let ``a framework asked for that a test project doesn't build for is a problem`` () =
    let asking framework =
        settingsWith
            { noCommandLineSettings with
                TargetFramework = Some framework
            }

    let several = onPlatform "A" nunit |> targeting [ "net9.0"; "net10.0" ]

    let several =
        { several with
            Facts =
                { several.Facts with
                    TestFrameworks = [ "net9.0"; "net10.0" ]
                }
        }

    let finding = [ lib; several ] |> findings (asking "net8.0") |> only Problem
    Assert.Equal("A/A.fsproj doesn't build for net8.0 (it builds for net9.0, net10.0).", finding.Text)
    Assert.All([ lib; several ] |> findings (asking "NET10.0"), (fun f -> Assert.Equal(Fine, f.Level)))
    // One framework is run as built.
    Assert.All([ lib; onPlatform "A" nunit ] |> findings (asking "net8.0"), (fun f -> Assert.Equal(Fine, f.Level)))

[<Fact>]
let ``a configuration that the solution or a project doesn't have`` () =
    let building tests =
        settingsWith
            { noCommandLineSettings with
                Configuration = Some "Relase"
                Tests = tests
            }

    let known = Some [ "Debug"; "Release" ]
    let finding = Assert.Single(checkConfiguration (building []) known)
    Assert.Equal(Problem, finding.Level)
    Assert.Equal("The solution has no configuration Relase (it has Debug, Release).", finding.Text)
    Assert.Empty(checkConfiguration (building []) None)
    Assert.Empty(checkConfiguration settings (Some [ "debug" ]))
    // Then the solution isn't restored, but its projects are, in any configuration.
    Assert.Empty(checkConfiguration (building [ "A/A.fsproj" ]) known)

    let unlisted =
        [
            lib
            { onPlatform "A" nunit with
                Unlisted = Some [ "Debug"; "Release" ]
            }
        ]
        |> findings (building [ "A/A.fsproj" ])

    Assert.StartsWith("A/A.fsproj doesn't list the configuration Relase", (only Warning unlisted).Text)

[<Fact>]
let ``discovery's own problems and notes are findings`` () =
    let solution = [ lib; onPlatform "A" nunit ]
    let typo = solution |> findings (naming [ "Nope/*.fsproj" ]) |> only Problem
    Assert.Equal("tests: \"Nope/*.fsproj\" matches no project in the solution", typo.Text)

    let marked =
        { lib with
            Facts =
                { lib.Facts with
                    Path = pathOf "Marked"
                    IsTestProject = true
                }
        }

    let tests = onPlatform "A" nunit

    let helped =
        [
            lib
            marked
            { tests with
                Facts =
                    { tests.Facts with
                        References = [ pathOf "Lib"; pathOf "Marked" ]
                    }
            }
        ]
        |> findings (naming [ "A/A.fsproj" ])

    Assert.StartsWith("Marked/Marked.fsproj isn't mutated", (only Warning helped).Text)

[<Fact>]
let ``two projects with one name are a problem`` () =
    let other =
        { lib with
            Facts =
                { lib.Facts with
                    Path = Path.Combine(root, "other", "Lib.fsproj")
                }
        }

    let tests = onPlatform "A" nunit

    let solution =
        [
            lib
            other
            { tests with
                Facts =
                    { tests.Facts with
                        References = [ lib.Facts.Path; other.Facts.Path ]
                    }
            }
        ]

    Assert.Contains("the same name", (solution |> findings settings |> only Problem).Text)

[<Fact>]
let ``a finding is shown with its steps, and the summary counts`` () =
    let finding level fix =
        {
            Level = level
            Text = "one\n  two"
            Fix = fix
        }

    Assert.Equal<string list>([ "ok       one"; "           two" ], render (finding Fine []))

    Assert.Equal<string list>([ "warning  one"; "           two"; "         Fix: a" ], render (finding Warning [ "a" ]))

    Assert.Equal<string list>(
        [
            "problem  one"
            "           two"
            "         Fix:"
            "           1. a"
            "           2. b"
        ],
        render (finding Problem [ "a"; "b" ])
    )

    let summaryOf levels =
        levels |> List.map (fun level -> finding level []) |> summary "instar run"

    Assert.Equal("Nothing found that would stop `instar run`.", summaryOf [ Fine ])
    Assert.Equal("Nothing found that would stop `instar run`: 1 warning.", summaryOf [ Fine; Warning ])
    Assert.Equal("2 problems would stop `instar run`.", summaryOf [ Problem; Problem ])
    Assert.Equal("1 problem would stop `instar run`, and 2 warnings.", summaryOf [ Problem; Warning; Warning ])

// ---- The command, on real projects ----

/// The files of a folder, each with its content.
let private tree (folder: string) =
    Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
    |> Array.sort
    |> Array.map (fun file -> file, File.ReadAllText file)

/// `project.assets.json` for net10.0 with these packages.
let private assets (packages: (string * string) list) =
    let entries (show: string * string -> string) =
        packages |> List.map show |> String.concat ", "

    let resolved =
        entries (fun (id, version) -> $"\"{id}/{version}\": {{ \"type\": \"package\" }}")

    let asked =
        entries (fun (id, version) -> $"\"{id}\": {{ \"version\": \"[{version}, )\" }}")

    $"{{ \"targets\": {{ \"net10.0\": {{ {resolved} }} }}, \"project\": {{ \"frameworks\": {{ \"net10.0\": {{ \"dependencies\": {{ {asked} }} }} }} }} }}"

/// Writes a project, restored as a package's build files and `project.assets.json` would have it.
let private writeProject
    (folder: string)
    (name: string)
    (properties: string)
    (items: string)
    (packages: (string * string) list option)
    =
    let folder = Path.Combine(folder, name)
    Directory.CreateDirectory(Path.Combine(folder, "obj")) |> ignore

    let references =
        packages
        |> Option.defaultValue []
        |> List.map (fun (id, version) -> $"<PackageReference Include=\"{id}\" Version=\"{version}\" />")
        |> String.concat ""

    File.WriteAllText(
        Path.Combine(folder, $"{name}.fsproj"),
        $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework>{properties}</PropertyGroup><ItemGroup>{references}{items}</ItemGroup></Project>"
    )

    packages
    |> Option.iter (fun packages ->
        File.WriteAllText(Path.Combine(folder, "obj", "project.assets.json"), assets packages))

let private toLib = "<ProjectReference Include=\"../Lib/Lib.fsproj\" />"

/// Runs `instar doctor` in a new solution of Lib and Tests, which `write` writes: the exit code, what it wrote, and
/// that it changed no file.
let private doctorIn (write: string -> unit) (args: string list) =
    let dir = Directory.CreateTempSubdirectory("instar-doctor-").FullName

    try
        File.WriteAllText(
            Path.Combine(dir, "S.slnx"),
            "<Solution><Project Path=\"Lib/Lib.fsproj\" /><Project Path=\"Tests/Tests.fsproj\" /></Solution>"
        )

        writeProject dir "Lib" "" "" (Some [])
        write dir
        let before = tree dir
        use out = new StringWriter()
        use err = new StringWriter()
        let code = CommandLine.runIn dir out err (Array.ofList ("doctor" :: args))
        Assert.Equal("", err.ToString())
        Assert.Equal<(string * string)[]>(before, tree dir)
        code, out.ToString().ReplaceLineEndings "\n"
    finally
        try
            Directory.Delete(dir, true)
        with _ ->
            ()

[<Fact>]
let ``doctor: a solution with nothing wrong`` () =
    let code, out =
        doctorIn
            (fun dir ->
                writeProject
                    dir
                    "Tests"
                    "<OutputType>Exe</OutputType><IsTestingPlatformApplication>true</IsTestingPlatformApplication>"
                    toLib
                    (Some [ "NUnit", "5.0.0"; "NUnit3TestAdapter", "6.4.0" ]))
            []

    Assert.Contains("ok       Solution: S.slnx\n", out)
    Assert.Contains("ok       Settings: no instar.json, so the defaults\n", out)
    Assert.Contains("ok       Tests/Tests.fsproj (net10.0): NUnit 5.0.0 with NUnit3TestAdapter 6.4.0.\n", out)
    Assert.Contains("ok       A run tests with Tests, and mutates Lib.\n", out)
    Assert.DoesNotContain("problem ", out)
    // The folder has no git repository.
    Assert.Contains("warning  By default a run mutates the code that changed, which can't be found: ", out)
    Assert.EndsWith("Nothing found that would stop `instar run --full`", out.Substring(0, out.LastIndexOf ':'))
    Assert.Equal(ExitCode.Success, code)

[<Fact>]
let ``doctor: a VSTest-only NUnit 3 project`` () =
    let code, out =
        doctorIn
            (fun dir ->
                writeProject
                    dir
                    "Tests"
                    "<IsTestProject>true</IsTestProject>"
                    toLib
                    (Some [ "NUnit", "3.14.0"; "Microsoft.NET.Test.Sdk", "18.0.1" ]))
            []

    Assert.Contains("problem  Tests/Tests.fsproj isn't on Microsoft.Testing.Platform (using NUnit 3.14.0)", out)
    Assert.Contains("  1. Update NUnit to 4 or later, and NUnit3TestAdapter to 6 or later.\n", out)
    Assert.Contains("1 problem would stop `instar run --full`", out)
    Assert.Equal(ExitCode.CannotRun, code)

[<Fact>]
let ``doctor: a project that isn't restored, or that MSBuild can't evaluate`` () =
    let code, out = doctorIn (fun dir -> writeProject dir "Tests" "" toLib None) []
    Assert.Contains("warning  Not restored: Tests/Tests.fsproj.", out)
    Assert.Equal(ExitCode.Success, code)

    let code, out =
        doctorIn
            (fun dir ->
                writeProject dir "Tests" "" "" None
                File.WriteAllText(Path.Combine(dir, "Tests", "Tests.fsproj"), "<Project"))
            []

    Assert.Contains("problem  MSBuild can't evaluate Tests/Tests.fsproj, so a run can't restore the solution.", out)
    Assert.Contains("MSB4025", out)
    Assert.Contains("problem  no test projects found", out)
    Assert.Equal(ExitCode.CannotRun, code)

[<Fact>]
let ``doctor: a project whose import only a restore gives isn't a problem before it`` () =
    let write (isRestored: bool) (dir: string) =
        writeProject dir "Tests" "<OutputType>Exe</OutputType>" "" (if isRestored then Some [] else None)
        let project = Path.Combine(dir, "Tests", "Tests.fsproj")
        let text = File.ReadAllText project

        File.WriteAllText(
            project,
            text.Replace(
                "</Project>",
                "<Import Project=\"$(NuGetPackageRoot)none/1.0.0/build/none.props\" /></Project>"
            )
        )

    let code, out = doctorIn (write false) []
    Assert.Contains("warning  MSBuild can't evaluate Tests/Tests.fsproj, which doesn't look restored.", out)
    Assert.Contains("Run `dotnet restore S.slnx -p:Configuration=Debug`", out)
    Assert.Equal(ExitCode.Success, code)

    // A run restored it, and left the file.
    let byRun (dir: string) =
        write false dir
        let project = Path.Combine(dir, "Tests", "Tests.fsproj")

        File.WriteAllText(
            project,
            File
                .ReadAllText(project)
                .Replace("$(NuGetPackageRoot)none/1.0.0/build/none.props", "$(ArtifactsPath)/none.props")
        )

        let folder = Path.Combine(dir, ".instar", "build", "obj", "Tests")
        Directory.CreateDirectory folder |> ignore
        File.WriteAllText(Path.Combine(dir, ".instar", "build", "none.props"), "<Project />")
        File.WriteAllText(Path.Combine(folder, "project.assets.json"), assets [])

    let _, out = doctorIn byRun []
    Assert.DoesNotContain("can't evaluate", out)
    Assert.DoesNotContain("Not restored", out)

    // As with UseArtifactsOutput, and as a run leaves it.
    let restoredIn (artifacts: string) (dir: string) =
        write true dir
        let folder = Path.Combine(dir, artifacts, "obj")
        Directory.CreateDirectory folder |> ignore
        Directory.Move(Path.Combine(dir, "Tests", "obj"), Path.Combine(folder, "Tests"))

    for write in [ write true; restoredIn "artifacts"; restoredIn ".instar/build" ] do
        let code, out = doctorIn write [ "--tests"; "Tests/Tests.fsproj" ]
        Assert.Contains("problem  MSBuild can't evaluate Tests/Tests.fsproj, which \"tests\" names.", out)
        Assert.Equal(ExitCode.CannotRun, code)

[<Fact>]
let ``doctor: projects outside the solution that a run builds are checked too`` () =
    let withOther (text: string) (dir: string) =
        let toOther = "<ProjectReference Include=\"../../Other/Other.fsproj\" />"
        Directory.CreateDirectory(Path.Combine(dir, "Other")) |> ignore
        File.WriteAllText(Path.Combine(dir, "Other", "Other.fsproj"), text)
        // By way of another one.
        let between = Path.Combine(dir, "Between")
        writeProject between "Between" "" toOther (Some [])
        writeProject dir "Tests" "" "<ProjectReference Include=\"../Between/Between/Between.fsproj\" />" (Some [])

    let code, out =
        doctorIn
            (withOther
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net99.0</TargetFramework></PropertyGroup></Project>")
            []

    Assert.Contains("problem  Other/Other.fsproj targets net99.0", out)
    Assert.Equal(ExitCode.CannotRun, code)

    let _, out = doctorIn (withOther "<Project") []
    Assert.Contains("problem  MSBuild can't evaluate Other/Other.fsproj", out)

    // They have a restore of their own, and can lead back to one of the solution's.
    let _, out =
        doctorIn
            (fun dir ->
                withOther
                    "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup><ItemGroup><ProjectReference Include=\"../Lib/Lib.fsproj\" /></ItemGroup></Project>"
                    dir

                File.Delete(Path.Combine(dir, "Lib", "obj", "project.assets.json")))
            [ "--tests"; "Tests/Tests.fsproj" ]

    Assert.Contains("Not restored: Lib/Lib.fsproj, Other/Other.fsproj.", out)

[<Fact>]
let ``doctor: a solution without F# isn't told to move its tests`` () =
    let toCSharp (dir: string) =
        writeProject dir "Tests" "<IsTestProject>true</IsTestProject>" "" (Some [ "NUnit", "3.14.0" ])

        for name in [ "Tests"; "Lib" ] do
            let project = Path.Combine(dir, name, name)
            File.Move(project + ".fsproj", project + ".csproj")

        let solution = Path.Combine(dir, "S.slnx")
        File.WriteAllText(solution, File.ReadAllText(solution).Replace(".fsproj", ".csproj"))

    let code, out = doctorIn toCSharp []
    Assert.Contains("problem  The solution has no F# projects, and Instar mutates only F#.\n", out)
    Assert.Contains("1 problem would stop", out)
    Assert.DoesNotContain("Microsoft.Testing.Platform", out)
    Assert.Equal(ExitCode.CannotRun, code)

[<Fact>]
let ``doctor: a global.json that isn't JSON`` () =
    let code, out =
        doctorIn
            (fun dir ->
                writeProject dir "Tests" "" toLib (Some [])
                File.WriteAllText(Path.Combine(dir, "global.json"), "{ \"sdk\": "))
            []

    Assert.Contains("global.json can't be read: ", out)
    Assert.DoesNotContain("can't evaluate", out)
    Assert.Equal(ExitCode.CannotRun, code)

[<Fact>]
let ``doctor builds nothing, whatever a Directory.Build.rsp says`` () =
    // `doctorIn` compares the files.
    let code, out =
        doctorIn
            (fun dir ->
                File.WriteAllText(
                    Path.Combine(dir, "Directory.Build.rsp"),
                    "-t:Build -restore\n-p:IsTestingPlatformApplication=true"
                )

                writeProject dir "Tests" "<OutputType>Exe</OutputType>" toLib (Some [ "NUnit", "5.0.0" ]))
            [ "--tests"; "Tests/Tests.fsproj" ]

    Assert.Contains("ok       Tests/Tests.fsproj (net10.0): NUnit 5.0.0.\n", out)
    // Its property is for every project.
    Assert.Contains("mutate", out)
    Assert.Equal(ExitCode.CannotRun, code)

[<Fact>]
let ``doctor: a bad instar.json, an SDK that isn't there, and no solution are problems`` () =
    let write name (content: string) (dir: string) =
        writeProject dir "Tests" "" toLib (Some [])
        File.WriteAllText(Path.Combine(dir, name), content)

    let code, out = doctorIn (write "instar.json" "{ \"tets\": [] }") []
    Assert.Contains("problem  instar.json(1,3): unknown key \"tets\"", out)
    Assert.Contains("ok       Solution: S.slnx\n", out)
    Assert.Contains("warning  The projects weren't checked", out)
    Assert.Equal(ExitCode.CannotRun, code)

    let code, out =
        doctorIn (write "global.json" "{ \"sdk\": { \"version\": \"99.0.100\", \"rollForward\": \"disable\" } }") []

    Assert.Matches("problem  .*global.json asks for .NET SDK 99.0.100, which isn't installed", out)
    Assert.Equal(ExitCode.CannotRun, code)

    let code, out =
        doctorIn
            (fun dir ->
                writeProject dir "Tests" "" toLib (Some [])
                File.Delete(Path.Combine(dir, "S.slnx")))
            []

    Assert.Contains("problem  no solution file", out)
    Assert.Equal(ExitCode.CannotRun, code)

[<Fact>]
let ``doctor: the options choose the projects, as run's do`` () =
    let write (dir: string) =
        writeProject
            dir
            "Tests"
            "<OutputType>Exe</OutputType><IsTestingPlatformApplication>true</IsTestingPlatformApplication>"
            toLib
            (Some [])

        File.WriteAllText(Path.Combine(dir, "Lib", "Rules.fs"), "module Rules")
        File.WriteAllText(Path.Combine(dir, "Lib", "First.fs"), "module First")

        writeProject dir "Lib" "" "<CompileBefore Include=\"First.fs\" /><Compile Include=\"Rules.fs\" />" (Some [])

    let _, out = doctorIn write [ "--tests"; "Tets/*" ]
    Assert.Contains("problem  tests: \"Tets/*\" matches no project in the solution\n", out)
    let _, out = doctorIn write [ "--project"; "Lob/Lob.fsproj" ]
    Assert.Contains("problem  mutate: \"Lob/Lob.fsproj\" matches no project in the solution\n", out)
    let _, out = doctorIn write [ "--mutate"; "Lib/Rulse.fs" ]
    Assert.Contains("warning  mutate: \"Lib/Rulse.fs\" matches no source file", out)

    let code, out =
        doctorIn write [ "--mutate"; "Lib/Rules.fs"; "--mutate"; "Lib/First.fs" ]

    Assert.DoesNotContain("matches no source file", out)
    Assert.Equal(ExitCode.Success, code)
    let _, out = doctorIn write [ "--configuration"; "Relase" ]
    Assert.Contains("problem  The solution has no configuration Relase (it has Debug, Release).\n", out)

[<Fact>]
let ``doctor: with no restore of the user's own, the last run's in Instar's folder is read`` () =
    let code, out =
        doctorIn
            (fun dir ->
                // As a package's build files, which only the run's restore has.
                writeProject
                    dir
                    "Tests"
                    "<OutputType>Exe</OutputType><IsTestingPlatformApplication Condition=\"'$(ArtifactsPath)' != ''\">true</IsTestingPlatformApplication>"
                    toLib
                    None

                for name in [ "Lib"; "Tests" ] do
                    let folder = Path.Combine(dir, ".instar", "build", "obj", name)
                    Directory.CreateDirectory folder |> ignore
                    File.WriteAllText(Path.Combine(folder, "project.assets.json"), assets []))
            []

    Assert.Contains("ok       A run tests with Tests, and mutates Lib.\n", out)
    Assert.DoesNotContain("Not restored", out)
    Assert.Equal(ExitCode.Success, code)

[<Fact>]
let ``doctor: stopped by Ctrl+C, it says so and concludes nothing`` () =
    use stop = new CancellationTokenSource()
    stop.Cancel()
    use out = new StringWriter()
    use err = new StringWriter()

    let code =
        CommandLine.runInterruptible stop.Token (Path.GetTempPath()) out err [| "doctor" |]

    Assert.Equal(ExitCode.Interrupted, code)
    Assert.Equal("Interrupted.", err.ToString().Trim())
    Assert.DoesNotContain("instar run", out.ToString())
