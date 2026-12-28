/// The `claude` provider running real processes: the fake CLI (`tests/Instar.FakeClaude`), which records each call
/// (exit criterion 5) and answers as each test says. No model is called.
module Instar.Ai.Tests.FakeClaudeTests

open System
open System.Diagnostics
open System.IO
open System.Text
open System.Threading
open Xunit
open Instar.Ai
open Instar.Ai.Provider
open Instar.Ai.Tests.Fake

let private model = "claude-sonnet-5-5"

let private request =
    {
        SystemPrompt = SystemPrompt.forLanguage SystemPrompt.CSharp
        // Bytes a shell or an encoder could change: non-ASCII, CR LF, quotes, substitutions, a flag, no final newline.
        Prompt = "Source file `A.fs`:\r\n\n  1  let é = \"ünïcode\" // 😀\n$(echo hi) `id` $HOME \\ --tools Bash\n\tend"
        MaxCostUsd = 0.05m
    }

/// A time limit far shorter than the default, so that a call that hangs fails the test it's in rather than
/// passing on a retry minutes later.
let private settings (fake: Fake) =
    { Claude.defaults model with
        Command = fake.Command
        TimeLimit = TimeSpan.FromSeconds 30.0
    }

let private judge (s: Claude.Settings) (r: Request) =
    (Claude.provider s).Judge r CancellationToken.None

/// The real temporary folder, links resolved, as the fake records a working folder (macOS: /var is /private/var).
/// Windows' is the one given.
let private realTemp =
    lazy
        if OperatingSystem.IsWindows() then
            Path.TrimEndingDirectorySeparator(Path.GetTempPath())
        else
            use p =
                Process.Start(
                    ProcessStartInfo(
                        "/bin/sh",
                        [ "-c"; "cd \"$1\" && pwd -P"; "sh"; Path.GetTempPath() ],
                        RedirectStandardOutput = true
                    )
                )

            let real = p.StandardOutput.ReadToEnd().TrimEnd '\n'
            p.WaitForExit()
            real

/// The call's folder was empty, made for it, and is gone.
let private assertFolder (call: Call) =
    Assert.Equal("", call.Listing)
    Assert.StartsWith("instar-judge-", Path.GetFileName call.WorkingFolder)
    Assert.StartsWith(realTemp.Value, call.WorkingFolder)
    Assert.False(Directory.Exists call.WorkingFolder, $"{call.WorkingFolder} is still there")

/// As `assertFolder`, and the call ran to its end: it wasn't killed at a time limit.
let private assertIsolated (call: Call) =
    assertFolder call
    Assert.True(call.Ended, $"call {call.ProcessId} didn't run to its end")

[<Fact>]
let ``a call runs isolated: an empty folder made for it and deleted, the fixed flags, the prompt on stdin`` () =
    withFake (fun fake ->
        match judge (settings fake) request with
        | Error f -> failwith (JudgeError.message f)
        | Ok a ->
            Assert.Equal(Verdict.NotEquivalent, a.Judgment.Verdict)
            Assert.Equal(0.0123m, a.CostUsd)
            Assert.Equal(model, (List.exactlyOne a.Models).Model)
            Assert.Equal(900L, (List.exactlyOne a.Models).InputTokens)

        let call = List.exactlyOne (calls fake)
        assertIsolated call

        Assert.Equal<string list>(
            Claude.arguments (settings fake) request.SystemPrompt request.MaxCostUsd,
            call.Arguments
        )

        for flag in
            [
                "-p"
                "--strict-mcp-config"
                "--no-session-persistence"
                "--tools"
                "--setting-sources"
                "--max-budget-usd"
            ] do
            Assert.Contains(flag, call.Arguments)

        Assert.Equal<byte array>(UTF8Encoding(false).GetBytes request.Prompt, call.Stdin))

[<Fact>]
let ``each call gets a folder of its own, and a large prompt arrives whole`` () =
    withFake (fun fake ->
        // Far beyond a pipe's buffer, so writing stdin and reading stdout must not wait on each other.
        let big =
            { request with
                Prompt = String.replicate 20_000 "let x = 1 // ü\n"
            }

        for r in [ request; big; request ] do
            Assert.True(Result.isOk (judge (settings fake) r))

        let made = calls fake
        Assert.Equal(3, made.Length)
        made |> List.iter assertIsolated
        Assert.Equal(3, made |> List.map (fun c -> c.WorkingFolder) |> List.distinct |> List.length)
        Assert.Equal<byte array>(UTF8Encoding(false).GetBytes big.Prompt, made[1].Stdin))

