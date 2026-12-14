module Instar.Config.Tests.SettingsTests

open System
open System.IO
open Xunit
open Instar.Config.ConfigFile
open Instar.Config.Settings

let private cli = noCommandLineSettings
let private repo = Path.GetFullPath "/repo"

let private mergeOk file cli =
    match merge repo None file cli with
    | Ok s -> s
    | Error problems -> failwith $"unexpected problems: %A{problems}"

let private problemsOf file cli =
    match merge repo None file cli with
    | Error problems -> problems
    | Ok _ -> failwith "expected problems"

let private patterns (ps: PathPattern list) = ps |> List.map (fun p -> p.Pattern)

[<Fact>]
let ``with nothing set, the defaults apply`` () =
    let s = mergeOk empty cli
    Assert.Empty(s.Mutate)
    Assert.Empty(s.Tests)
    Assert.Equal({ High = 80; Low = 60; Break = 0 }, s.Thresholds)

    Assert.Equal(
        {
            BaselineSeconds = 600
            ExtraSeconds = 30
        },
        s.Timeouts
    )

    Assert.Equal(Path.Combine(repo, ".instar"), s.Output)
    Assert.Equal(repo, s.WorkingDirectory)

[<Fact>]
let ``the command line overrides the file, and the file overrides the defaults`` () =
    let file =
        { empty with
            Mutate = Some [ "src/A/A.fsproj" ]
            Tests = Some [ "tests/**" ]
            TargetFramework = Some "net9.0"
            Output = Some "from-file"
            Thresholds =
                {
                    High = None
                    Low = None
                    Break = Some 40
                }
        }

    let s =
        mergeOk
            file
            { cli with
                Projects = [ "src/B/B.fsproj" ]
                TargetFramework = Some "net10.0"
            }

    Assert.Equal<string list>([ "src/B/B.fsproj" ], patterns s.Mutate) // command line
    Assert.Equal<string list>([ "tests/**" ], patterns s.Tests) // file
    Assert.Equal(Some "net10.0", s.TargetFramework) // command line
    Assert.Equal(Path.Combine(repo, "from-file"), s.Output) // file
    Assert.Equal({ High = 80; Low = 60; Break = 40 }, s.Thresholds) // file, then defaults

[<Fact>]
let ``threshold problems say which values are defaults`` () =
    let file =
        { empty with
            Thresholds =
                {
                    High = Some 50
                    Low = None
                    Break = Some 70
                }
        }

    Assert.Equal<string list>(
        [
            "thresholds: low (60, the default) must not be above high (50)"
            "thresholds: break (70) must not be above low (60, the default)"
        ],
        problemsOf file cli
    )

[<Fact>]
let ``--seed needs a sample, and a sample needs at least one mutant`` () =
    Assert.Equal<string list>(
        [ "--seed only applies with --sample or --sample-per-class" ],
        problemsOf empty { cli with Seed = Some 1 }
    )

    Assert.Equal<string list>([ "--sample must be at least 1, not 0" ], problemsOf empty { cli with Sample = Some 0 })

    Assert.Equal<string list>(
        [ "--sample-per-class must be at least 1, not 0" ],
        problemsOf empty { cli with SamplePerClass = Some 0 }
    )

    let perClass =
        mergeOk
            empty
            { cli with
                SamplePerClass = Some 5
                Seed = Some 1
            }

    Assert.Equal((Some 5, Some 1), (perClass.SamplePerClass, perClass.Seed))

[<Fact>]
let ``--sample and --sample-per-class can't be combined`` () =
    Assert.Equal<string list>(
        [ "--sample and --sample-per-class can't be combined" ],
        problemsOf
            empty
            { cli with
                Sample = Some 10
                SamplePerClass = Some 5
            }
    )

[<Fact>]
let ``blank command-line values are rejected`` () =
    Assert.Equal<string list>(
        [
            "--project needs a value"
            "--tests needs a value"
            "--output needs a value"
            "--target-framework needs a value"
        ],
        problemsOf
            empty
            { cli with
                Projects = [ " " ]
                Tests = [ "" ]
                Output = Some ""
                TargetFramework = Some " "
            }
    )

/// A temporary folder, deleted on dispose.
type private TempDir() =
    member val Path = Directory.CreateTempSubdirectory("instar-config-").FullName

    interface IDisposable with
        member this.Dispose() = Directory.Delete(this.Path, true)

