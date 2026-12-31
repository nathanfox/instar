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
                                EntryPoint =
                                    {
                                        IsGenerated = true
                                        IsVSTestsGenerated = false
                                        IsRegistrationGenerated = true
                                        Sources = []
                                        Symbols = []
                                    }
                                Packages = Map packages
                                References = Map.empty
                            }
                        ]
                }
        Unlisted = None
        Sources = None
        EntryPoints = []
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
    let project =
        program name (("microsoft.testing.platform.msbuild", "2.5.3") :: packages)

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

// ---- Entry points ----

/// On Microsoft.Testing.Platform, with this entry point.
let private withEntryPoint
    (change: Restored.EntryPoint -> Restored.EntryPoint)
    (own: OwnEntryPoint list)
    (project: Project)
    =
    { project with
        Restored =
            project.Restored
            |> Result.map (fun r ->
                { r with
                    Frameworks =
                        r.Frameworks
                        |> List.map (fun f ->
                            { f with
                                EntryPoint = change f.EntryPoint
                            })
                })
        EntryPoints = own
    }

let private ownIn (isLate: bool) (framework: string) : OwnEntryPoint =
    {
        Framework = framework
        File = Path.Combine(root, "A", "Main.fs")
        Line = 7
        IsLate = isLate
    }

let private turnedOff (entryPoint: Restored.EntryPoint) = { entryPoint with IsGenerated = false }

[<Fact>]
let ``an entry point of the project's own beside the generated one is a problem`` () =
    let found change isLate project =
        [ lib; project |> withEntryPoint change [ ownIn isLate "net10.0" ] ]
        |> findings settings

    let finding = onPlatform "A" nunit |> found id false |> only Problem

    Assert.Equal(
        "A/A.fsproj (net10.0) has its own [<EntryPoint>], in A/Main.fs:7, and the test platform generates one, so it doesn't compile (FS0433).",
        finding.Text
    )

    Assert.StartsWith("Remove the project's own", Assert.Single finding.Fix)
    // Whatever the order: the generated one isn't last then.
    onPlatform "A" nunit |> found id true |> only Problem |> ignore

    let xunit = onPlatform "A" [ "xunit.v3.core.mtp-v2", "4.0.4" ]
    Assert.Contains("and xUnit v3 generates one", (xunit |> found id false |> only Problem).Text)

    // With the generated one off, another generated file still comes after it.
    let after = onPlatform "A" nunit |> found turnedOff false |> only Problem
    Assert.Contains("a generated file is compiled after it", after.Text)
    Assert.Contains("GenerateTestingPlatformEntryPoint", Assert.Single after.Fix)

    Assert.Contains("XunitAutoGeneratedEntryPoint", Assert.Single (xunit |> found turnedOff false |> only Problem).Fix)

    // It compiles, and may start the platform or not.
    let last = onPlatform "A" nunit |> found turnedOff true |> only Warning
    Assert.Contains("Instar can run the tests only if it starts Microsoft.Testing.Platform.", last.Text)

    let compiling (files: string list) (entryPoint: Restored.EntryPoint) =
        { entryPoint with
            IsGenerated = false
            IsRegistrationGenerated = false
            Sources = files |> List.map (fun file -> Path.Combine(root, "A", file), false)
        }

    onPlatform "A" nunit
    |> found (compiling [ "Tests.fs"; "Main.fs" ]) false
    |> only Warning
    |> ignore

    // Without the package that generates one, starting the platform itself is the project's way.
    let itself =
        { onPlatform "A" [] with
            Restored = (program "A" [ "microsoft.testing.platform", "2.5.3" ]).Restored
        }

    Assert.All(
        itself |> found (compiling [ "Tests.fs"; "Main.fs" ]) false,
        (fun f -> Assert.DoesNotContain("EntryPoint", f.Text))
    )

    // Another of the project's own files after it is no better.
    let first =
        onPlatform "A" nunit
        |> found (compiling [ "Main.fs"; "Tests.fs" ]) false
        |> only Problem

    Assert.Contains("in A/Main.fs:7, which isn't the last file compiled", first.Text)

[<Fact>]
let ``an entry point matters for each framework that's a test application`` () =
    let several (tested: string list) (own: string list) =
        let project = onPlatform "A" nunit |> targeting [ "net9.0"; "net10.0" ]

        { project with
            Facts =
                { project.Facts with
                    TestFrameworks = tested
                }
            Restored =
                project.Restored
                |> Result.map (fun r ->
                    { r with
                        Frameworks =
                            [ "net9.0"; "net10.0" ]
                            |> List.map (fun f -> { r.Frameworks.Head with Framework = f })
                    })
            EntryPoints = own |> List.map (ownIn false)
        }

    let asking =
        settingsWith
            { noCommandLineSettings with
                TargetFramework = Some "net10.0"
            }

    let both = [ "net9.0"; "net10.0" ]
    let finding = [ lib; several both both ] |> findings settings |> only Problem
    Assert.StartsWith("A/A.fsproj (net9.0, net10.0) has its own [<EntryPoint>]", finding.Text)

    // A run builds it for the framework that it doesn't test, too.
    let other = [ lib; several both [ "net9.0" ] ] |> findings asking |> only Problem
    Assert.StartsWith("A/A.fsproj (net9.0) has", other.Text)
    // Nothing generates one where it isn't on the platform.
    Assert.All(
        [ lib; several [ "net10.0" ] [ "net9.0" ] ] |> findings settings,
        (fun f -> Assert.DoesNotContain("EntryPoint", f.Text))
    )