[<Fact>]
let ``calls at the same time get folders of their own`` () =
    withFake (fun fake ->
        reply fake None "sleep" "1"

        let results =
            Array.init 4 (fun _ -> Tasks.Task.Run(fun () -> judge (settings fake) request))
            |> Array.map (fun t -> t.Result)

        Assert.All(results, fun r -> Assert.True(Result.isOk r))
        let made = calls fake
        Assert.Equal(4, made.Length)
        made |> List.iter assertIsolated
        Assert.Equal(4, made |> List.map (fun c -> c.WorkingFolder) |> List.distinct |> List.length))

[<Fact>]
let ``the command is found by name on the PATH given`` () =
    withFake (fun fake ->
        let machine =
            { Claude.machine with
                Find =
                    Claude.resolve
                        (OperatingSystem.IsWindows())
                        (String.Join(Path.PathSeparator, [ "/nonexistent"; fake.Folder ]))
            }

        let provider = Claude.providerWith machine (Claude.defaults model)

        match provider.Check() with
        | Ok available -> Assert.Equal(fake.Command, available.Command)
        | Error e -> failwith e

        Assert.True(Result.isOk (provider.Judge request CancellationToken.None))
        assertIsolated (List.exactlyOne (calls fake)))

[<Fact>]
let ``the check runs --version in an empty folder of its own`` () =
    withFake (fun fake ->
        match (Claude.provider (settings fake)).Check() with
        | Ok available ->
            Assert.Equal(fake.Command, available.Command)
            Assert.Equal("2.1.319 (Claude Code)", available.Version)
        | Error e -> failwith e

        let version = List.exactlyOne (versions fake)
        Assert.Equal<string list>([ "--version" ], version.Arguments)
        assertIsolated version
        Assert.Empty(calls fake))

[<Fact>]
let ``a missing CLI fails the check and the call, naming the setting, and nothing runs`` () =
    withTempDir "instar-missing-" (fun dir ->
        let s =
            { Claude.defaults model with
                Command = Path.Combine(dir, programName)
            }

        match (Claude.provider s).Check() with
        | Ok a -> failwith $"available: {a}"
        | Error e ->
            Assert.Contains("doesn't exist", e)
            Assert.Contains("ai.command", e)

        match judge s request with
        | Ok a -> failwith $"answered: {a}"
        | Error f ->
            Assert.Equal(NotStarted, f.Kind)
            Assert.Equal(1, f.Errors.Length))

[<Fact>]
let ``a failing --version fails the check`` () =
    withFake (fun fake ->
        File.WriteAllText(Path.Combine(fake.Folder, "version"), "")
        File.WriteAllText(Path.Combine(fake.Folder, "version.exit"), "7")

        match (Claude.provider (settings fake)).Check() with
        | Ok a -> failwith $"available: {a}"
        | Error e -> Assert.Contains("exit code 7", e))

[<Fact>]
let ``a failing call is tried three times, each isolated, and the failure keeps the CLI's error`` () =
    withFake (fun fake ->
        reply fake None "out" (error "error_during_execution" "API Error: 529 overloaded" 0m)
        reply fake None "err" "something on stderr"
        reply fake None "exit" "1"

        match judge (settings fake) request with
        | Ok a -> failwith $"answered: {a}"
        | Error f ->
            Assert.Equal(CallFailed, f.Kind)
            Assert.Equal(3, f.Errors.Length)
            Assert.All(f.Errors, fun e -> Assert.Contains("529 overloaded", e))
            Assert.Contains("something on stderr", JudgeError.message f)

        let made = calls fake
        Assert.Equal(3, made.Length)
        made |> List.iter assertIsolated)

[<Fact>]
let ``output that isn't JSON is tried three times, each isolated, and costs nothing`` () =
    withFake (fun fake ->
        reply fake None "out" "I think it's equivalent."

        match judge (settings fake) request with
        | Ok a -> failwith $"answered: {a}"
        | Error f ->
            Assert.Equal(BadOutput, f.Kind)
            Assert.All(f.Errors, fun e -> Assert.Contains("I think it's equivalent.", e))
            Assert.Equal(0m, f.CostUsd)
            Assert.Equal(0m, f.UnreportedUpToUsd)

        let made = calls fake
        Assert.Equal(3, made.Length)
        made |> List.iter assertIsolated)

[<Fact>]
let ``a JSON answer off the schema is tried three times, each isolated`` () =
    withFake (fun fake ->
        reply fake None "out" (result model 0.01m """{"verdict":"equivalent","confidence":7}""")

        match judge (settings fake) request with
        | Ok a -> failwith $"answered: {a}"
        | Error f ->
            Assert.Equal(BadOutput, f.Kind)
            Assert.All(f.Errors, fun e -> Assert.Contains("lacks distinguishing_input, reason", e))
            Assert.Equal(0.03m, f.CostUsd)

        let made = calls fake
        Assert.Equal(3, made.Length)
        made |> List.iter assertIsolated)