[<Fact>]
let ``instar.json in the working directory is found`` () =
    use dir = new TempDir()
    File.WriteAllText(Path.Combine(dir.Path, "instar.json"), "{ \"output\": \"o\" }")

    match load dir.Path Set.empty cli with
    | Ok s ->
        Assert.Equal(Path.Combine(dir.Path, "o"), s.Output)
        Assert.Equal(Some(Path.Combine(dir.Path, "instar.json")), s.ConfigFile)
    | Error problems -> failwith $"%A{problems}"

[<Fact>]
let ``file paths are relative to the file's folder, command-line paths to the working directory`` () =
    use dir = new TempDir()
    let ci = Directory.CreateDirectory(Path.Combine(dir.Path, "ci")).FullName
    File.WriteAllText(Path.Combine(ci, "nightly.json"), "{ \"mutate\": [ \"../src/A/A.fsproj\" ], \"output\": \"o\" }")

    match
        load
            dir.Path
            Set.empty
            { cli with
                Config = Some "ci/nightly.json"
                Tests = [ "tests/T/T.fsproj" ]
            }
    with
    | Ok s ->
        Assert.Equal<PathPattern list>(
            [
                {
                    Base = ci
                    Pattern = "../src/A/A.fsproj"
                }
            ],
            s.Mutate
        )

        Assert.Equal<PathPattern list>(
            [
                {
                    Base = dir.Path
                    Pattern = "tests/T/T.fsproj"
                }
            ],
            s.Tests
        )

        Assert.Equal(Path.Combine(ci, "o"), s.Output)
    | Error problems -> failwith $"%A{problems}"

    match
        load
            dir.Path
            Set.empty
            { cli with
                Config = Some "ci/nightly.json"
                Output = Some "out"
            }
    with
    | Ok s -> Assert.Equal(Path.Combine(dir.Path, "out"), s.Output)
    | Error problems -> failwith $"%A{problems}"

[<Fact>]
let ``a missing --config file is an error, and no file at all is fine`` () =
    use dir = new TempDir()

    match load dir.Path Set.empty { cli with Config = Some "nope.json" } with
    | Error [ problem ] -> Assert.StartsWith("configuration file not found:", problem)
    | other -> failwith $"%A{other}"

    match load dir.Path Set.empty cli with
    | Ok s -> Assert.Equal(None, s.ConfigFile)
    | Error problems -> failwith $"%A{problems}"

[<Fact>]
let ``an unreadable file is reported, not thrown`` () =
    // File permissions are a Unix notion here; Windows denies access differently.
    if not (OperatingSystem.IsWindows()) then
        use dir = new TempDir()
        let path = Path.Combine(dir.Path, "instar.json")
        File.WriteAllText(path, "{}")
        File.SetUnixFileMode(path, UnixFileMode.None)

        try
            match load dir.Path Set.empty cli with
            | Error [ problem ] -> Assert.StartsWith("cannot read the configuration:", problem)
            | other -> failwith $"%A{other}"
        finally
            File.SetUnixFileMode(path, UnixFileMode.UserRead ||| UnixFileMode.UserWrite)

[<Fact>]
let ``file errors are reported with the file's path relative to the working directory`` () =
    use dir = new TempDir()
    File.WriteAllText(Path.Combine(dir.Path, "instar.json"), "{ \"outptu\": \"o\" }")

    match load dir.Path Set.empty cli with
    | Error [ problem ] -> Assert.Equal("instar.json(1,3): unknown key \"outptu\". Did you mean \"output\"?", problem)
    | other -> failwith $"%A{other}"

[<Fact>]
let ``--fresh-tests takes auto, selected, all or both`` () =
    Assert.Equal<string list>(
        [ "--fresh-tests must be auto, selected, all or both, not some" ],
        problemsOf empty { cli with FreshTests = Some "some" }
    )

    Assert.Equal(Some "both", (mergeOk empty { cli with FreshTests = Some "both" }).FreshTests)

[<Fact>]
let ``--sample-class names cost classes, and needs --sample-per-class`` () =
    Assert.Equal<string list>(
        [ "--sample-class must be warm, warmWide or fresh, not cold" ],
        problemsOf
            empty
            { cli with
                SamplePerClass = Some 5
                SampleClasses = [ "cold" ]
            }
    )

    Assert.Equal<string list>(
        [ "--sample-class only applies with --sample-per-class" ],
        problemsOf empty { cli with SampleClasses = [ "fresh" ] }
    )

    let s =
        mergeOk
            empty
            { cli with
                SamplePerClass = Some 5
                SampleClasses = [ "fresh"; "warm" ]
            }

    Assert.Equal<string list>([ "fresh"; "warm" ], s.SampleClasses)