[<Fact>]
let ``VSTest's entry point beside the platform's, and none at all`` () =
    let withVSTests (entryPoint: Restored.EntryPoint) =
        { entryPoint with
            IsVSTestsGenerated = true
        }

    let finding =
        [ lib; onPlatform "A" nunit |> withEntryPoint withVSTests [] ]
        |> findings settings
        |> only Problem

    Assert.StartsWith("A/A.fsproj (net10.0) has GenerateProgramFile set to true", finding.Text)
    Assert.StartsWith("Set GenerateProgramFile to false", Assert.Single finding.Fix)

    // With the platform's off, the project's own is still one too many.
    let own =
        [
            lib
            onPlatform "A" nunit
            |> withEntryPoint (turnedOff >> withVSTests) [ ownIn true "net10.0" ]
        ]
        |> findings settings
        |> only Problem

    Assert.Contains("and GenerateProgramFile set to true", own.Text)
    // Removing it isn't enough: the package sets it.
    Assert.StartsWith("Set GenerateProgramFile to false", Assert.Single own.Fix)

    // Without one of its own, VSTest's is the only one, and runs nothing.
    let empty =
        [ lib; onPlatform "A" nunit |> withEntryPoint (turnedOff >> withVSTests) [] ]
        |> findings settings
        |> only Problem

    Assert.Contains("which does nothing: a run can't start its tests", empty.Text)

    Assert.StartsWith(
        "Remove GenerateTestingPlatformEntryPoint from the project, and set GenerateProgramFile to false",
        Assert.Single empty.Fix
    )

    // The same where nothing would generate another.
    let itself =
        { onPlatform "A" [] with
            Restored = (program "A" [ "microsoft.testing.platform", "2.5.3" ]).Restored
        }

    let alone =
        [ lib; itself |> withEntryPoint (turnedOff >> withVSTests) [] ]
        |> findings settings
        // Its framework is a warning.
        |> List.filter (fun f -> f.Level = Problem)
        |> List.exactlyOne

    Assert.StartsWith("Set GenerateProgramFile to false", Assert.Single alone.Fix)

    let none =
        [ lib; onPlatform "A" nunit |> withEntryPoint turnedOff [] ]
        |> findings settings
        |> only Warning

    Assert.StartsWith("A/A.fsproj (net10.0) has GenerateTestingPlatformEntryPoint set to false", none.Text)

    // Nobody looked for a C# project's.
    let csharp =
        let project = onPlatform "A" nunit |> withEntryPoint turnedOff []

        { project with
            Facts = { project.Facts with IsFSharp = false }
        }

    Assert.All([ lib; csharp ] |> findings settings, (fun f -> Assert.Equal(Fine, f.Level)))

// ---- The framework a library is mutated for ----

/// A test project that uses these projects for these frameworks.
let private using (references: (string * string) list) (project: Project) =
    { project with
        Facts =
            { project.Facts with
                References = references |> List.map (fst >> pathOf)
            }
        Restored =
            project.Restored
            |> Result.map (fun r ->
                { r with
                    Frameworks =
                        r.Frameworks
                        |> List.map (fun f ->
                            { f with
                                References =
                                    references |> List.map (fun (name, used) -> pathOf name, used) |> Map.ofList
                            })
                })
    }

let private askingFor (framework: string) =
    settingsWith
        { noCommandLineSettings with
            TargetFramework = Some framework
        }

[<Fact>]
let ``a library that's mutated for another framework than the tests use is a warning, with the option`` () =
    let several = lib |> targeting [ "netstandard2.0"; "net10.0" ]
    let tests = onPlatform "A" nunit |> using [ "Lib", "net10.0" ]
    let finding = [ several; tests ] |> findings settings |> only Warning

    Assert.StartsWith(
        "Lib/Lib.fsproj (for netstandard2.0) would be analyzed for another framework than the tests use, net10.0.",
        finding.Text
    )

    Assert.StartsWith("Pass --target-framework net10.0,", Assert.Single finding.Fix)

    // With it, and where the first is the one they use.
    Assert.All([ several; tests ] |> findings (askingFor "net10.0"), (fun f -> Assert.Equal(Fine, f.Level)))
    let onFirst = onPlatform "A" nunit |> using [ "Lib", "netstandard2.0" ]
    let fine = [ several; onFirst ] |> findings settings
    Assert.All(fine, (fun f -> Assert.Equal(Fine, f.Level)))

    Assert.Contains(
        "Lib/Lib.fsproj targets netstandard2.0, net10.0; it's analyzed for netstandard2.0. --target-framework picks another.",
        fine |> List.map _.Text
    )