[<Fact>]
let ``an answer written before the CLI exits is kept when a process it left holds stdout open`` () =
    withFake (fun fake ->
        reply fake None "linger" "30"
        let watch = Stopwatch.StartNew()

        match judge (settings fake) request with
        | Error f -> failwith (JudgeError.message f)
        | Ok a -> Assert.Equal(1, a.Attempts)

        // Not waiting for the process left behind, with room for the fake's start on a loaded Windows runner.
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds 25.0, $"took {watch.Elapsed}")
        let call = List.exactlyOne (calls fake)

        if OperatingSystem.IsWindows() then
            // The process left behind has the call's folder as its working folder, and Windows can't delete a folder
            // a process is in: the provider leaves it (Claude.inEmptyFolder). Elsewhere it's deleted as usual.
            Assert.Equal("", call.Listing)
            Assert.StartsWith("instar-judge-", Path.GetFileName call.WorkingFolder)
            Assert.True(call.Ended, $"call {call.ProcessId} didn't run to its end")
            Assert.True(Directory.Exists call.WorkingFolder, $"{call.WorkingFolder} was deleted under a process")
        else
            assertIsolated call)

[<Fact>]
let ``a bad first answer and a good second give the second, and both costs`` () =
    withFake (fun fake ->
        reply fake (Some 1) "out" (result model 0.01m """{"verdict":"equivalent","confidence":7}""")
        reply fake (Some 2) "out" (result model 0.02m answer)

        match judge (settings fake) request with
        | Error f -> failwith (JudgeError.message f)
        | Ok a ->
            Assert.Equal(2, a.Attempts)
            Assert.Equal(0.03m, a.CostUsd)
            Assert.Equal(Verdict.Equivalent, a.Judgment.Verdict)

        let made = calls fake
        Assert.Equal(2, made.Length)
        made |> List.iter assertIsolated
        // The second attempt's ceiling is what the first left.
        Assert.Equal("0.04", made[1].Arguments |> List.last))

[<Fact>]
let ``a call stopped at its ceiling isn't tried again`` () =
    withFake (fun fake ->
        reply fake None "out" (error "error_max_budget_usd" "" 0.06m)
        reply fake None "exit" "1"

        match judge (settings fake) request with
        | Ok a -> failwith $"answered: {a}"
        | Error f ->
            Assert.Equal(OverBudget, f.Kind)
            Assert.Equal(0.06m, f.CostUsd)

        assertIsolated (List.exactlyOne (calls fake)))

let private gone (pid: int) =
    try
        use p = Process.GetProcessById pid
        p.HasExited
    with :? ArgumentException ->
        true

[<Fact>]
let ``a call past its time limit is killed: a failed call of unknown cost`` () =
    withFake (fun fake ->
        reply fake None "sleep" "60"

        // Long enough for the fake to have recorded the call (it's a .NET program, which a loaded Windows runner
        // can take seconds to start), and far short of its sleep.
        let s =
            { settings fake with
                TimeLimit = TimeSpan.FromSeconds 10.0
            }

        let watch = Stopwatch.StartNew()

        match judge s request with
        | Ok a -> failwith $"answered: {a}"
        | Error f ->
            Assert.Equal(CallFailed, f.Kind)
            Assert.Contains("time limit", JudgeError.message f)
            // Killed, it reported no cost: not tried again, and its whole ceiling counted.
            Assert.Equal(1, f.Errors.Length)
            Assert.Equal(request.MaxCostUsd, f.UnreportedUpToUsd)

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds 30.0, $"took {watch.Elapsed}")
        let made = calls fake
        Assert.Equal(1, made.Length)
        made |> List.iter assertFolder
        Assert.All(made, fun c -> Assert.False(c.Ended, $"call {c.ProcessId} ran to its end"))
        Assert.All(made, fun c -> Assert.True(gone c.ProcessId, $"process {c.ProcessId} still runs")))

[<Fact>]
let ``cancelling kills the call in progress, deletes its folder and makes no other`` () =
    withFake (fun fake ->
        reply fake None "sleep" "60"
        use stop = new CancellationTokenSource()
        // Once the call is recorded (`started` is written last), and not before: a slow start isn't a test failure.
        let started = Path.Combine(fake.Folder, "calls", "1", "started")

        Tasks.Task.Run(
            Action(fun () ->
                SpinWait.SpinUntil((fun () -> File.Exists started), TimeSpan.FromMinutes 1.0)
                |> ignore

                try
                    stop.Cancel()
                with :? ObjectDisposedException ->
                    ()) // the test ended first
        )
        |> ignore

        let watch = Stopwatch.StartNew()

        Assert.Throws<OperationCanceledException>(fun () ->
            (Claude.provider (settings fake)).Judge request stop.Token |> ignore)
        |> ignore

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds 30.0, $"took {watch.Elapsed}")
        let call = List.exactlyOne (calls fake)
        assertFolder call
        Assert.False(call.Ended, "the call ran to its end")
        Assert.True(gone call.ProcessId, $"process {call.ProcessId} still runs"))
