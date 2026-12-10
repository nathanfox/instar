module Instar.Cli.Tests.CommandLineTests

open System
open System.IO
open Xunit
open Instar.Cli

/// Runs the command line with captured output: (exit code, stdout, stderr).
let private instar (args: string) =
    use out = new StringWriter()
    use err = new StringWriter()
    let argv = args.Split(' ', StringSplitOptions.RemoveEmptyEntries)
    let code = CommandLine.run out err argv
    code, out.ToString(), err.ToString()

let private commands = [ "run"; "estimate"; "rank"; "report"; "doctor" ]

[<Theory>]
[<InlineData("--help")>]
[<InlineData("-h")>]
let ``help lists every command and goes to stdout`` (flag: string) =
    let code, out, err = instar flag
    Assert.Equal(ExitCode.Success, code)
    Assert.StartsWith("USAGE: instar", out)

    for command in commands do
        Assert.Contains($"\n    {command} ", out)

    Assert.Contains("--version", out)
    Assert.Equal("", err)

[<Fact>]
let ``--version prints the tool's version`` () =
    let code, out, err = instar "--version"
    Assert.Equal(ExitCode.Success, code)
    Assert.Equal($"instar {CommandLine.version ()}", out.TrimEnd())
    Assert.Matches(@"^instar \d+\.\d+\.\d+", out)
    Assert.Equal("", err)

[<Theory>]
[<InlineData("run", "M1")>]
[<InlineData("estimate", "M2")>]
[<InlineData("rank", "M4")>]
[<InlineData("report", "M1")>]
[<InlineData("doctor", "M5")>]
let ``each command is a stub that says when it arrives`` (command: string, milestone: string) =
    let code, out, err = instar command
    Assert.Equal(ExitCode.NotImplemented, code)
    Assert.Equal($"instar {command}: not implemented yet (planned for {milestone}).", err.TrimEnd())
    Assert.Equal("", out)

[<Theory>]
[<InlineData("", "ERROR: no command given.")>]
[<InlineData("bogus", "ERROR: unrecognized argument: 'bogus'.")>]
[<InlineData("run --bogus", "ERROR: unrecognized argument: '--bogus'.")>]
[<InlineData("estimate rank", "ERROR: cannot run multiple subcommands.")>]
[<InlineData("run estimate", "ERROR: unrecognized argument: 'estimate'.")>] // run has options of its own now
let ``invalid command lines are usage errors with the usage on stderr`` (args: string, error: string) =
    let code, out, err = instar args
    Assert.Equal(ExitCode.UsageError, code)
    Assert.StartsWith(error, err)
    Assert.Contains("USAGE: instar", err)
    Assert.Equal("", out)

[<Fact>]
let ``exit codes are distinct`` () =
    let codes =
        [
            ExitCode.Success
            ExitCode.BelowThreshold
            ExitCode.UsageError
            ExitCode.NotImplemented
        ]

    Assert.Equal(codes.Length, List.distinct codes |> List.length)

/// Runs the command line in a temporary folder holding `files` (name, content).
let private instarIn (files: (string * string) list) (args: string) =
    let dir = Directory.CreateTempSubdirectory("instar-cli-").FullName

    try
        for name, content in files do
            File.WriteAllText(Path.Combine(dir, name), content)

        use out = new StringWriter()
        use err = new StringWriter()

        let code =
            CommandLine.runIn dir out err (args.Split(' ', StringSplitOptions.RemoveEmptyEntries))

        code, out.ToString(), err.ToString()
    finally
        Directory.Delete(dir, true)

[<Fact>]
let ``run --help lists run's own options`` () =
    let code, out, err = instar "run --help"
    Assert.Equal(ExitCode.Success, code)
    Assert.StartsWith("USAGE: instar run", out)

    for option in
        [
            "--config"
            "--project"
            "--tests"
            "--target-framework"
            "--output"
            "--sample"
            "--seed"
            "--verbose"
        ] do
        Assert.Contains(option, out)

    Assert.Equal("", err)

[<Fact>]
let ``run reports every configuration problem, with positions, as a usage error`` () =
    let code, out, err =
        instarIn [ "instar.json", "{\n  \"test\": [],\n  \"mutators\": { \"Strng\": false }\n}" ] "run"

    Assert.Equal(ExitCode.UsageError, code)

    Assert.Equal(
        "ERROR: instar.json(2,3): unknown key \"test\". Did you mean \"tests\"?\n"
        + "ERROR: instar.json(3,17): unknown mutator \"Strng\". Did you mean \"String\"?",
        err.TrimEnd().Replace("\r\n", "\n")
    )

    Assert.Equal("", out)

[<Fact>]
let ``run checks options that depend on each other`` () =
    let code, _, err = instarIn [] "run --seed 7"
    Assert.Equal(ExitCode.UsageError, code)
    Assert.Equal("ERROR: --seed only applies with --sample", err.TrimEnd())

[<Fact>]
let ``run with a valid configuration gets as far as the not-yet-implemented engine`` () =
    let code, _, err =
        instarIn
            [ "ci.json", "{ \"thresholds\": { \"break\": 50 } }" ]
            "run --config ci.json -p src/**/*.fsproj --sample 10 --seed 1"

    Assert.Equal(ExitCode.NotImplemented, code)
    Assert.Equal("instar run: not implemented yet (planned for M1).", err.TrimEnd())