[<Fact>]
let ``libraries with the same advice are one finding, and no framework is advised that a test project lacks`` () =
    let other =
        { library "Other" [] [] with
            Unlisted = None
        }
        |> targeting [ "net8.0"; "net9.0"; "net10.0" ]

    let several = lib |> targeting [ "netstandard2.0"; "net10.0" ]

    let tests = onPlatform "A" nunit |> using [ "Lib", "net10.0"; "Other", "net10.0" ]

    let finding = [ several; other; tests ] |> findings settings |> only Warning
    Assert.StartsWith("2 projects would be analyzed for another framework", finding.Text)
    Assert.Contains("\n  Lib/Lib.fsproj (for netstandard2.0)\n  Other/Other.fsproj (for net8.0)", finding.Text)

    // These would then have nothing to run.
    let multi =
        let project = onPlatform "B" nunit |> targeting [ "net8.0"; "net9.0" ]

        { project with
            Facts =
                { project.Facts with
                    TestFrameworks = [ "net8.0"; "net9.0" ]
                }
        }

    let without =
        [ several; onPlatform "A" nunit |> using [ "Lib", "net10.0" ]; multi ]
        |> findings settings
        |> only Warning

    Assert.Empty without.Fix

    // This one builds for it, but isn't a test application there.
    let partly =
        let project = onPlatform "B" nunit |> targeting [ "net8.0"; "net10.0" ]

        { project with
            Facts =
                { project.Facts with
                    TestFrameworks = [ "net8.0" ]
                }
        }

    let advice =
        [ several; onPlatform "A" nunit |> using [ "Lib", "net10.0" ]; partly ]
        |> findings settings
        |> List.filter _.Text.Contains("would be analyzed")
        |> List.exactlyOne

    Assert.Empty advice.Fix

[<Fact>]
let ``no framework is advised that's wrong for another library`` () =
    let library name frameworks =
        { library name [] [] with
            Unlisted = None
        }
        |> targeting frameworks

    // Each for one framework, whatever is asked for.
    let tests name used framework =
        let project = onPlatform name nunit |> using [ used, framework ]

        { project with
            Facts =
                { project.Facts with
                    TargetFramework = framework
                    TestFrameworks = [ framework ]
                }
            Restored =
                project.Restored
                |> Result.map (fun r ->
                    { r with
                        Frameworks = r.Frameworks |> List.map (fun f -> { f with Framework = framework })
                    })
        }

    let projects (other: string list) =
        [
            library "One" [ "net8.0"; "net9.0" ]
            library "Two" other
            tests "A" "One" "net9.0"
            tests "B" "Two" "net10.0"
        ]

    let advice (other: string list) =
        projects other
        |> findings settings
        |> List.filter _.Text.Contains("would be analyzed")
        |> List.exactlyOne

    // Two is right as it is, and wouldn't be with One's.
    Assert.Empty (advice [ "net10.0"; "net9.0" ]).Fix
    // This one has no other to take.
    Assert.StartsWith("Pass --target-framework net9.0", Assert.Single (advice [ "net10.0" ]).Fix)

    // Each needs its own, and a run takes one.
    let apart =
        [
            library "One" [ "netstandard2.0"; "net9.0" ]
            library "Two" [ "netstandard2.0"; "net10.0" ]
            tests "A" "One" "net9.0"
            tests "B" "Two" "net10.0"
        ]
        |> findings settings
        |> List.filter _.Text.Contains("would be analyzed")

    Assert.Equal<string list>(
        [
            "Pass --target-framework net9.0 in a run of its own, with --project for it: no framework suits every project."
            "Pass --target-framework net10.0 in a run of its own, with --project for it: no framework suits every project."
        ],
        apart |> List.collect _.Fix
    )

    // The tests use Two only for net10.0: for net9.0 they wouldn't reach it.
    let partly =
        let project =
            onPlatform "A" nunit
            |> targeting [ "net9.0"; "net10.0" ]
            |> using [ "One", ""; "Two", "" ]

        let usedFor framework names =
            names |> List.map (fun name -> pathOf name, framework) |> Map.ofList

        { project with
            Facts =
                { project.Facts with
                    TestFrameworks = [ "net9.0"; "net10.0" ]
                }
            Restored =
                project.Restored
                |> Result.map (fun r ->
                    { r with
                        Frameworks =
                            [ "net9.0", [ "One" ]; "net10.0", [ "One"; "Two" ] ]
                            |> List.map (fun (framework, names) ->
                                { r.Frameworks.Head with
                                    Framework = framework
                                    References = usedFor framework names
                                })
                    })
        }

    let finding =
        [
            library "One" [ "net8.0"; "net9.0"; "net10.0" ]
            library "Two" [ "net10.0"; "net9.0" ]
            partly
        ]
        |> findings settings
        |> List.filter _.Text.Contains("would be analyzed")
        |> List.exactlyOne

    Assert.StartsWith("Pass --target-framework net10.0", Assert.Single finding.Fix)

[<Fact>]
let ``a library with one framework is mutated for it, whatever NuGet calls it`` () =
    let one =
        { lib with
            Facts =
                { lib.Facts with
                    TargetFramework = "net10.0-windows"
                }
        }

    // NuGet records a reference's framework without its platform.
    let tests = onPlatform "A" nunit |> using [ "Lib", "net10.0" ]
    Assert.All([ one; tests ] |> findings settings, (fun f -> Assert.Equal(Fine, f.Level)))

    Assert.All(
        [ lib |> targeting [ "net10.0-windows" ]; tests ] |> findings settings,
        (fun f -> Assert.Equal(Fine, f.Level))
    )

