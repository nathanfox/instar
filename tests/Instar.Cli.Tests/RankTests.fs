/// `instar rank` and `instar run --rank` up to and through consent (M4 decision D2, exit criterion 4), every command
/// path with and without a terminal, on a machine that records calls and starts nothing. The mutation run is replaced
/// by one that writes a fixture report.
module Instar.Cli.Tests.RankTests

open System
open System.IO
open System.Text
open System.Threading
open Xunit
open Instar.Ai
open Instar.Cli

/// The tiny F# solution's report (fixtures/Tiny), its root rewritten to /work/tiny: 2 survivors in
/// src/Tiny/Library.fs.
let tinyReport =
    Path.Combine(AppContext.BaseDirectory, "fixtures", "tiny-report.json")

/// A fixture's POSIX path as this system makes it full and the output shows it, with `/`: unchanged on Linux and
/// macOS; on Windows, `/work/tiny` is rooted but not fully qualified, so it gets the current drive (`C:/work/tiny`).
let shownFull (path: string) =
    Path.GetFullPath(path).Replace('\\', '/')

/// Stryker.NET 5.2.0's seven reports of the C# benchmark (M4 T2's fixtures): 21 survivors combined.
let strykerReports =
    Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "fixtures", "stryker", "5.2.0"), "*.json")
    |> Array.sort
    |> List.ofArray

