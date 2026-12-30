module Instar.Cli.Tests.CommandLineTests

open System
open System.IO
open System.Threading
open Xunit
open Instar.Cli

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

/// Runs the command line with captured output: (exit code, stdout, stderr).
let private instar (args: string) =
    use out = new StringWriter()
    use err = new StringWriter()
    let argv = args.Split(' ', StringSplitOptions.RemoveEmptyEntries)
    let code = CommandLine.run out err argv
    code, out.ToString(), err.ToString()

let private commands = [ "run"; "estimate"; "rank"; "doctor" ]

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
[<InlineData("", "ERROR: no command given.")>]
[<InlineData("bogus", "ERROR: unrecognized argument: 'bogus'.")>]
[<InlineData("run --bogus", "ERROR: unrecognized argument: '--bogus'.")>]
[<InlineData("doctor rank", "ERROR: unrecognized argument: 'rank'.")>]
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
            ExitCode.CannotRun
            ExitCode.Interrupted
        ]

    Assert.Equal(codes.Length, List.distinct codes |> List.length)

/// Runs the command line in a temporary folder holding `files` (name, content).
let private instarIn (files: (string * string) list) (args: string) =
    withTempDir "instar-cli-" (fun dir ->
        for name, content in files do
            File.WriteAllText(Path.Combine(dir, name), content)

        use out = new StringWriter()
        use err = new StringWriter()

        let code =
            CommandLine.runIn dir out err (args.Split(' ', StringSplitOptions.RemoveEmptyEntries))

        code, out.ToString(), err.ToString())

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
            "--configuration"
            "--output"
            "--sample"
            "--seed"
            "--verbose"
        ] do
        Assert.Contains(option, out)

    Assert.Equal("", err)

[<Fact>]
let ``doctor takes run's options that choose the projects`` () =
    let code, out, err = instar "doctor --help"
    Assert.Equal(ExitCode.Success, code)
    Assert.StartsWith("USAGE: instar doctor", out)

    for option in
        [
            "--config"
            "--project"
            "--mutate"
            "--tests"
            "--target-framework"
            "--configuration"
        ] do
        Assert.Contains(option, out)

    Assert.Equal("", err)

[<Fact>]
let ``estimate takes run's options that choose what it would do, and starts as run does`` () =
    let code, out, _ = instar "estimate --help"
    Assert.Equal(ExitCode.Success, code)
    Assert.StartsWith("USAGE: instar estimate", out)

    for option in [ "--project"; "--since"; "--parallel"; "--tests"; "--configuration" ] do
        Assert.Contains(option, out)

    for option in [ "--full"; "--sample"; "--seed" ] do
        Assert.DoesNotContain(option + " ", out)

    let code, _, err = instarIn [] "estimate --parallel 2"
    Assert.Equal(ExitCode.CannotRun, code)
    Assert.StartsWith("ERROR: no solution file", err)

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
    Assert.Equal("ERROR: --seed only applies with --sample or --sample-per-class", err.TrimEnd())

[<Fact>]
let ``--sample-per-class is accepted but kept out of run's help: it's for profiling`` () =
    let _, out, _ = instar "run --help"
    Assert.DoesNotContain("--sample-per-class", out)
    let code, _, err = instarIn [] "run --sample-per-class 5 --seed 1"
    // Past option checking, to the missing solution.
    Assert.Equal(ExitCode.CannotRun, code)
    Assert.StartsWith("ERROR: no solution file", err)

[<Fact>]
let ``--fresh-tests and --sample-class are accepted but kept out of run's help: they're for checks`` () =
    let _, out, _ = instar "run --help"
    Assert.DoesNotContain("--fresh-tests", out)
    Assert.DoesNotContain("--stalls", out)
    Assert.DoesNotContain("--sample-class", out)

    let code, _, err =
        instarIn
            []
            "run --fresh-tests both --stalls check --sample-per-class 3 --sample-class fresh --sample-class warm"

    Assert.Equal(ExitCode.CannotRun, code)
    Assert.StartsWith("ERROR: no solution file", err)
    let code, _, err = instarIn [] "run --fresh-tests some"
    Assert.Equal(ExitCode.UsageError, code)
    Assert.Equal("ERROR: --fresh-tests must be auto, selected, all or both, not some", err.TrimEnd())

[<Fact>]
let ``run's help lists the scope options`` () =
    let _, out, _ = instar "run --help"

    for option in [ "--full"; "--since"; "--mutate"; "--parallel"; "--budget" ] do
        Assert.Contains(option, out)

[<Fact>]
let ``changed code needs a git repository: outside one, run asks for --full`` () =
    withTempDir "instar-nogit-" (fun dir ->
        File.WriteAllText(Path.Combine(dir, "A.slnx"), "<Solution />")
        use out = new StringWriter()
        use err = new StringWriter()
        Assert.Equal(ExitCode.UsageError, CommandLine.runIn dir out err [| "run" |])
        Assert.Contains("isn't in a git repository", string err)
        Assert.Contains("pass --full", string err)
        Assert.Equal(ExitCode.UsageError, CommandLine.runIn dir out err [| "run"; "--full"; "--since"; "main" |]))

[<Fact>]
let ``an estimate asked for changed code that can't be found says what estimate can do`` () =
    withTempDir "instar-nogit-" (fun dir ->
        File.WriteAllText(Path.Combine(dir, "A.slnx"), "<Solution />")
        use out = new StringWriter()
        use err = new StringWriter()
        Assert.Equal(ExitCode.UsageError, CommandLine.runIn dir out err [| "estimate"; "--since"; "main" |])
        Assert.Contains("leave out --since", string err)
        Assert.DoesNotContain("--full", string err))