[<Fact>]
let ``a platform's version decides which of a library's frameworks the tests use`` () =
    // What's said of a library with net10.0 and this one, which these tests use.
    let warned (specific: string) (tested: string) =
        let tests =
            let project = onPlatform "A" nunit |> using [ "Lib", "net10.0" ]

            { project with
                Facts =
                    { project.Facts with
                        TargetFramework = tested
                        TestFrameworks = [ tested ]
                    }
                Restored =
                    project.Restored
                    |> Result.map (fun r ->
                        { r with
                            Frameworks = r.Frameworks |> List.map (fun f -> { f with Framework = tested })
                        })
            }

        [ lib |> targeting [ "net10.0"; specific ]; tests ]
        |> findings settings
        |> List.exists _.Text.Contains("would be analyzed")

    Assert.True(warned "net10.0-windows" "net10.0-windows")
    Assert.True(warned "net10.0-windows10.0.19041.0" "net10.0-windows10.0.22621.0")
    Assert.True(warned "net10.0-windows10.0.19041.0" "net10.0-windows10.0.19041")
    Assert.True(warned "net10.0-windows7.0" "net10.0-windows")
    // NuGet gives them net10.0 then: 7.0 is Windows' default.
    Assert.False(warned "net10.0-windows10.0.19041.0" "net10.0-windows")
    Assert.False(warned "net10.0-windows10.0.22621.0" "net10.0-windows10.0.19041.0")
    Assert.False(warned "net10.0-android" "net10.0-windows")

// ---- Paket, Stryker.NET and the ranking's command ----

[<Fact>]
let ``a Paket too old for a project's framework is a problem`` () =
    let onPaket (frameworks: string list) (project: Project) =
        { project with
            Restored = project.Restored |> Result.map (fun r -> { r with Asked = None })
        }
        |> targeting frameworks

    let check version projects =
        checkPaketVersion settings [ "fantomas", "8.1.3"; "Paket", version ] projects

    let net10 = lib |> onPaket [ "netstandard2.0"; "net10.0" ]
    let net11 = onPlatform "A" nunit |> onPaket [ "net10.0"; "net11.0-windows" ]
    let finding = Assert.Single(check "9.0.2" [ net10 ])
    Assert.Equal(Problem, finding.Level)

    Assert.Equal("Lib/Lib.fsproj targets net10.0, which Paket 9.0.2 doesn't know, so its restore fails.", finding.Text)

    Assert.StartsWith("Update Paket to 10.0.1 or later", Assert.Single finding.Fix)

    Assert.Equal(
        "A/A.fsproj targets net11.0-windows, which Paket 11.0.1 doesn't know, so its restore fails.",
        (Assert.Single(check "11.0.1" [ net10; net11 ])).Text
    )

    Assert.Equal(2, (check "9.0.2" [ net10; net11 ]).Length)
    Assert.Empty(check "10.0.1" [ net10 ])
    // It knew them before the release.
    Assert.Empty(check "10.0.0-alpha011" [ net10 ])
    Assert.Empty(check "12.0.0-alpha001" [ net11 ])
    Assert.Empty(check "12.0.0" [ net10; net11 ])
    Assert.Empty(check "8.0.3" [ lib |> onPaket [ "net8.0"; "net472"; "netstandard2.0" ] ])
    let on (framework: string) = [ lib |> onPaket [ framework ] ]
    Assert.Single(check "7.2.1" (on "net8.0")) |> ignore
    Assert.Empty(check "8.0.0" (on "net8.0"))
    Assert.Contains("Update Paket to 9.0.0", Assert.Single (Assert.Single(check "8.0.3" (on "net9.0"))).Fix)
    Assert.Empty(check "9.0.0" (on "net9.0"))
    // Those that don't use it, and one that the tool manifests don't have.
    Assert.Empty(check "9.0.2" [ lib ])
    Assert.Empty(checkPaketVersion settings [] [ net10 ])

[<Fact>]
let ``projects without Paket's file are told Paket's steps`` () =
    let check tools isNeeded names =
        checkPaketTargets settings tools (Some isNeeded) (names |> List.map pathOf)

    Assert.Empty(check [] true [])
    let finding = Assert.Single(check [ "paket", "12.0.1" ] true [ "Lib"; "A" ])
    Assert.Equal(Problem, finding.Level)
    Assert.StartsWith("2 projects import Paket's file .paket/Paket.Restore.targets, which isn't there", finding.Text)
    Assert.StartsWith("Run `dotnet tool restore`, then `dotnet paket restore`", finding.Fix.Head)

    // Not this machine's way to run it, then.
    let unknown = Assert.Single(check [] false [ "Lib" ])
    Assert.Equal(Warning, unknown.Level)
    Assert.DoesNotContain("dotnet paket", unknown.Fix.Head)

    let maybe = Assert.Single(checkPaketTargets settings [] None [ pathOf "Lib" ])
    Assert.Equal(Warning, maybe.Level)
    Assert.EndsWith("so a run leaves it out, or stops if the tests need it.", maybe.Text)

    let error (file: string) =
        $"/r/Lib/Lib.fsproj(9,3): error MSB4019: The imported project \"/r/.paket/{file}\" was not found."

    Assert.True(lacksPaket (error "Paket.Restore.targets"))
    Assert.False(lacksPaket (error "other.targets"))

