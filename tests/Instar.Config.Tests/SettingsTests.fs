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
    Assert.Equal("Debug", s.Configuration)

[<Fact>]
let ``the configuration comes from the command line, else the file`` () =
    let file =
        { empty with
            Configuration = Some "Release"
        }

    Assert.Equal("Release", (mergeOk file cli).Configuration)

    Assert.Equal("CI", (mergeOk file { cli with Configuration = Some "CI" }).Configuration)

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

[<Theory>]
[<InlineData("20m", 1200.0)>]
[<InlineData("90s", 90.0)>]
[<InlineData("1h", 3600.0)>]
[<InlineData("1h30m", 5400.0)>]
[<InlineData(" 1H5S ", 3605.0)>]
let ``a budget is a time in hours, minutes and seconds`` (text: string, seconds: float) =
    let s = mergeOk empty { cli with Budget = Some text }
    Assert.Equal(Some(TimeSpan.FromSeconds seconds), s.Budget)

[<Theory>]
[<InlineData("")>]
[<InlineData("20")>]
[<InlineData("0m")>]
[<InlineData("30m1h")>]
[<InlineData("-5m")>]
[<InlineData("soon")>]
let ``anything else is refused`` (text: string) =
    Assert.Equal<string list>(
        [ $"--budget must be a time such as 20m, 90s or 1h30m, not {text}" ],
        problemsOf empty { cli with Budget = Some text }
    )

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
            "--configuration needs a value"
        ],
        problemsOf
            empty
            { cli with
                Projects = [ " " ]
                Tests = [ "" ]
                Output = Some ""
                TargetFramework = Some " "
                Configuration = Some ""
            }
    )

/// Runs `f` with a new temporary folder, named with the prefix, and deletes the folder afterwards. A folder that can't
/// be deleted, as when a process the test started still holds a file in it, is left: cleaning up mustn't fail a test.
let private withTempDir (prefix: string) (f: string -> 'a) =
    let dir = Directory.CreateTempSubdirectory(prefix).FullName

    try
        f dir
    finally
        try
            Directory.Delete(dir, true)
        with _ ->
            ()

[<Fact>]
let ``instar.json in the working directory is found`` () =
    withTempDir "instar-config-" (fun dir ->
        File.WriteAllText(Path.Combine(dir, "instar.json"), "{ \"output\": \"o\" }")

        match load dir Set.empty cli with
        | Ok s ->
            Assert.Equal(Path.Combine(dir, "o"), s.Output)
            Assert.Equal(Some(Path.Combine(dir, "instar.json")), s.ConfigFile)
        | Error problems -> failwith $"%A{problems}")

[<Fact>]
let ``file paths are relative to the file's folder, command-line paths to the working directory`` () =
    withTempDir "instar-config-" (fun dir ->
        let ci = Directory.CreateDirectory(Path.Combine(dir, "ci")).FullName

        File.WriteAllText(
            Path.Combine(ci, "nightly.json"),
            "{ \"mutate\": [ \"../src/A/A.fsproj\" ], \"output\": \"o\" }"
        )

        match
            load
                dir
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
                        Base = dir
                        Pattern = "tests/T/T.fsproj"
                    }
                ],
                s.Tests
            )

            Assert.Equal(Path.Combine(ci, "o"), s.Output)
        | Error problems -> failwith $"%A{problems}"

        match
            load
                dir
                Set.empty
                { cli with
                    Config = Some "ci/nightly.json"
                    Output = Some "out"
                }
        with
        | Ok s -> Assert.Equal(Path.Combine(dir, "out"), s.Output)
        | Error problems -> failwith $"%A{problems}")

[<Fact>]
let ``a missing --config file is an error, and no file at all is fine`` () =
    withTempDir "instar-config-" (fun dir ->

        match load dir Set.empty { cli with Config = Some "nope.json" } with
        | Error [ problem ] -> Assert.StartsWith("configuration file not found:", problem)
        | other -> failwith $"%A{other}"

        match load dir Set.empty cli with
        | Ok s -> Assert.Equal(None, s.ConfigFile)
        | Error problems -> failwith $"%A{problems}")

[<Fact>]
let ``an unreadable file is reported, not thrown`` () =
    // File permissions are a Unix notion here; Windows denies access differently.
    if not (OperatingSystem.IsWindows()) then
        withTempDir "instar-config-" (fun dir ->
            let path = Path.Combine(dir, "instar.json")
            File.WriteAllText(path, "{}")
            File.SetUnixFileMode(path, UnixFileMode.None)

            try
                match load dir Set.empty cli with
                | Error [ problem ] -> Assert.StartsWith("cannot read the configuration:", problem)
                | other -> failwith $"%A{other}"
            finally
                File.SetUnixFileMode(path, UnixFileMode.UserRead ||| UnixFileMode.UserWrite))

[<Fact>]
let ``file errors are reported with the file's path relative to the working directory`` () =
    withTempDir "instar-config-" (fun dir ->
        File.WriteAllText(Path.Combine(dir, "instar.json"), "{ \"outptu\": \"o\" }")

        match load dir Set.empty cli with
        | Error [ problem ] ->
            Assert.Equal("instar.json(1,3): unknown key \"outptu\". Did you mean \"output\"?", problem)
        | other -> failwith $"%A{other}")