[<Fact>]
let ``run with a valid configuration starts, and needs a solution`` () =
    let code, out, err =
        instarIn
            [ "ci.json", "{ \"thresholds\": { \"break\": 50 } }" ]
            "run --config ci.json -p src/**/*.fsproj --sample 10 --seed 1"

    Assert.Equal(ExitCode.CannotRun, code)
    Assert.Equal("", out)
    Assert.StartsWith("ERROR: no solution file (.sln or .slnx) in ", err)
    Assert.Matches(@"The run can't produce verdicts\. Details: \.instar/runs/\d{8}-\d{6}/instar\.log", err)

[<Fact>]
let ``run refuses a folder with two solutions`` () =
    let code, _, err = instarIn [ "A.sln", ""; "B.slnx", "<Solution />" ] "run"
    Assert.Equal(ExitCode.CannotRun, code)
    Assert.Contains("several solution files", err)
    Assert.Contains("(A.sln, B.slnx)", err)

[<Fact>]
let ``run on a solution without test projects says so, and writes its log in Instar's folder`` () =
    withTempDir "instar-cli-" (fun dir ->
        File.WriteAllText(Path.Combine(dir, "Empty.slnx"), "<Solution />")
        use out = new StringWriter()
        use err = new StringWriter()
        let code = CommandLine.runIn dir out err [| "run"; "--full" |]
        Assert.Equal(ExitCode.CannotRun, code)
        Assert.StartsWith("ERROR: no test projects found", err.ToString())
        Assert.Equal("*\n", File.ReadAllText(Path.Combine(dir, ".instar", ".gitignore")))

        Assert.Equal(
            Instar.Config.Schema.text (),
            File.ReadAllText(Path.Combine(dir, ".instar", "instar.schema.json"))
        )

        let log =
            Directory.GetFiles(Path.Combine(dir, ".instar", "runs"), "instar.log", SearchOption.AllDirectories)

        Assert.Single log |> ignore
        Assert.Contains("no test projects found", File.ReadAllText log[0])
        Assert.StartsWith("Instar ", out.ToString()))

[<Fact>]
let ``the working folder is used by its real path, with symbolic links resolved`` () =
    withTempDir "instar-cli-" (fun dir ->
        let real = Directory.CreateDirectory(Path.Combine(dir, "real", "repo")).FullName
        let link = Path.Combine(dir, "link")
        Directory.CreateSymbolicLink(link, Path.Combine(dir, "real")) |> ignore
        let physical = CommandLine.physicalPath (Path.GetTempPath())
        Assert.Equal(CommandLine.physicalPath real, CommandLine.physicalPath (Path.Combine(link, "repo")))
        Assert.StartsWith(physical, CommandLine.physicalPath real)

        Assert.Equal(
            CommandLine.physicalPath real,
            CommandLine.physicalPath (Path.Combine(link, "repo", "..", "repo"))
        ))

[<Fact>]
let ``a folder that can't be resolved is used as it is`` () =
    let missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "gone")
    Assert.EndsWith(Path.Combine("gone"), CommandLine.physicalPath missing)

[<Fact>]
let ``--output naming an existing folder leaves its .gitignore alone, and each run gets its own folder`` () =
    withTempDir "instar-cli-" (fun dir ->
        File.WriteAllText(Path.Combine(dir, "Empty.slnx"), "<Solution />")
        File.WriteAllText(Path.Combine(dir, ".gitignore"), "bin/\n")
        use out = new StringWriter()
        use err = new StringWriter()
        Assert.Equal(ExitCode.CannotRun, CommandLine.runIn dir out err [| "run"; "--full"; "--output"; "." |])
        Assert.Equal(ExitCode.CannotRun, CommandLine.runIn dir out err [| "run"; "--full"; "--output"; "." |])
        Assert.Equal("bin/\n", File.ReadAllText(Path.Combine(dir, ".gitignore")))
        Assert.Equal(2, Directory.GetDirectories(Path.Combine(dir, "runs")).Length))

[<Fact>]
let ``a run interrupted before any mutant was tested says there's no report, and exits with 130`` () =
    withTempDir "instar-cli-" (fun dir ->
        File.WriteAllText(Path.Combine(dir, "Empty.slnx"), "<Solution />")
        use interrupt = new CancellationTokenSource()
        interrupt.Cancel()
        use out = new StringWriter()
        use err = new StringWriter()

        let code =
            CommandLine.runInterruptible interrupt.Token dir out err [| "run"; "--full" |]

        Assert.Equal(ExitCode.Interrupted, code)
        Assert.Equal("Interrupted before any mutant was tested, so there's no report.", err.ToString().TrimEnd()))

[<Fact>]
let ``rank --help lists rank's options, and run --help lists --rank and its two`` () =
    let code, out, _ = instar "rank --help"
    Assert.Equal(ExitCode.Success, code)
    Assert.StartsWith("USAGE: instar rank", out)

    for option in
        [
            "<report>..."
            "--config"
            "--output"
            "--dry-run"
            "--consent"
            "--withdraw-consent"
        ] do
        Assert.Contains(option, out)

    let code, out, _ = instar "run --help"
    Assert.Equal(ExitCode.Success, code)

    for option in [ "--rank"; "--dry-run"; "--consent" ] do
        Assert.Contains(option, out)