let withTempDir (prefix: string) (f: string -> 'a) =
    let dir = Directory.CreateTempSubdirectory(prefix).FullName

    try
        f dir
    finally
        try
            Directory.Delete(dir, true)
        with _ ->
            ()

/// A call the machine saw.
type Seen =
    {
        Program: string
        Arguments: string list
        Input: string
    }

let finished (output: string) : Command.Finished =
    {
        ExitCode = 0
        StandardOutput = output
        StandardError = ""
        TimedOut = false
        Duration = TimeSpan.FromSeconds 0.1
    }

/// The model a call asks for.
let modelOf (arguments: string list) =
    arguments
    |> List.pairwise
    |> List.pick (fun (a, b) -> if a = "--model" then Some b else None)

/// The CLI's stream (stream-json) around its result line: when `answeredBy` names a model, the message giving the
/// answer comes first, naming it.
let streamOf (answeredBy: string option) (resultLine: string) =
    let answering (m: string) =
        sprintf
            "{\"type\":\"assistant\",\"message\":{\"model\":\"%s\",\"content\":[{\"type\":\"tool_use\",\"name\":\"StructuredOutput\",\"input\":{}}]},\"parent_tool_use_id\":null}"
            m

    [
        """{"type":"system","subtype":"init","model":"claude-sonnet-5-5"}"""
        yield! answeredBy |> Option.map answering |> Option.toList
        resultLine
    ]
    |> String.concat "\n"

/// An answer in the CLI's stream, from the model the call asked for.
let answer (arguments: string list) =
    let model = modelOf arguments

    finished (
        streamOf (Some model)
        <| """{"type":"result","subtype":"success","is_error":false,"result":"","total_cost_usd":0.01,"""
           + """"structured_output":{"verdict":"not_equivalent","confidence":0.9,"distinguishing_input":"n = lo","reason":"r"},"""
           + "\"modelUsage\":{\""
           + model
           + "\":{\"inputTokens\":900,\"outputTokens\":120,\"costUSD\":0.01}}}"
    )

/// What happened in one command.
type Outcome =
    {
        Code: int
        Out: string
        Err: string
        /// Every process the provider started, `--version` included.
        Seen: Seen list
        /// The questions asked: the times the terminal was read.
        Asked: int
        /// The repository (the working folder, a git root) as consent keys it.
        Repository: string
        /// The consent kept after the command.
        Kept: Consent.Key list
    }

/// The command found on PATH, unless a test says otherwise.
let fakeCommand = "/fake/bin/claude"

type Scene =
    {
        /// On a terminal.
        Terminal: bool
        /// The answers typed, in turn; None: the end of input.
        Answers: string option list
        /// Where the provider's command is found.
        Found: Result<string, string>
        /// instar.json's text, if any.
        Config: string option
        /// Consent kept before the command, for these commands.
        Kept: string list
        /// The mutation run's exit code.
        RunExit: int
        /// What the mutation run does besides writing its report (its tests run the repository's code).
        During: Consent.Store -> string -> unit
        /// The consent folder can't be found.
        NoConsentFolder: bool
        /// Copies of the tiny report in the repository, at these relative paths.
        Reports: string list
        /// The provider's answer to a call, from its arguments and stdin (M4 T5). It runs on the call's own thread.
        Reply: string list -> string -> Result<Command.Finished, string>
        /// What stops the command, as Ctrl+C would.
        Interrupt: CancellationToken
        /// D4's internal option (INSTAR_RANK_BENCHMARK=1), as the World gives it.
        Benchmark: bool
    }

let scene =
    {
        Terminal = false
        Answers = []
        Found = Ok fakeCommand
        Config = None
        Kept = []
        RunExit = ExitCode.BelowThreshold
        During = fun _ _ -> ()
        NoConsentFolder = false
        Reports = []
        Reply = fun arguments _ -> Ok(answer arguments)
        Interrupt = CancellationToken.None
        Benchmark = false
    }

/// Runs `args` in a new repository (a folder with `.git`), with the scene's terminal, consent and PATH.
let instar (scene: Scene) (args: string list) : Outcome =
    withTempDir "instar-rank-" (fun dir ->
        Directory.CreateDirectory(Path.Combine(dir, "repo", ".git")) |> ignore
        // After it exists: a path that doesn't yet keeps its spelling (macOS's /var, not /private/var).
        let repo = CommandLine.physicalPath (Path.Combine(dir, "repo"))

        scene.Config
        |> Option.iter (fun text -> File.WriteAllText(Path.Combine(repo, "instar.json"), text))

        for relative in scene.Reports do
            let target = Path.Combine(repo, relative)
            Directory.CreateDirectory(Path.GetDirectoryName target) |> ignore
            File.Copy(tinyReport, target)

        let store = Consent.store (Path.Combine(dir, "home", "config", "instar"))

        for command in scene.Kept do
            store.Give { Repository = repo; Command = command } DateTime.UtcNow
            |> Result.defaultWith failwith

        let seen = ResizeArray<Seen>()
        let answers = Collections.Generic.Queue<string option>(scene.Answers)
        let mutable asked = 0

        let machine: Claude.Machine =
            {
                Run =
                    fun program arguments _ input _ stop ->
                        // Calls run 4 at a time (D7).
                        lock seen (fun () ->
                            seen.Add
                                {
                                    Program = program
                                    Arguments = arguments
                                    Input = input
                                })

                        match arguments with
                        | [ "--version" ] -> Ok(finished "2.1.319 (Claude Code)\n")
                        | _ ->
                            stop.ThrowIfCancellationRequested()
                            scene.Reply arguments input
                Find = fun _ -> scene.Found
            }

        let world: Rank.World =
            {
                Terminal =
                    {
                        IsInteractive = scene.Terminal
                        ReadLine =
                            fun () ->
                                asked <- asked + 1

                                if answers.Count = 0 then None else answers.Dequeue()
                    }
                ConsentFolder =
                    fun () ->
                        if scene.NoConsentFolder then
                            Error "HOME isn't set"
                        else
                            Ok(Path.Combine(dir, "home", "config", "instar"))
                Machine = machine
                Now = fun () -> DateTime(2026, 12, 22, 10, 0, 0)
                Benchmark = scene.Benchmark
            }

        let mutate _ _ (settings: Instar.Config.Settings.Settings) _ (out: TextWriter) _ : Run.Outcome =
            let folder = Path.Combine(settings.Output, "runs", "20261222-100000")
            Directory.CreateDirectory folder |> ignore
            let report = Path.Combine(folder, "mutation-report.json")
            // Overwritten: runs sharing an output folder (M4 T6's cache) write the same run's folder.
            File.Copy(tinyReport, report, true)
            scene.During store repo
            out.WriteLine "(the run)"

            {
                ExitCode = scene.RunExit
                Report = Some report
            }

        use out = new StringWriter()
        use err = new StringWriter()

        let code =
            CommandLine.runWith { Rank = world; Mutate = mutate } scene.Interrupt repo out err (Array.ofList args)

        {
            Code = code
            Out = out.ToString()
            Err = err.ToString()
            Seen = List.ofSeq seen
            Asked = asked
            Repository = repo
            Kept = store.Read() |> Result.defaultWith failwith |> List.map Consent.Entry.key
        })

let private keptFor (o: Outcome) (command: string) =
    o.Kept
    |> List.contains
        {
            Repository = o.Repository
            Command = command
        }

/// Nothing reached the provider: no process of it was started, not even `--version`.
let private nothingStarted (o: Outcome) = Assert.Empty o.Seen

/// The provider was checked and asked once for each of the tiny report's 2 survivors.
let private sentTwo (o: Outcome) =
    Assert.Equal<string list list>([ [ "--version" ] ], o.Seen |> List.take 1 |> List.map (fun s -> s.Arguments))
    Assert.Equal(3, o.Seen.Length)
    Assert.True(o.Seen |> List.forall (fun s -> s.Program = fakeCommand))

// ---------------------------------------------------------------- instar rank

let private rank = [ "rank"; tinyReport ]

[<Fact>]
let ``rank without a terminal and without --consent sends nothing and exits 4`` () =
    let o = instar scene rank
    nothingStarted o
    Assert.Equal(ExitCode.CannotRun, o.Code)
    Assert.Contains("Nothing was sent: there is no terminal to ask on, and no --consent", o.Out)
    Assert.Equal(0, o.Asked)

[<Fact>]
let ``without a terminal, consent kept in the store doesn't count`` () =
    let o = instar { scene with Kept = [ fakeCommand ] } rank
    nothingStarted o
    Assert.Equal(ExitCode.CannotRun, o.Code)

[<Fact>]
let ``rank --consent without a terminal sends, and keeps nothing`` () =
    let o = instar scene (rank @ [ "--consent" ])
    sentTwo o
    Assert.Equal(ExitCode.Success, o.Code)
    Assert.Equal(0, o.Asked)
    Assert.False(keptFor o fakeCommand)
    Assert.Contains("Ranked 2 of 2", o.Out)

[<Fact>]
let ``each call's stdin is byte for byte its saved prompt, and each prompt is sent once`` () =
    withTempDir "instar-rank-out-" (fun outputs ->
        let o = instar scene (rank @ [ "--consent"; "--output"; outputs ])

        let folder =
            Directory.GetDirectories(Path.Combine(outputs, "rank")) |> Array.exactlyOne

        let prompts = Path.Combine(folder, "prompts")

        let sent = o.Seen |> List.filter (fun s -> s.Arguments <> [ "--version" ])
        Assert.Equal(2, sent.Length)

        // Calls run 4 at a time, so they may start in any order: each prompt is sent once.
        let saved =
            [
                for i in 1..2 ->
                    File.ReadAllBytes(Path.Combine(prompts, $"{i:D4}.txt"))
                    |> Convert.ToBase64String
            ]
            |> List.sort

        let stdins =
            sent
            |> List.map (fun s -> UTF8Encoding(false).GetBytes s.Input |> Convert.ToBase64String)
            |> List.sort

        Assert.Equal<string list>(saved, stdins)

        sent
        |> List.iter (fun s ->
            // The system prompt sent is the one saved.
            let systemPrompt =
                s.Arguments
                |> List.pairwise
                |> List.pick (fun (a, b) -> if a = "--system-prompt" then Some b else None)

            Assert.Equal(File.ReadAllText(Path.Combine(prompts, "system-fsharp.txt")), systemPrompt)))

[<Theory>]
[<InlineData("n")>]
[<InlineData("no")>]
[<InlineData("")>]
[<InlineData("sure")>]
let ``rank on a terminal asks, and anything but yes sends nothing and keeps nothing`` (typed: string) =
    let o =
        instar
            { scene with
                Terminal = true
                Answers = [ Some typed ]
            }
            rank

    nothingStarted o
    Assert.Equal(ExitCode.CannotRun, o.Code)
    Assert.Equal(1, o.Asked)
    Assert.Contains($"Send this code to {fakeCommand}, for {o.Repository}?", o.Out)
    Assert.Contains("[y/N]", o.Out)
    Assert.False(keptFor o fakeCommand)

[<Fact>]
let ``the end of input on a terminal is no`` () =
    let o =
        instar
            { scene with
                Terminal = true
                Answers = [ None ]
            }
            rank

    nothingStarted o
    Assert.Equal(ExitCode.CannotRun, o.Code)

[<Fact>]
let ``yes on a terminal sends, and keeps consent for the repository and command`` () =
    let o =
        instar
            { scene with
                Terminal = true
                Answers = [ Some "y" ]
            }
            rank

    sentTwo o
    Assert.Equal(ExitCode.Success, o.Code)
    Assert.True(keptFor o fakeCommand)
    Assert.Contains("Consent kept in", o.Out)

[<Fact>]
let ``consent kept for the repository and command sends on a terminal without asking`` () =
    let o =
        instar
            { scene with
                Terminal = true
                Kept = [ fakeCommand ]
            }
            rank

    sentTwo o
    Assert.Equal(0, o.Asked)

[<Fact>]
let ``consent kept for another command asks again`` () =
    let o =
        instar
            { scene with
                Terminal = true
                Kept = [ "/usr/local/bin/claude" ]
                Answers = [ Some "n" ]
            }
            rank

    nothingStarted o
    Assert.Equal(1, o.Asked)

[<Fact>]
let ``a store that can't be read sends nothing on a terminal, and --consent still works`` () =
    let refused =
        instar
            { scene with
                Terminal = true
                NoConsentFolder = true
            }
            rank

    nothingStarted refused
    Assert.Equal(ExitCode.CannotRun, refused.Code)
    Assert.Contains("HOME isn't set", refused.Out)

    let flagged =
        instar
            { scene with
                Terminal = true
                NoConsentFolder = true
            }
            (rank @ [ "--consent" ])

    sentTwo flagged

[<Fact>]
let ``rank --dry-run sends nothing and asks nothing, with or without a terminal or consent`` () =
    for terminal in [ false; true ] do
        for kept in [ []; [ fakeCommand ] ] do
            let o =
                instar
                    { scene with
                        Terminal = terminal
                        Kept = kept
                    }
                    (rank @ [ "--dry-run" ])

            nothingStarted o
            Assert.Equal(ExitCode.Success, o.Code)
            Assert.Equal(0, o.Asked)
            Assert.Contains("Dry run: nothing was sent.", o.Out)

[<Fact>]
let ``the dry run writes every prompt, the system prompt, the schema and the command line, and says what would go out``
    ()
    =
    withTempDir "instar-rank-out-" (fun outputs ->
        let o = instar scene (rank @ [ "--dry-run"; "--output"; outputs ])

        let folder =
            Directory.GetDirectories(Path.Combine(outputs, "rank")) |> Array.exactlyOne

        let file name = Path.Combine(folder, name)

        Assert.Equal<string list>(
            [ "0001.txt"; "0002.txt"; "index.tsv"; "system-fsharp.txt" ],
            Directory.GetFiles(file "prompts")
            |> Array.map Path.GetFileName
            |> Array.sort
            |> List.ofArray
        )

        let first = File.ReadAllText(file "prompts/0001.txt")
        Assert.StartsWith("Source file `src/Tiny/Library.fs` (with line numbers):", first)
        Assert.Contains("- if n < lo then lo\n+ if n <= lo then lo", first)
        Assert.Equal(Verdict.schema + "\n", File.ReadAllText(file "schema.json"))
        Assert.Equal(SystemPrompt.forLanguage SystemPrompt.FSharp, File.ReadAllText(file "prompts/system-fsharp.txt"))

        let commandLine = File.ReadAllText(file "command-line.txt")

        Assert.Equal(
            $"{fakeCommand} -p --model claude-sonnet-5-5 --effort medium --output-format stream-json --verbose --json-schema <schema.json> --system-prompt <prompts/system-fsharp.txt> --tools \"\" --strict-mcp-config --setting-sources \"\" --no-session-persistence --max-budget-usd 0.5\n",
            commandLine
        )

        let summary = File.ReadAllText(file "summary.txt")

        for expected in
            [
                "Survivors: 2 in 1 report"
                $"Command:   {fakeCommand} -p --model claude-sonnet-5-5"
                "Model:     claude-sonnet-5-5 at medium effort. The CLI may also use its provider's other models"
                "Calls:     2, one per survivor (caps: 100 calls and $5.00"
                "Files:     1 file whose code goes out:"
                "/work/tiny/src/Tiny/Library.fs (2 survivors)"
                "Bytes:     "
            ] do
            Assert.Contains(expected, summary)
            Assert.Contains(expected, o.Out)

        let bytes =
            [ "prompts/0001.txt"; "prompts/0002.txt" ]
            |> List.sumBy (fun p -> (File.ReadAllBytes(file p)).Length)

        let shownBytes = bytes.ToString("N0", Globalization.CultureInfo.InvariantCulture)
        Assert.Contains($" {shownBytes} of prompts", summary))

[<Fact>]
let ``a dry run over Stryker.NET's seven C# reports would send exactly the 21 combined survivors`` () =
    withTempDir "instar-rank-out-" (fun outputs ->
        let o = instar scene ([ "rank"; "--dry-run"; "--output"; outputs ] @ strykerReports)
        nothingStarted o

        let folder =
            Directory.GetDirectories(Path.Combine(outputs, "rank")) |> Array.exactlyOne

        let prompts = Directory.GetFiles(Path.Combine(folder, "prompts"), "0*.txt")
        Assert.Equal(21, prompts.Length)
        Assert.Contains("Survivors: 21 in 7 reports; 1 without coverage, untested, aren't sent", o.Out)
        Assert.Contains("Calls:     21", o.Out)
        Assert.True(File.Exists(Path.Combine(folder, "prompts", "system-csharp.txt"))))

[<Fact>]
let ``the cap on calls limits the prompts written and sent`` () =
    let config = Some """{ "ai": { "maxCalls": 1 } }"""
    let o = instar { scene with Config = config } (rank @ [ "--consent" ])
    Assert.Equal(2, o.Seen.Length)
    Assert.Contains("Not sent:  1 over the cap of 1 calls (ai.maxCalls or --max-calls)", o.Out)

[<Fact>]
let ``ai.exclude: no code of the files it names goes out, and their survivors are listed as not sent`` () =
    let config = Some """{ "ai": { "exclude": [ "src/Tiny/**" ] } }"""
    // The report's root is /work/tiny, not the repository: the path as the report gives it matches too.
    let o = instar { scene with Config = config } (rank @ [ "--consent" ])
    nothingStarted o
    Assert.Equal(ExitCode.Success, o.Code)
    Assert.Contains("Not sent:  2 its file is in ai.exclude", o.Out)
    Assert.Contains("Files:     0 files whose code goes out", o.Out)
    Assert.Contains("Nothing to send.", o.Out)

[<Fact>]
let ``ai.exclude matches a file by its full path from instar.json's folder`` () =
    let config = Some """{ "ai": { "exclude": [ "/work/tiny/src/**/Library.fs" ] } }"""
    let o = instar { scene with Config = config } (rank @ [ "--dry-run" ])
    Assert.Contains("Not sent:  2 its file is in ai.exclude", o.Out)

[<Theory>]
[<InlineData("src/Tiny", true)>]
[<InlineData("src/Tiny/", true)>]
[<InlineData("src", true)>]
[<InlineData("/work/tiny/src/Tiny", true)>]
[<InlineData("src/Tiny/Library.fs", true)>]
[<InlineData(".", true)>]
[<InlineData("./", true)>]
[<InlineData("/work/tiny", true)>]
[<InlineData("src/Tin", false)>]
[<InlineData("src/Tiny/Lib", false)>]
let ``ai.exclude: a path without wildcards names a file or a folder, and everything under it``
    (entry: string, excluded: bool)
    =
    let config = Some $"""{{ "ai": {{ "exclude": [ "{entry}" ] }} }}"""
    let o = instar { scene with Config = config } (rank @ [ "--dry-run" ])
    Assert.Equal(excluded, o.Out.Contains "Not sent:  2 its file is in ai.exclude")

[<Theory>]
[<InlineData("""{ "ai": { "consent": true } }""")>]
[<InlineData("""{ "consent": true }""")>]
[<InlineData("""{ "ai": { "enabled": true } }""")>]
let ``instar.json can't give consent: it's refused before anything runs`` (config: string) =
    for terminal in [ false; true ] do
        for args in [ rank; [ "run"; "--rank" ] ] do
            let o =
                instar
                    { scene with
                        Terminal = terminal
                        Config = Some config
                    }
                    args

            nothingStarted o
            Assert.Equal(ExitCode.UsageError, o.Code)
            Assert.Contains("never by a file in the repository", o.Err)
            Assert.DoesNotContain("(the run)", o.Out)

[<Fact>]
let ``a command not on PATH: rank exits 4 naming the setting, and starts nothing`` () =
    let o =
        instar
            { scene with
                Found =
                    Error
                        "`claude` isn't on PATH: install the claude CLI, or set ai.command in instar.json to where it is"
            }
            (rank @ [ "--consent" ])

    nothingStarted o
    Assert.Equal(ExitCode.CannotRun, o.Code)
    Assert.Contains("ai.command", o.Err)

[<Fact>]
let ``--withdraw-consent removes the consent kept, and the next ranking asks again`` () =
    let withdrawn =
        instar
            { scene with
                Terminal = true
                Kept = [ fakeCommand ]
            }
            [ "rank"; "--withdraw-consent" ]

    nothingStarted withdrawn
    Assert.Equal(ExitCode.Success, withdrawn.Code)
    Assert.Contains($"Consent withdrawn for {withdrawn.Repository} and {fakeCommand}", withdrawn.Out)
    Assert.False(keptFor withdrawn fakeCommand)

    let none = instar scene [ "rank"; "--withdraw-consent" ]
    Assert.Equal(ExitCode.Success, none.Code)
    Assert.Contains("No consent was kept for", none.Out)

[<Theory>]
[<InlineData("run --dry-run", "--dry-run applies only with --rank")>]
[<InlineData("run --consent", "--consent applies only with --rank")>]
[<InlineData("run --rank --dry-run --consent", "--dry-run and --consent can't be combined")>]
[<InlineData("rank --dry-run --consent", "--dry-run and --consent can't be combined")>]
[<InlineData("rank --withdraw-consent --consent", "--withdraw-consent does nothing else")>]
[<InlineData("rank --withdraw-consent r.json", "--withdraw-consent does nothing else")>]
let ``options that don't go together are usage errors, and nothing runs`` (args: string, error: string) =
    let o = instar scene (args.Split ' ' |> List.ofArray)
    nothingStarted o
    Assert.Equal(ExitCode.UsageError, o.Code)
    Assert.Contains(error, o.Err)
    // The usage starts on a line of its own.
    Assert.DoesNotContain("\\n", o.Err)
    Assert.Contains("\nUSAGE: instar", o.Err)

[<Fact>]
let ``rank with no report named ranks the last run's, and says so when there is none`` () =
    let o = instar scene [ "rank"; "--dry-run" ]
    Assert.Equal(ExitCode.CannotRun, o.Code)
    Assert.Contains("no report named, and no run's report in .instar", o.Err)

// ---------------------------------------------------------------- instar run

[<Fact>]
let ``run without --rank never ranks, with consent kept, on a terminal or not`` () =
    for terminal in [ false; true ] do
        let o =
            instar
                { scene with
                    Terminal = terminal
                    Kept = [ fakeCommand ]
                }
                [ "run" ]

        nothingStarted o
        Assert.Equal(ExitCode.BelowThreshold, o.Code)
        Assert.Equal(0, o.Asked)
        Assert.DoesNotContain("What ranking sends", o.Out)

[<Fact>]
let ``run --rank without a terminal or --consent warns before the run, sends nothing and keeps the run's exit code``
    ()
    =
    for kept in [ []; [ fakeCommand ] ] do
        let o = instar { scene with Kept = kept } [ "run"; "--rank" ]
        nothingStarted o
        Assert.Equal(ExitCode.BelowThreshold, o.Code)
        Assert.StartsWith("WARNING: --rank will send nothing after the run", o.Err)
        Assert.Contains("Nothing was sent", o.Out)

[<Fact>]
let ``run --rank --consent ranks the run's report and keeps the run's exit code`` () =
    for code in [ ExitCode.Success; ExitCode.BelowThreshold; ExitCode.CannotRun ] do
        let o = instar { scene with RunExit = code } [ "run"; "--rank"; "--consent" ]
        sentTwo o
        Assert.Equal(code, o.Code)
        Assert.Contains("Ranked 2 of 2", o.Out)

[<Fact>]
let ``run --rank never takes the benchmark's internal option: a run ranks the user's own code`` () =
    let o = instar { scene with Benchmark = true } [ "run"; "--rank"; "--consent" ]
    sentTwo o
    Assert.Contains("Ranked 2 of 2", o.Out)
    Assert.DoesNotContain("Benchmark:", o.Out)
    // The same report through `rank` takes it.
    let r = instar { scene with Benchmark = true } [ "rank"; tinyReport; "--consent" ]
    Assert.Contains("Benchmark: comments stripped", r.Out)

[<Fact>]
let ``run --rank on a terminal: consent kept sends, none asks after the run, and no sends nothing`` () =
    let kept =
        instar
            { scene with
                Terminal = true
                Kept = [ fakeCommand ]
            }
            [ "run"; "--rank" ]

    sentTwo kept
    Assert.Equal(0, kept.Asked)
    Assert.Equal(ExitCode.BelowThreshold, kept.Code)

    let no =
        instar
            { scene with
                Terminal = true
                Answers = [ Some "n" ]
            }
            [ "run"; "--rank" ]

    nothingStarted no
    Assert.Equal(1, no.Asked)
    Assert.Equal(ExitCode.BelowThreshold, no.Code)
    Assert.True(no.Out.IndexOf "(the run)" < no.Out.IndexOf "[y/N]")

    let yes =
        instar
            { scene with
                Terminal = true
                Answers = [ Some "yes" ]
            }
            [ "run"; "--rank" ]

    sentTwo yes
    Assert.True(keptFor yes fakeCommand)

[<Fact>]
let ``consent the run's own tests write to the store doesn't count: it must be kept before the run`` () =
    let give (store: Consent.Store) (repo: string) =
        store.Give
            {
                Repository = repo
                Command = fakeCommand
            }
            DateTime.UtcNow
        |> Result.defaultWith failwith

    let o =
        instar
            { scene with
                Terminal = true
                During = give
                Answers = [ Some "n" ]
            }
            [ "run"; "--rank" ]

    nothingStarted o
    Assert.Equal(1, o.Asked)

[<Fact>]
let ``consent withdrawn during the run doesn't count either`` () =
    let withdraw (store: Consent.Store) (repo: string) =
        store.Withdraw repo |> Result.defaultWith failwith |> ignore

    let o =
        instar
            { scene with
                Terminal = true
                Kept = [ fakeCommand ]
                During = withdraw
                Answers = [ Some "n" ]
            }
            [ "run"; "--rank" ]

    nothingStarted o
    Assert.Equal(1, o.Asked)

[<Fact>]
let ``run --rank --dry-run sends nothing and asks nothing, with or without a terminal or consent`` () =
    for terminal in [ false; true ] do
        for kept in [ []; [ fakeCommand ] ] do
            let o =
                instar
                    { scene with
                        Terminal = terminal
                        Kept = kept
                    }
                    [ "run"; "--rank"; "--dry-run" ]

            nothingStarted o
            Assert.Equal(ExitCode.BelowThreshold, o.Code)
            Assert.Equal(0, o.Asked)
            Assert.Contains("Dry run: nothing was sent.", o.Out)

[<Fact>]
let ``run --rank with the command not on PATH warns before and after the run, and keeps its exit code`` () =
    let o =
        instar
            { scene with
                Found = Error "`claude` isn't on PATH: set ai.command"
            }
            [ "run"; "--rank"; "--consent" ]

    nothingStarted o
    Assert.Equal(ExitCode.BelowThreshold, o.Code)
    Assert.Contains("WARNING: --rank can't rank after the run: `claude` isn't on PATH", o.Err)
    Assert.Contains("WARNING: --rank: `claude` isn't on PATH", o.Err)


[<Fact>]
let ``ranking's files that can't be written: rank exits 4, and run --rank warns and keeps the run's exit code`` () =
    // A file where the rank folder would be.
    let blocked (_: Consent.Store) (repo: string) =
        File.WriteAllText(Path.Combine(repo, ".instar", "rank"), "")

    let o =
        instar
            { scene with
                During = blocked
                RunExit = ExitCode.Success
            }
            [ "run"; "--rank"; "--consent" ]

    nothingStarted o
    Assert.Equal(ExitCode.Success, o.Code)
    Assert.Contains("WARNING: --rank: the ranking's files can't be read or written", o.Err)

    withTempDir "instar-rank-out-" (fun outputs ->
        File.WriteAllText(Path.Combine(outputs, "rank"), "")
        let o = instar scene (rank @ [ "--consent"; "--output"; outputs ])
        nothingStarted o
        Assert.Equal(ExitCode.CannotRun, o.Code)
        Assert.Contains("ERROR: the ranking's files can't be read or written", o.Err))

let private excluding (folder: string) (patterns: string list) : Instar.Config.Settings.Settings =
    match
        Instar.Config.Settings.merge
            folder
            None
            Instar.Config.ConfigFile.empty
            Instar.Config.Settings.noCommandLineSettings
    with
    | Ok s ->
        { s with
            Ai =
                { s.Ai with
                    Exclude = patterns |> List.map (fun p -> { Base = folder; Pattern = p })
                }
        }
    | Error e -> failwithf "%A" e

[<Fact>]
let ``ai.exclude matches a report's file however its path is spelled`` () =
    let settings = excluding "/work/repo" [ "src/Secret/**" ]
    let excluded full given = Rank.isExcluded settings full given
    // Under the folder, and as a report gives it.
    Assert.True(excluded "/work/repo/src/Secret/Keys.cs" None)
    Assert.True(excluded "/other/root/src/Secret/Keys.cs" (Some "src/Secret/Keys.cs"))
    // From another machine or checkout: a tail of the path matches.
    Assert.True(excluded "/home/runner/work/repo/repo/src/Secret/Keys.cs" None)
    Assert.True(excluded @"C:\agent\repo\src\Secret\Keys.cs" None)
    // Not excluded: another folder under the repository.
    Assert.False(excluded "/work/repo/src/Public/Api.cs" (Some "src/Public/Api.cs"))
    Assert.False(excluded "/work/repo/tests/src/Secret.cs" None)

[<Fact>]
let ``ai.exclude ignores case on every system, the safe side`` () =
    // A report's path can come from a system whose case rule is another; a case-sensitive volume mustn't send it.
    let settings = excluding "/work/repo" [ "src/Secret" ]
    Assert.True(Rank.isExcluded settings "/work/repo/src/secret/Keys.cs" None)
    Assert.True(Rank.isExcluded settings "/elsewhere/repo/SRC/SECRET/Keys.cs" None)
    Assert.False(Rank.isExcluded settings "/work/repo/src/Public/Api.cs" None)

[<Fact>]
let ``ai.exclude matches a file reached through a link to the configuration's folder`` () =
    if not (OperatingSystem.IsWindows()) then
        withTempDir "instar-exclude-" (fun dir ->
            let real = Path.Combine(dir, "real")
            Directory.CreateDirectory(Path.Combine(real, "src", "Secret")) |> ignore
            let link = Path.Combine(dir, "link")
            Directory.CreateSymbolicLink(link, real) |> ignore
            let settings = excluding (CommandLine.physicalPath real) [ "src/Secret/**" ]
            Assert.True(Rank.isExcluded settings (Path.Combine(link, "src", "Secret", "Keys.cs")) None))


[<Fact>]
let ``a report glob finds reports in dot folders, and the last run's report is the default`` () =
    let runs = [ ".instar/runs/20261222-090000/mutation-report.json" ]

    let globbed =
        instar { scene with Reports = runs } [ "rank"; "--dry-run"; "**/mutation-report.json" ]

    Assert.Equal(ExitCode.Success, globbed.Code)
    Assert.Contains("Survivors: 2 in 1 report", globbed.Out)

    let last = instar { scene with Reports = runs } [ "rank"; "--dry-run" ]
    Assert.Equal(ExitCode.Success, last.Code)
    Assert.Contains(".instar/runs/20261222-090000/mutation-report.json", last.Out)

[<Fact>]
let ``a report glob never takes the files a ranking wrote, but takes a user's own beside them`` () =
    // A ranking's folder (it has its summary.txt) and the cache: files there that would read as reports.
    let files =
        [
            ".instar/runs/20261222-090000/mutation-report.json"
            ".instar/rank/20261222-091000/summary.txt"
            ".instar/rank/20261222-091000/html/copy.json"
            ".instar/cache/rank.jsonl"
        ]

    let globbed =
        instar { scene with Reports = files } [ "rank"; "--dry-run"; "**/*.json*" ]

    Assert.Equal(ExitCode.Success, globbed.Code)
    Assert.Contains("Survivors: 2 in 1 report", globbed.Out)

    // Named, a file there is read as given.
    let named =
        instar { scene with Reports = files } [ "rank"; "--dry-run"; ".instar/rank/20261222-091000/html/copy.json" ]

    Assert.Equal(ExitCode.Success, named.Code)

    // With the output a shared folder, a user's own reports in `rank/` and `cache/` folders there are found.
    let shared =
        instar
            { scene with
                Reports = [ "cache/ci/report.json"; "rank/report.json" ]
            }
            [ "rank"; "--dry-run"; "--output"; "."; "cache/**/*.json"; "rank/*.json" ]

    Assert.Equal(ExitCode.Success, shared.Code)
    Assert.Contains("Survivors: 2 in 2 reports", shared.Out)