[<Fact>]
let ``Stryker.NET is looked for only for C#, and never a warning`` () =
    let check tools globals csharp =
        checkStryker
            settings
            (Ok tools)
            (Ok globals)
            (csharp |> List.map (fun name -> Path.Combine(root, $"{name}.csproj")))

    Assert.Empty(check [ "dotnet-stryker", "5.2.0" ] [] [])

    let found =
        Assert.Single(check [ "dotnet-stryker", "5.2.0" ] [ "dotnet-stryker", "4.9.0" ] [ "C" ])

    Assert.Equal((Fine, "Stryker.NET 5.2.0, for C# (C.csproj): Instar mutates only F#."), (found.Level, found.Text))
    Assert.Contains("4.9.0", (Assert.Single(check [] [ "dotnet-stryker", "4.9.0" ] [ "C" ])).Text)
    let missing = Assert.Single(check [] [ "dotnet-script", "2.0.0" ] [ "C"; "D" ])
    Assert.Equal(Fine, missing.Level)
    Assert.Contains("`dotnet tool install dotnet-stryker`", missing.Text)

    // A manifest that can't be read would fail that too.
    let unknown =
        Assert.Single(checkStryker settings (Error "") (Ok []) [ Path.Combine(root, "C.csproj") ])

    Assert.Contains("whether it's installed can't be told", unknown.Text)

[<Fact>]
let ``ranking is optional: its command is a warning only when instar.json names it`` () =
    let level isDefault command = (checkRanking isDefault command).Level
    Assert.Equal(Fine, level true (NotFound "`claude` isn't on PATH"))
    Assert.Equal(Warning, level false (NotFound "/r/claude (ai.command) doesn't exist"))
    Assert.Equal(Fine, level true (Answered("/bin/claude", "2.1.319")))
    Assert.Equal(Fine, level false (Found "/r/claude"))
    Assert.Equal(Warning, level true (NoAnswer "`/bin/claude --version` failed (exit code 1)"))
    Assert.Contains("/bin/claude (2.1.319)", (checkRanking true (Answered("/bin/claude", "2.1.319"))).Text)

/// What `doctor` ran of the ranking's command, and what it says, with this command found. The scene has no solution.
let private ranked (config: string option) (found: string) (kept: string list) =
    let outcome =
        RankTests.instar
            { RankTests.scene with
                // On a terminal too, it doesn't ask.
                Terminal = true
                Config = config
                Found = Ok found
                Kept = kept
            }
            [ "doctor" ]

    Assert.Equal(0, outcome.Asked)
    outcome.Seen |> List.map (fun seen -> seen.Program, seen.Arguments, seen.Input), outcome.Out

[<Fact>]
let ``doctor asks a command on PATH its version, and nothing else`` () =
    let ran, out = ranked None RankTests.fakeCommand []
    Assert.Equal<(string * string list * string) list>([ RankTests.fakeCommand, [ "--version" ], "" ], ran)
    Assert.Contains($"would use {RankTests.fakeCommand} (2.1.319 (Claude Code)).", out)

[<Fact>]
let ``doctor warns of a model that ranking can't use`` () =
    let ran, out =
        ranked (Some "{ \"ai\": { \"model\": \"claude sonnet\" } }") RankTests.fakeCommand []

    Assert.Empty ran
    Assert.Contains("warning  Ranking with AI wouldn't work: ai.model \"claude sonnet\" isn't a model id", out)

[<Fact>]
let ``doctor runs a command that instar.json names only with consent kept`` () =
    // By a path, or a program on PATH, for which `--version` can mean anything (`yes`).
    for command in [ "tools/claude"; "yes" ] do
        let config = Some $"{{ \"ai\": {{ \"command\": \"{command}\" }} }}"
        let ran, out = ranked config RankTests.fakeCommand []
        Assert.Empty ran
        Assert.Contains($"would use {RankTests.fakeCommand}. It wasn't asked its version", out)

    let config = Some "{ \"ai\": { \"command\": \"tools/claude\" } }"
    let ran, out = ranked config RankTests.fakeCommand [ RankTests.fakeCommand ]
    Assert.Equal<(string * string list * string) list>([ RankTests.fakeCommand, [ "--version" ], "" ], ran)
    Assert.Contains("(2.1.319 (Claude Code))", out)

