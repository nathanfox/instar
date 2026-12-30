module Instar.Cli.Tests.RunTests

open Xunit
open Instar.Cli
open Instar.Config
open Instar.Config.Settings
open Instar.FSharp.Generator

let private settings sample seed =
    match Settings.merge "/work" None ConfigFile.empty noCommandLineSettings with
    | Ok s -> { s with Sample = sample; Seed = seed }
    | Error e -> failwithf "%A" e

let private live = [ 1..100 ]

[<Fact>]
let ``without --sample every live mutant runs`` () =
    let run, notRun, seed = Run.sample (settings None None) live
    Assert.Equal<int list>(live, run)
    Assert.Empty notRun
    Assert.Equal(None, seed)

[<Fact>]
let ``a sample has no repeats, and the rest are reported as not run with the command that repeats it`` () =
    let run, notRun, seed = Run.sample (settings (Some 10) (Some 7)) live
    Assert.Equal(10, run.Length)
    Assert.Equal(10, List.distinct run |> List.length)
    Assert.Equal<int list>(List.sort run, run)
    Assert.Equal(90, notRun.Count)
    Assert.Equal(Some 7, seed)
    Assert.True(run |> List.forall (notRun.ContainsKey >> not))
    Assert.Equal("not in the sample (--sample 10 --seed 7)", notRun[notRun.Keys |> Seq.head])

[<Fact>]
let ``a per-class sample leaves the choice to the host: every live mutant goes to it, with a seed`` () =
    let s =
        { settings None (Some 3) with
            SamplePerClass = Some 5
        }

    let run, notRun, seed = Run.sample s live
    Assert.Equal<int list>(live, run)
    Assert.Empty notRun
    Assert.Equal(Some 3, seed)

    let _, _, chosen =
        Run.sample
            { settings None None with
                SamplePerClass = Some 5
            }
            live

    Assert.True(chosen.IsSome)

[<Fact>]
let ``the same seed gives the same sample, another seed another one`` () =
    let first, _, _ = Run.sample (settings (Some 10) (Some 7)) live
    let again, _, _ = Run.sample (settings (Some 10) (Some 7)) live
    let other, _, _ = Run.sample (settings (Some 10) (Some 8)) live
    Assert.Equal<int list>(first, again)
    Assert.NotEqual<int list>(first, other)

[<Fact>]
let ``without --seed a seed is chosen and returned, so the sample can be repeated`` () =
    let run, _, seed = Run.sample (settings (Some 10) None) live
    Assert.True seed.IsSome
    let again, _, _ = Run.sample (settings (Some 10) seed) live
    Assert.Equal<int list>(run, again)

[<Fact>]
let ``a sample as large as the mutants runs them all`` () =
    let run, notRun, _ = Run.sample (settings (Some 100) (Some 1)) live
    Assert.Equal<int list>(live, run)
    Assert.Empty notRun

let private project path references : Discovery.ProjectFacts =
    {
        Path = path
        IsFSharp = true
        IsTestProject = false
        IsTestApplication = false
        TestFrameworks = []
        Unevaluated = []
        TargetFramework = "net10.0"
        TargetFrameworks = []
        References = references
    }

[<Fact>]
let ``two projects with one name in the build are refused, ignoring case`` () =
    let lib = project "/r/src/Lib/Lib.fsproj" []
    let other = project "/r/other/lib/lib.fsproj" []
    let tests = project "/r/tests/T/T.fsproj" [ lib.Path; other.Path ]

    match Run.checkNames true [ lib; other; tests ] [ tests ] with
    | Error [ problem ] -> Assert.Contains("/r/other/lib/lib.fsproj, /r/src/Lib/Lib.fsproj", problem)
    | other -> failwith $"%A{other}"

[<Fact>]
let ``the name check follows references, and ignores projects outside the build`` () =
    let lib = project "/r/src/Lib/Lib.fsproj" []
    let core = project "/r/src/Core/Core.fsproj" [ lib.Path ]
    let unused = project "/r/samples/Lib/Lib.fsproj" []
    let tests = project "/r/tests/T/T.fsproj" [ core.Path ]
    Assert.Equal(Ok(), Run.checkNames true [ lib; core; unused; tests ] [ tests ])

    let deep = project "/r/deep/Lib/Lib.fsproj" []

    let core2 =
        { core with
            References = [ lib.Path; deep.Path ]
        }

    Assert.True(Result.isError (Run.checkNames true [ lib; core2; deep; tests ] [ tests ]))

[<Fact>]
let ``the name check treats one project spelled in two cases as one only where the file system ignores case`` () =
    let lib = project "/r/src/Lib/Lib.fsproj" []
    let a = project "/r/tests/A/A.fsproj" [ lib.Path ]
    let b = project "/r/tests/B/B.fsproj" [ "/r/src/lib/Lib.fsproj" ]
    Assert.Equal(Ok(), Run.checkNames true [ lib; a; b ] [ a; b ])
    // Where case counts, `src/lib` is another folder: a second project named Lib.
    Assert.True(Result.isError (Run.checkNames false [ lib; a; b ] [ a; b ]))

[<Fact>]
let ``a test project with one framework runs as built, whatever --target-framework names`` () =
    let one = [ "net10.0", "/t/bin/net10.0/T.dll" ]
    Assert.Equal<(string * string) list>(one, Run.testTargets (Some "net9.0") one)
    Assert.Equal<(string * string) list>(one, Run.testTargets None one)

[<Fact>]
let ``--target-framework picks among a test project's frameworks, ignoring case, and none is empty`` () =
    let several = [ "net9.0", "/t/bin/net9.0/T.dll"; "net10.0", "/t/bin/net10.0/T.dll" ]

    Assert.Equal<(string * string) list>([ several[1] ], Run.testTargets (Some "NET10.0") several)
    Assert.Equal<(string * string) list>(several, Run.testTargets None several)
    Assert.Empty(Run.testTargets (Some "net8.0") several)

