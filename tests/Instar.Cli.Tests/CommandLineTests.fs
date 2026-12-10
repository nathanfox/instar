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
[<InlineData("run estimate", "ERROR: cannot run multiple subcommands.")>]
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