[<Fact>]
let ``a command is in the repository if any link on its way is`` () =
    // Creating links on Windows takes a privilege.
    if not (OperatingSystem.IsWindows()) then
        RankTests.withTempDir "instar-doctor-" (fun dir ->
            let dir = Paths.physical dir

            for folder in [ "repo/tools"; "repository"; "bin" ] do
                Directory.CreateDirectory(Path.Combine(dir, folder)) |> ignore

            let file (path: string) =
                File.WriteAllText(Path.Combine(dir, path), "")
                path

            let link (path: string) (target: string) =
                File.CreateSymbolicLink(Path.Combine(dir, path), target) |> ignore
                path

            let isIn (path: string) =
                leadsThrough (Path.Combine(dir, "repo")) (Path.Combine(dir, path))

            let real = file "bin/real"
            Assert.True(isIn (file "repo/tools/claude"))
            Assert.False(isIn real)
            // A name that starts the same.
            Assert.False(isIn (file "repository/claude"))
            Assert.False(isIn (link "bin/elsewhere" "real"))
            Assert.True(isIn (link "bin/direct" "../repo/tools/claude"))
            Assert.True(isIn (link "bin/twice" "direct"))
            // The clone's own link leads out again.
            link "repo/tools/out" "../../bin/real" |> ignore
            Assert.True(isIn (link "bin/through" "../repo/tools/out"))
            // By a folder's link, and by one of the clone's folders that's a link out.
            let linkFolder (path: string) (target: string) =
                Directory.CreateSymbolicLink(Path.Combine(dir, path), target) |> ignore

            linkFolder "linked" "repo/tools"
            Assert.True(isIn "linked/claude")
            linkFolder "repo/away" "../bin"
            linkFolder "home" (Path.Combine(dir, "repo", "away"))
            Assert.True(isIn "home/real")
            linkFolder "again" "."
            Assert.False(isIn "again/bin/real")
            Assert.True(isIn "again/repo/away/real")
            // One that leads nowhere.
            Assert.False(isIn (link "bin/round" "round")))

[<Fact>]
let ``a repository at a root holds every command on it`` () =
    let root = Path.GetPathRoot(Path.GetTempPath())
    Assert.True(leadsThrough root (Path.Combine(root, "bin", "claude")))

[<Fact>]
let ``a submodule is in its outer repository, and no other`` () =
    RankTests.withTempDir "instar-doctor-" (fun dir ->
        let dir = Paths.physical dir
        // With Windows' separators there.
        let at (path: string) = Path.GetFullPath(path, dir)

        for folder in [ "home/.git"; "home/outer/.git"; "home/outer/lib"; "tree" ] do
            Directory.CreateDirectory(at folder) |> ignore

        File.WriteAllText(at "home/outer/lib/.git", "gitdir: ../.git/modules/lib")
        // A worktree has a file too.
        File.WriteAllText(at "tree/.git", "gitdir: ../home/outer/.git/worktrees/tree")

        // The folder above has a repository of its own, which this one isn't part of.
        Assert.Equal<string list>([ at "home/outer/lib"; at "home/outer" ], enclosing (at "home/outer/lib"))
        Assert.Equal<string list>([ at "home/outer" ], enclosing (at "home/outer"))
        Assert.Equal<string list>([ at "tree"; at "home/outer" ], enclosing (at "tree"))
        File.WriteAllText(at "tree/.git", "")
        Assert.Equal<string list>([ at "tree" ], enclosing (at "tree")))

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

/// This machine without a command to rank with, whatever it has.
let private noRanking =
    { CommandLine.host with
        Rank =
            { CommandLine.host.Rank with
                ConsentFolder = fun () -> failwith "the consent store isn't needed"
                Machine =
                    {
                        Find = fun command -> Error $"`{command}` isn't on PATH"
                        Run = fun program _ _ _ _ _ -> failwith $"{program} was run"
                    }
            }
    }

/// Runs `instar doctor` in a new solution of Lib and Tests, which `write` writes: the exit code, what it wrote, and
/// that it changed no file. The ranking's command is `host`'s.
let private doctorWith (host: CommandLine.Host) (write: string -> unit) (args: string list) =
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

        let code =
            CommandLine.runWith host CancellationToken.None dir out err (Array.ofList ("doctor" :: args))

        Assert.Equal("", err.ToString())
        Assert.Equal<(string * string)[]>(before, tree dir)
        code, out.ToString().ReplaceLineEndings "\n"
    finally
        try
            Directory.Delete(dir, true)
        with _ ->
            ()

let private doctorIn = doctorWith noRanking

[<Fact>]
let ``doctor: a command that PATH finds inside the repository isn't run without consent`` () =
    // As with `node_modules/.bin` on PATH. The folder is given by its link where there's one (macOS's /var).
    let mutable folder = ""

    let host =
        { noRanking with
            Rank =
                { noRanking.Rank with
                    ConsentFolder = fun () -> Error "HOME isn't set"
                    Machine =
                        { noRanking.Rank.Machine with
                            Find = fun _ -> Ok(Path.Combine(folder, "bin", "claude"))
                        }
                }
        }

    let _, out =
        doctorWith
            host
            (fun dir ->
                folder <- dir
                Directory.CreateDirectory(Path.Combine(dir, "bin")) |> ignore
                writeProject dir "Tests" "" toLib (Some []))
            []

    Assert.Contains("It wasn't asked its version", out)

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
    Assert.Contains("ok       Ranking with AI, which is optional, isn't set up: `claude` isn't on PATH.\n", out)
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

/// Adds an import of the file that Paket adds, which isn't there.
let private importPaket (dir: string) (name: string) =
    let project = Path.Combine(dir, name, $"{name}.fsproj")

    File.WriteAllText(
        project,
        File
            .ReadAllText(project)
            .Replace("</Project>", "<Import Project=\"../.paket/Paket.Restore.targets\" /></Project>")
    )