[<Fact>]
let ``only the frameworks a test project is a test application for are tested`` () =
    let several = [ "net9.0", "/t/bin/net9.0/T.dll"; "net10.0", "/t/bin/net10.0/T.dll" ]
    let tests = project "/r/tests/T/T.fsproj" []

    let only (frameworks: string list) =
        Run.testable
            { tests with
                TestFrameworks = frameworks
            }
            several

    Assert.Equal<(string * string) list>([ several[1] ], only [ "NET10.0" ])
    Assert.Equal<(string * string) list>(several, only [ "net9.0"; "net10.0" ])
    // A project with a `TargetFramework` lists none: it runs as built.
    Assert.Equal<(string * string) list>(several, only [])

/// The framework chosen for a project with these `TargetFramework` and `TargetFrameworks`.
let private chosen wanted framework frameworks =
    let choice =
        Run.analysisFramework
            System.IO.Path.GetFileName
            wanted
            { project "/r/src/Lib/Lib.fsproj" [] with
                TargetFramework = framework
                TargetFrameworks = frameworks
            }

    choice.Load, choice.Note

[<Fact>]
let ``without --target-framework, a project with several frameworks is analyzed for its first, and the run says so``
    ()
    =
    Assert.Equal(
        (Some "net8.0",
         Some "Note: Lib.fsproj targets net8.0, net10.0; it's analyzed for net8.0. --target-framework picks another."),
        chosen None "" [ "net8.0"; "net10.0" ]
    )

[<Fact>]
let ``--target-framework picks among a project's frameworks, ignoring case, without a note`` () =
    Assert.Equal((Some "net10.0", None), chosen (Some "NET10.0") "" [ "net8.0"; "net10.0" ])

[<Fact>]
let ``a project that doesn't list --target-framework's says what it's analyzed for`` () =
    Assert.Equal(
        (Some "net8.0",
         Some "Note: Lib.fsproj doesn't target net9.0 (it targets net8.0, net10.0); it's analyzed for net8.0."),
        chosen (Some "net9.0") "" [ "net8.0"; "net10.0" ]
    )

[<Fact>]
let ``a project that also sets a TargetFramework is analyzed for that one only, as MSBuild builds it`` () =
    let only =
        None,
        Some
            "Note: Lib.fsproj lists net8.0, net10.0, but also sets TargetFramework, so it's built and analyzed for net10.0 only."

    // Even for one it lists: the build doesn't compile it for that one.
    for wanted in [ None; Some "net8.0"; Some "net9.0" ] do
        Assert.Equal(only, chosen wanted "net10.0" [ "net8.0"; "net10.0" ])

    Assert.Equal((None, None), chosen (Some "NET10.0") "net10.0" [ "net8.0"; "net10.0" ])

[<Fact>]
let ``a project with one framework is analyzed for it, without a note`` () =
    for wanted in [ None; Some "net9.0" ] do
        Assert.Equal((None, None), chosen wanted "netstandard2.0" [])
        Assert.Equal((Some "net10.0", None), chosen wanted "" [ "net10.0" ])

[<Fact>]
let ``type errors in the analysis are said, with --target-framework where it can pick another framework`` () =
    let said framework frameworks errors =
        let lib =
            { project "/r/src/Lib/Lib.fsproj" [] with
                TargetFramework = framework
                TargetFrameworks = frameworks
            }

        Run.analysisErrors System.IO.Path.GetFileName lib "net8.0" errors

    let note count =
        $"Note: Lib.fsproj: the compiler service reported {count} analyzing it for net8.0, so mutants may be missing (see the log)."

    Assert.Equal(None, said "" [ "net8.0"; "net10.0" ] 0)

    Assert.Equal(
        Some(note "210 errors" + " --target-framework picks another framework."),
        said "" [ "net8.0"; "net10.0" ] 210
    )

    Assert.Equal(Some(note "1 error"), said "net8.0" [] 1)
    Assert.Equal(Some(note "1 error"), said "" [ "net8.0" ] 1)
    // Built for its TargetFramework only, whatever the option names.
    Assert.Equal(Some(note "1 error"), said "net8.0" [ "net8.0"; "net10.0" ] 1)

[<Fact>]
let ``a test project may reach the mutants of the projects it references, directly or not`` () =
    let core = project "/r/src/Core/Core.fsproj" []
    let app = project "/r/src/App/App.fsproj" [ core.Path ]
    let other = project "/r/src/Other/Other.fsproj" []
    let tests = project "/r/tests/T/T.fsproj" [ app.Path ]

    let site id name : Generation.NumberedSite =
        {
            Id = id
            Project = name
            File = $"/r/src/{name}/{name}.fs"
            Site =
                {
                    Kind = Sites.BooleanLiteral
                    Start = 0
                    End = 0
                    Mutants =
                        [
                            {
                                Mutator = "Boolean"
                                Replacement = "false"
                                Start = { Line = 1; Column = 1 }
                                End = { Line = 1; Column = 5 }
                                Original = "true"
                            }
                        ]
                    Enclosing = "f"
                    Generic = false
                    InlineFunction = None
                    InstanceLazy = false
                    Declaration = (1, 1)
                }
            Marker = ""
            Dropped = false
        }

    let sites = [ site 1 "Core"; site 2 "App"; site 3 "Other" ]

    Assert.Equal<int list>([ 1; 2 ], Run.reachable true [ core; app; other; tests ] sites tests.Path [ 1; 2; 3 ])
    Assert.Equal<int list>([ 2 ], Run.reachable true [ core; app; other; tests ] sites tests.Path [ 2; 3 ])