[<Fact>]
let ``--stalls takes stop, ignore or check`` () =
    Assert.Equal<string list>(
        [ "--stalls must be stop, ignore or check, not some" ],
        problemsOf empty { cli with Stalls = Some "some" }
    )

    Assert.Equal(Some "check", (mergeOk empty { cli with Stalls = Some "check" }).Stalls)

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

// ---------------------------------------------------------------- Scope (M2 decision D5)

[<Fact>]
let ``mutate entries ending in a project file choose projects, others choose source files`` () =
    let fromFile =
        mergeOk
            { empty with
                Mutate = Some [ "src/Core/Core.fsproj"; "src/Core/Parser/**"; "src/*/Lexer.fs" ]
                Exclude = Some [ "**/Generated/**" ]
            }
            cli

    Assert.Equal<string list>([ "src/Core/Core.fsproj" ], patterns fromFile.Mutate)
    Assert.Equal<string list>([ "src/Core/Parser/**"; "src/*/Lexer.fs" ], patterns fromFile.MutateFiles)
    Assert.Equal<string list>([ "**/Generated/**" ], patterns fromFile.Exclude)

    // --project and --mutate together replace the file's list; exclude stays.
    let fromCli =
        mergeOk
            { empty with
                Mutate = Some [ "src/Core/Core.fsproj" ]
                Exclude = Some [ "**/Generated/**" ]
            }
            { cli with
                Projects = [ "src/App/App.fsproj" ]
                Mutate = [ "src/App/Rules.fs"; "src/Helper/Helper.csproj" ]
            }

    Assert.Equal<string list>([ "src/App/App.fsproj"; "src/Helper/Helper.csproj" ], patterns fromCli.Mutate)
    Assert.Equal<string list>([ "src/App/Rules.fs" ], patterns fromCli.MutateFiles)
    Assert.Equal<string list>([ "**/Generated/**" ], patterns fromCli.Exclude)

[<Fact>]
let ``--since overrides since; --full can't be combined with --since`` () =
    let s = mergeOk { empty with Since = Some "develop" } cli

    Assert.Equal((false, Some "develop"), (s.Full, s.Since))

    Assert.Equal(
        Some "release",
        (mergeOk { empty with Since = Some "develop" } { cli with Since = Some "release" }).Since
    )

    Assert.True((mergeOk { empty with Since = Some "develop" } { cli with Full = true }).Full)

    Assert.Equal<string list>(
        [ "--full and --since can't be combined: --full mutates everything" ],
        problemsOf
            empty
            { cli with
                Full = true
                Since = Some "main"
            }
    )

    Assert.Equal<string list>([ "--since needs a value" ], problemsOf empty { cli with Since = Some " " })

// ---------------------------------------------------------------- Parallelism (M2 decision D8)

[<Fact>]
let ``--parallel overrides parallel, which overrides half the logical processors; serialTests are patterns`` () =
    Assert.Equal(max 1 (Environment.ProcessorCount / 2), (mergeOk empty cli).Parallel)
    Assert.Equal(3, (mergeOk { empty with Parallel = Some 3 } cli).Parallel)
    Assert.Equal(1, (mergeOk { empty with Parallel = Some 3 } { cli with Parallel = Some 1 }).Parallel)

    Assert.Equal<string list>(
        [ "--parallel must be at least 1, not 0" ],
        problemsOf empty { cli with Parallel = Some 0 }
    )

    let s =
        mergeOk
            { empty with
                SerialTests = Some [ "tests/Functional/*.fsproj" ]
            }
            cli

    Assert.Equal<string list>([ "tests/Functional/*.fsproj" ], patterns s.SerialTests)

[<Fact>]
let ``ranking's defaults: claude on PATH, the provisional model, medium effort, 100 calls and $5`` () =
    let s = mergeOk empty cli
    Assert.Equal("claude", s.Ai.Command)
    Assert.Equal(DefaultModel, s.Ai.Model)
    Assert.Equal("medium", s.Ai.Effort)
    Assert.Equal(100, s.Ai.MaxCalls)
    Assert.Equal(5m, s.Ai.MaxCostUsd)
    Assert.Empty(s.Ai.Exclude)

[<Fact>]
let ``ai.command with a folder and ai.exclude are relative to the file, a bare name is looked up on PATH`` () =
    let configFile = Path.Combine(repo, "config", "instar.json")

    let file command =
        { empty with
            Ai =
                { noAiSettings with
                    Command = Some command
                    Exclude = Some [ "src/Secret/**" ]
                }
        }

    match merge repo (Some configFile) (file "tools/claude") cli with
    | Ok s ->
        Assert.Equal(Path.Combine(repo, "config", "tools", "claude"), s.Ai.Command)
        Assert.Equal<string list>([ "src/Secret/**" ], patterns s.Ai.Exclude)
        Assert.Equal(Path.Combine(repo, "config"), s.Ai.Exclude.Head.Base)
    | Error e -> failwithf "%A" e

    match merge repo (Some configFile) (file "claude-dev") cli with
    | Ok s -> Assert.Equal("claude-dev", s.Ai.Command)
    | Error e -> failwithf "%A" e