[<Fact>]
let ``doctor: without Paket's file, the fix is Paket's restore, not dotnet's`` () =
    let write (dir: string) =
        writeProject dir "Tests" "<OutputType>Exe</OutputType>" toLib (Some [])

        for name in [ "Lib"; "Tests" ] do
            importPaket dir name

        File.WriteAllText(
            Path.Combine(dir, "dotnet-tools.json"),
            "{ \"version\": 1, \"isRoot\": true, \"tools\": { \"paket\": { \"version\": \"12.0.1\", \"commands\": [ \"paket\" ] } } }"
        )

    let code, out = doctorIn write []
    Assert.Contains("problem  2 projects import Paket's file .paket/Paket.Restore.targets", out)
    Assert.Contains("  1. Run `dotnet tool restore`, then `dotnet paket restore`, which adds it.\n", out)
    Assert.DoesNotContain("dotnet restore", out)
    Assert.DoesNotContain("no test projects found", out)
    Assert.Contains("1 problem would stop", out)
    Assert.Equal(ExitCode.CannotRun, code)

[<Fact>]
let ``doctor: a library without Paket's file is a problem when the run needs it`` () =
    let write (references: string) (dir: string) =
        writeProject
            dir
            "Tests"
            "<OutputType>Exe</OutputType><IsTestingPlatformApplication>true</IsTestingPlatformApplication>"
            references
            (Some [ "NUnit", "5.0.0" ])

        importPaket dir "Lib"

    let code, out = doctorIn (write toLib) []
    Assert.Contains("problem  Lib/Lib.fsproj imports Paket's file", out)
    Assert.Equal(ExitCode.CannotRun, code)

    // Unless Tests is restored, it can't be told that it's one, but it may be.
    let _, out =
        doctorIn
            (fun dir ->
                write "" dir
                File.Delete(Path.Combine(dir, "Tests", "obj", "project.assets.json"))
                let project = Path.Combine(dir, "Tests", "Tests.fsproj")
                File.WriteAllText(project, File.ReadAllText(project).Replace("IsTestingPlatformApplication", "Other")))
            []

    Assert.Contains("warning  Lib/Lib.fsproj imports Paket's file", out)

    let _, out =
        doctorIn
            (fun dir ->
                write toLib dir
                File.Delete(Path.Combine(dir, "Tests", "obj", "project.assets.json"))
                let project = Path.Combine(dir, "Tests", "Tests.fsproj")
                File.WriteAllText(project, File.ReadAllText(project).Replace("IsTestingPlatformApplication", "Other")))
            []

    Assert.Contains("so a run leaves it out, or stops if the tests need it.", out)

    // Nor when it moved to the platform since its restore.
    let _, out =
        doctorIn
            (fun dir ->
                writeProject dir "Tests" "<OutputType>Exe</OutputType>" "" (Some [])
                let project = Path.Combine(dir, "Tests", "Tests.fsproj")

                File.WriteAllText(
                    project,
                    File
                        .ReadAllText(project)
                        .Replace("<ItemGroup>", "<ItemGroup><PackageReference Include=\"NUnit\" Version=\"5.0.0\" />")
                )

                importPaket dir "Lib")
            []

    Assert.Contains("warning  Lib/Lib.fsproj imports Paket's file", out)

    // It's there, so the import is what's wrong.
    let _, out =
        doctorIn
            (fun dir ->
                write toLib dir
                Directory.CreateDirectory(Path.Combine(dir, ".paket")) |> ignore
                File.WriteAllText(Path.Combine(dir, ".paket", "Paket.Restore.targets"), "<Project />")
                let project = Path.Combine(dir, "Lib", "Lib.fsproj")
                File.WriteAllText(project, File.ReadAllText(project).Replace("../.paket", "../../.paket")))
            []

    Assert.DoesNotContain("which isn't there", out)
    Assert.Contains("problem  MSBuild can't evaluate Lib/Lib.fsproj, which the tests need.", out)

    // Tests can't be evaluated before a restore, which may give it the file.
    let _, out =
        doctorIn
            (fun dir ->
                writeProject dir "Tests" "" "" None
                let project = Path.Combine(dir, "Tests", "Tests.fsproj")

                File.WriteAllText(
                    project,
                    File
                        .ReadAllText(project)
                        .Replace("</Project>", "<Import Project=\"obj/package.targets\" /></Project>")
                )

                importPaket dir "Lib")
            []

    Assert.Contains("warning  Lib/Lib.fsproj imports Paket's file", out)

    // Tests that aren't on the platform stop the run, not this.
    let code, out =
        doctorIn
            (fun dir ->
                writeProject
                    dir
                    "Tests"
                    "<IsTestProject>true</IsTestProject>"
                    ""
                    (Some [ "Microsoft.NET.Test.Sdk", "18.0.1"; "xunit", "2.9.3" ])

                importPaket dir "Lib")
            []

    Assert.Contains("warning  Lib/Lib.fsproj imports Paket's file", out)
    Assert.Contains("problem  Tests/Tests.fsproj", out)
    Assert.Equal(ExitCode.CannotRun, code)

    // A run leaves it out, if nothing asks for it, and here has nothing else to mutate.
    let code, out = doctorIn (write "") []
    Assert.Contains("warning  Lib/Lib.fsproj imports Paket's file", out)
    Assert.Contains("problem  no F# projects to mutate", out)
    Assert.Equal(ExitCode.CannotRun, code)
    let _, out = doctorIn (write "") [ "--project"; "Lib/Lib.fsproj" ]
    Assert.Contains("problem  Lib/Lib.fsproj imports Paket's file", out)

[<Fact>]
let ``doctor: a Paket too old for the projects is found before a restore, which it fails`` () =
    let write (onPaket: string) (dir: string) =
        writeProject dir "Tests" "" (if onPaket = "Tests" then toLib else "") None
        let folder = Directory.CreateDirectory(Path.Combine(dir, ".paket")).FullName

        // What `doctor` reads of the real one.
        File.WriteAllText(
            Path.Combine(folder, "Paket.Restore.targets"),
            "<Project><PropertyGroup><PaketRestoreCacheFile>$(MSBuildThisFileDirectory)../paket-files/paket.restore.cached</PaketRestoreCacheFile><PaketLockFilePath>$(MSBuildThisFileDirectory)../paket.lock</PaketLockFilePath></PropertyGroup></Project>"
        )

        importPaket dir onPaket
        File.WriteAllText(Path.Combine(dir, onPaket, "paket.references"), "Expecto")

        File.WriteAllText(
            Path.Combine(dir, "dotnet-tools.json"),
            "{ \"version\": 1, \"isRoot\": true, \"tools\": { \"paket\": { \"version\": \"9.0.2\", \"commands\": [ \"paket\" ] } } }"
        )

    let code, out = doctorIn (write "Tests") []
    Assert.Contains("problem  Tests/Tests.fsproj targets net10.0, which Paket 9.0.2 doesn't know", out)
    Assert.Contains("warning  Not restored: Tests/Tests.fsproj.", out)
    Assert.Equal(ExitCode.CannotRun, code)

    // Paket 9 runs this instead, whatever its version.
    let _, out =
        doctorIn
            (fun dir ->
                write "Tests" dir
                File.WriteAllText(Path.Combine(dir, ".paket", "paket.exe"), ""))
            []

    Assert.DoesNotContain("which Paket 9.0.2 doesn't know", out)

    // A run restores the solution, but with "tests" only those and what they reference.
    let _, out = doctorIn (write "Lib") []
    Assert.Contains("which Paket 9.0.2 doesn't know", out)

    let _, out =
        doctorIn (write "Lib") [ "--tests"; "Tests/Tests.fsproj"; "--project"; "Lib/Lib.fsproj" ]

    Assert.DoesNotContain("which Paket 9.0.2 doesn't know", out)

[<Fact>]
let ``doctor: an entry point is found in what the project compiles`` () =
    let write (properties: string) (main: string) (dir: string) =
        writeProject
            dir
            "Tests"
            $"<OutputType>Exe</OutputType><IsTestingPlatformApplication>true</IsTestingPlatformApplication>{properties}"
            (toLib + "<Compile Include=\"Tests.fs;Main.fs\" />")
            (Some [ "NUnit", "5.0.0"; "Microsoft.Testing.Platform.MSBuild", "2.5.3" ])

        File.WriteAllText(Path.Combine(dir, "Tests", "Tests.fs"), "module Tests\n// [<EntryPoint>]\nlet a = 1\n")
        File.WriteAllText(Path.Combine(dir, "Tests", "Main.fs"), main)
        // Not compiled.
        File.WriteAllText(Path.Combine(dir, "Tests", "Old.fs"), "module Old\n[<EntryPoint>]\nlet main _ = 0\n")

    let own =
        "module Main\n#if NET10_0 && MINE\n[<EntryPoint>]\nlet main _ = 0\n#endif\n"

    let code, out =
        doctorIn (write "<DefineConstants>$(DefineConstants);MINE</DefineConstants>" own) []

    Assert.Contains("problem  Tests/Tests.fsproj (net10.0) has its own [<EntryPoint>], in Tests/Main.fs:3, and", out)
    Assert.Equal(ExitCode.CannotRun, code)

    let code, out = doctorIn (write "" own) []
    Assert.DoesNotContain("EntryPoint", out)
    Assert.Equal(ExitCode.Success, code)

[<Fact>]
let ``doctor: a mixed solution's C# is Stryker.NET's`` () =
    let _, out =
        doctorIn
            (fun dir ->
                writeProject dir "Tests" "" toLib (Some [])
                Directory.CreateDirectory(Path.Combine(dir, "C")) |> ignore

                File.WriteAllText(
                    Path.Combine(dir, "C", "C.csproj"),
                    "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>"
                )

                let solution = Path.Combine(dir, "S.slnx")

                File.WriteAllText(
                    solution,
                    File.ReadAllText(solution).Replace("</Solution>", "<Project Path=\"C/C.csproj\" /></Solution>")
                )

                File.WriteAllText(
                    Path.Combine(dir, "dotnet-tools.json"),
                    "{ \"version\": 1, \"isRoot\": true, \"tools\": { \"dotnet-stryker\": { \"version\": \"5.2.0\", \"commands\": [ \"dotnet-stryker\" ] } } }"
                ))
            []

    Assert.Contains("ok       Stryker.NET 5.2.0, for C# (C/C.csproj): Instar mutates only F#.\n", out)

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
