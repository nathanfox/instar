/// The `claude` provider's logic, on a machine that records calls and answers as told: no process is started.
module Instar.Ai.Tests.ClaudeTests

open System
open System.IO
open System.Threading
open Xunit
open Instar.Ai
open Instar.Ai.Command
open Instar.Ai.Provider
open Instar.Ai.Tests.Fake

let private model = "claude-sonnet-5-5"
let private settings = Claude.defaults model

let private request =
    {
        SystemPrompt = SystemPrompt.forLanguage SystemPrompt.FSharp
        Prompt = "Is it equivalent?"
        MaxCostUsd = 0.05m
    }

/// A call as the recording machine saw it.
type private Seen =
    {
        Program: string
        Arguments: string list
        Folder: string
        /// The folder existed and was empty when the call started.
        WasEmpty: bool
        Input: string
        TimeLimit: TimeSpan
    }

let private finished (exitCode: int) (output: string) =
    {
        ExitCode = exitCode
        StandardOutput = output
        StandardError = ""
        TimedOut = false
        Duration = TimeSpan.FromSeconds 1.0
    }

/// A machine whose command is found at /fake/claude and whose calls answer, in turn, with `replies` (the last one
/// again when they run out); and the calls it saw.
let private recording (replies: (unit -> Result<Finished, string>) list) =
    let seen = ResizeArray<Seen>()

    let run: Runner =
        fun program arguments folder input limit _ ->
            seen.Add
                {
                    Program = program
                    Arguments = arguments
                    Folder = folder
                    WasEmpty =
                        Directory.Exists folder
                        && Seq.isEmpty (Directory.EnumerateFileSystemEntries folder)
                    Input = input
                    TimeLimit = limit
                }

            replies[min (seen.Count - 1) (replies.Length - 1)]()

    {
        Claude.Run = run
        Claude.Find = fun _ -> Ok "/fake/claude"
    },
    seen

let private answers (output: string) = fun () -> Ok(finished 0 output)

let private success = answers (result model 0.0123m answer)

let private judge machine (r: Request) =
    (Claude.providerWith machine settings).Judge r CancellationToken.None

let private budgetOf (s: Seen) =
    let i = s.Arguments |> List.findIndex ((=) "--max-budget-usd")
    s.Arguments[i + 1]

[<Fact>]
let ``a call carries the fixed flags in a fixed order, the ceiling last`` () =
    let machine, seen = recording [ success ]
    judge machine request |> ignore

    Assert.Equal<string list>(
        [
            "-p"
            "--model"
            model
            "--effort"
            "medium"
            "--output-format"
            "json"
            "--json-schema"
            Verdict.schema
            "--system-prompt"
            request.SystemPrompt
            "--tools"
            ""
            "--strict-mcp-config"
            "--setting-sources"
            ""
            "--no-session-persistence"
            "--max-budget-usd"
            "0.05"
        ],
        seen[0].Arguments
    )

    Assert.Equal("/fake/claude", seen[0].Program)
    Assert.Equal(settings.TimeLimit, seen[0].TimeLimit)

[<Fact>]
let ``the prompt is the input, and nothing of it is on the command line`` () =
    let machine, seen = recording [ success ]

    let r =
        { request with
            Prompt = "a prompt that names --tools Bash and $(rm -rf ~)"
        }

    judge machine r |> ignore
    Assert.Equal(r.Prompt, seen[0].Input)
    Assert.DoesNotContain(seen[0].Arguments, fun a -> a.Contains "rm -rf")

[<Fact>]
let ``each attempt runs in an empty folder made for it, deleted after`` () =
    let offSchema = answers (result model 0.001m """{"verdict":"perhaps"}""")
    let machine, seen = recording [ offSchema; offSchema; success ]

    match judge machine request with
    | Ok a -> Assert.Equal(3, a.Attempts)
    | Error f -> failwith (JudgeError.message f)

    Assert.Equal(3, seen.Count)
    Assert.All(seen, fun s -> Assert.True(s.WasEmpty, s.Folder))
    Assert.All(seen, fun s -> Assert.False(Directory.Exists s.Folder, s.Folder))
    Assert.All(seen, fun s -> Assert.StartsWith("instar-judge-", Path.GetFileName s.Folder))
    Assert.Equal(3, seen |> Seq.map (fun s -> s.Folder) |> Seq.distinct |> Seq.length)
    Assert.All(seen, fun s -> Assert.NotEqual<string>(Environment.CurrentDirectory, s.Folder))

[<Fact>]
let ``the folder is deleted when the call leaves files in it, or throws`` () =
    let folders = ResizeArray<string>()

    let leaves: Runner =
        fun _ _ folder _ _ _ ->
            folders.Add folder
            Directory.CreateDirectory(Path.Combine(folder, "sub")) |> ignore
            File.WriteAllText(Path.Combine(folder, "sub", "left.txt"), "x")
            Ok(finished 0 (result model 0.01m answer))

    let throws: Runner =
        fun _ _ folder _ _ _ ->
            folders.Add folder
            raise (OperationCanceledException())

    let machine run =
        {
            Claude.Run = run
            Claude.Find = fun _ -> Ok "/fake/claude"
        }

    Assert.True(Result.isOk (judge (machine leaves) request))

    Assert.Throws<OperationCanceledException>(fun () -> judge (machine throws) request |> ignore)
    |> ignore

    Assert.Equal(2, folders.Count)
    Assert.All(folders, fun f -> Assert.False(Directory.Exists f, f))

[<Fact>]
let ``an answer gives the verdict, the models with their tokens, and the cost`` () =
    let output =
        """{"type":"result","subtype":"success","is_error":false,"result":"","total_cost_usd":0.0162066,"""
        + """"structured_output":{"verdict":"equivalent","confidence":0.98,"distinguishing_input":"none","reason":"adds 0"},"""
        + """"modelUsage":{"claude-haiku-5-5":{"inputTokens":350,"outputTokens":20,"cacheReadInputTokens":0,"""
        + """"cacheCreationInputTokens":0,"costUSD":0.000045},"claude-sonnet-5-5":{"inputTokens":1200,"outputTokens":310,"""
        + """"cacheReadInputTokens":5,"cacheCreationInputTokens":7,"costUSD":0.0161616}}}"""

    let machine, _ = recording [ answers output ]

    match judge machine request with
    | Error f -> failwith (JudgeError.message f)
    | Ok a ->
        Assert.Equal(Verdict.Equivalent, a.Judgement.Verdict)
        Assert.Equal(0.98, a.Judgement.Confidence)
        Assert.Equal("none", a.Judgement.DistinguishingInput)
        Assert.Equal("adds 0", a.Judgement.Reason)
        Assert.Equal(0.0162066m, a.CostUsd)
        Assert.Equal(1, a.Attempts)

        Assert.Equal<ModelUsage list>(
            [
                {
                    Model = "claude-haiku-5-5"
                    InputTokens = 350L
                    OutputTokens = 20L
                    CacheReadInputTokens = 0L
                    CacheCreationInputTokens = 0L
                    CostUsd = 0.000045m
                }
                {
                    Model = "claude-sonnet-5-5"
                    InputTokens = 1200L
                    OutputTokens = 310L
                    CacheReadInputTokens = 5L
                    CacheCreationInputTokens = 7L
                    CostUsd = 0.0161616m
                }
            ],
            a.Models
        )

[<Theory>]
[<InlineData("claude-sonnet-5-5[1m]", true)>]
[<InlineData("claude-sonnet-5-5-20261101", true)>]
[<InlineData("claude-sonnet-5-5-20261101[1m]", true)>]
[<InlineData("claude-sonnet-5-5-1", false)>]
[<InlineData("claude-sonnet-5-50", false)>]
[<InlineData("xclaude-sonnet-5-5", false)>]
let ``a model id with a snapshot date or context window is the model asked for, and no other``
    (id: string, same: bool)
    =
    let machine, _ = recording [ answers (result id 0.01m answer) ]

    match judge machine request with
    | Ok _ -> Assert.True(same, $"{id} taken for {model}")
    | Error f ->
        Assert.False(same, JudgeError.message f)
        Assert.Equal(WrongModel, f.Kind)

[<Fact>]
let ``a model asked for with a context window is matched by its id, with or without a date`` () =
    for reported in
        [
            "claude-sonnet-5-5[1m]"
            "claude-sonnet-5-5-20261101[1m]"
            "claude-sonnet-5-5"
        ] do
        let machine, _ = recording [ answers (result reported 0.01m answer) ]

        let s =
            { settings with
                Model = "claude-sonnet-5-5[1m]"
            }

        match (Claude.providerWith machine s).Judge request CancellationToken.None with
        | Ok _ -> ()
        | Error f -> failwith $"{reported}: {JudgeError.message f}"

[<Fact>]
let ``an answer written mostly by another model isn't the model's asked for`` () =
    let usage (m: string) (out: int) =
        $"\"{m}\":{{\"inputTokens\":900,\"outputTokens\":{out},\"costUSD\":0.01}}"

    let reply (usages: string list) =
        answers (
            """{"type":"result","subtype":"success","is_error":false,"total_cost_usd":0.02,"structured_output":"""
            + answer
            + ""","modelUsage":{"""
            + String.Join(",", usages)
            + "}}"
        )

    let outcome usages =
        let machine, _ = recording [ reply usages ]
        judge machine request

    // The CLI's own small model beside the one asked for: the answer is the one asked for's.
    Assert.True(Result.isOk (outcome [ usage "claude-haiku-5-5" 15; usage model 300 ]))

    // Another model took over (a fallback, a plan limit): refused, not tried again.
    for usages in
        [
            [ usage model 0; usage "claude-haiku-5-5" 300 ]
            [ usage model 20; usage "claude-opus-5-5" 300 ]
            [ usage model 0 ]
        ] do
        match outcome usages with
        | Ok a -> failwith $"answered: {a}"
        | Error f -> Assert.Equal(WrongModel, f.Kind)

[<Fact>]
let ``a failed call is tried twice more, each with what is left of the ceiling, and every attempt's cost counts`` () =
    let machine, seen =
        recording
            [
                answers (error "error_during_execution" "overloaded" 0.01m)
                >> Result.map (fun f -> { f with ExitCode = 1 })
                answers (result model 0.015m """{"verdict":"perhaps"}""")
                answers (result model 0.02m answer)
            ]

    match judge machine request with
    | Error f -> failwith (JudgeError.message f)
    | Ok a ->
        Assert.Equal(3, a.Attempts)
        Assert.Equal(0.045m, a.CostUsd)

    Assert.Equal<string list>([ "0.05"; "0.04"; "0.025" ], seen |> Seq.map budgetOf |> List.ofSeq)

[<Fact>]
let ``three failed calls give a failure with each attempt's error`` () =
    let failing =
        fun () ->
            Ok
                { finished 1 (error "error_during_execution" "Invalid API key · Please run /login" 0m) with
                    StandardError = "login needed"
                }

    let machine, seen = recording [ failing ]

    match judge machine request with
    | Ok a -> failwith $"answered: {a}"
    | Error f ->
        Assert.Equal(CallFailed, f.Kind)
        Assert.Equal(3, f.Errors.Length)
        Assert.All(f.Errors, fun e -> Assert.Contains("Invalid API key", e))
        Assert.All(f.Errors, fun e -> Assert.Contains("login needed", e))
        Assert.Contains("exit code 1", JudgeError.message f)
        Assert.Contains("(3 attempts)", JudgeError.message f)

    Assert.Equal(3, seen.Count)

[<Theory>]
[<InlineData("")>]
[<InlineData("Error: something broke")>]
[<InlineData("[1,2]")>]
let ``output that isn't a JSON result is tried twice more, and costs nothing`` (output: string) =
    let machine, seen = recording [ answers output ]

    match judge machine request with
    | Ok a -> failwith $"answered: {a}"
    | Error f ->
        Assert.Equal(BadOutput, f.Kind)
        Assert.Equal(3, f.Errors.Length)
        Assert.Equal(0m, f.CostUsd)
        Assert.Equal(0m, f.UnreportedUpToUsd)

    // No session ran, so each attempt has the whole ceiling.
    Assert.Equal<string list>([ "0.05"; "0.05"; "0.05" ], seen |> Seq.map budgetOf |> List.ofSeq)

[<Theory>]
[<InlineData("""{"type":"result","subtype":"success","is_error":false,"total_cost_usd":0.01,"modelUsage":{"claude-sonnet-5-5":{}}}""")>]
[<InlineData("""{"type":"result","subtype":"success","is_error":false,"total_cost_usd":0.01,"structured_output":{"verdict":"equivalent"},"modelUsage":{"claude-sonnet-5-5":{}}}""")>]
[<InlineData("""{"type":"result","subtype":"success","is_error":false,"total_cost_usd":0.01,"structured_output":{"verdict":"equivalent","confidence":2,"distinguishing_input":"","reason":""},"modelUsage":{"claude-sonnet-5-5":{}}}""")>]
[<InlineData("""{"type":"result","subtype":"success","is_error":false,"total_cost_usd":0.01,"structured_output":{"verdict":"equivalent","confidence":0.5,"distinguishing_input":"","reason":""}}""")>]
let ``a JSON result whose answer isn't the schema's is tried twice more, then is a failure`` (output: string) =
    let machine, seen = recording [ answers output ]

    match judge machine request with
    | Ok a -> failwith $"answered: {a}"
    | Error f ->
        Assert.Equal(BadOutput, f.Kind)
        Assert.Equal(3, f.Errors.Length)
        Assert.Equal(0.03m, f.CostUsd)
        Assert.Equal(0m, f.UnreportedUpToUsd)

    Assert.Equal(3, seen.Count)

[<Fact>]
let ``output that isn't JSON from a call that failed is a failed call`` () =
    let machine, _ =
        recording
            [
                fun () ->
                    Ok
                        { finished 2 "" with
                            StandardError = "unknown option '--effort'"
                        }
            ]

    match judge machine request with
    | Ok a -> failwith $"answered: {a}"
    | Error f ->
        Assert.Equal(CallFailed, f.Kind)
        Assert.Contains("unknown option '--effort'", JudgeError.message f)
        Assert.Equal(3, f.Errors.Length)
        Assert.Equal(0m, f.UnreportedUpToUsd)

[<Fact>]
let ``a call that reached its ceiling isn't tried again`` () =
    let machine, seen =
        recording
            [
                answers (error "error_max_budget_usd" "" 0.051m)
                >> Result.map (fun f -> { f with ExitCode = 1 })
            ]

    match judge machine request with
    | Ok a -> failwith $"answered: {a}"
    | Error f ->
        Assert.Equal(OverBudget, f.Kind)
        Assert.Equal(0.051m, f.CostUsd)
        Assert.Contains("cost ceiling", JudgeError.message f)

    Assert.Equal(1, seen.Count)

[<Fact>]
let ``no attempt is made once nothing is left of the ceiling`` () =
    let costly, seen =
        recording [ answers (result model 0.02m """{"verdict":"perhaps"}""") ]

    match judge costly { request with MaxCostUsd = 0.02m } with
    | Ok a -> failwith $"answered: {a}"
    | Error f ->
        // The attempt's own error, with why there was no other.
        Assert.Equal(BadOutput, f.Kind)
        Assert.Equal(0.02m, f.CostUsd)
        Assert.Equal(1, f.Errors.Length)
        Assert.Contains("not tried again: nothing is left", JudgeError.message f)

    Assert.Equal(1, seen.Count)

    for nothing in [ 0m; -1m; 0.0000004m ] do
        let none, seen = recording [ success ]

        match judge none { request with MaxCostUsd = nothing } with
        | Ok a -> failwith $"answered: {a}"
        | Error f -> Assert.Equal(OverBudget, f.Kind)

        Assert.Empty seen

[<Fact>]
let ``an answer from another model isn't a verdict, and isn't tried again`` () =
    let machine, seen = recording [ answers (result "claude-haiku-5-5" 0.001m answer) ]

    match judge machine request with
    | Ok a -> failwith $"answered: {a}"
    | Error f ->
        Assert.Equal(WrongModel, f.Kind)
        Assert.Contains("claude-haiku-5-5", JudgeError.message f)
        Assert.Contains(model, JudgeError.message f)

    Assert.Equal(1, seen.Count)

[<Fact>]
let ``a call that took too long is a failed call of unknown cost, not tried again`` () =
    let machine, seen =
        recording [ (fun () -> Ok { finished -1 "" with TimedOut = true }); success ]

    match judge machine request with
    | Ok a -> failwith $"answered: {a}"
    | Error f ->
        Assert.Equal(CallFailed, f.Kind)
        Assert.Contains("time limit", JudgeError.message f)
        Assert.Contains("not tried again: killed while it ran", JudgeError.message f)
        Assert.Equal(0.05m, f.UnreportedUpToUsd)

    Assert.Equal(1, seen.Count)

[<Fact>]
let ``after an attempt of known cost the next has what is left, and one of unknown cost counts that`` () =
    let machine, seen =
        recording
            [
                answers (result model 0.01m """{"verdict":"perhaps"}""")
                (fun () -> Ok { finished -1 "" with TimedOut = true })
            ]

    match judge machine request with
    | Ok a -> failwith $"answered: {a}"
    | Error f ->
        Assert.Equal(CallFailed, f.Kind)
        Assert.Equal(0.01m, f.CostUsd)
        Assert.Equal(0.04m, f.UnreportedUpToUsd)

    Assert.Equal(2, seen.Count)

[<Fact>]
let ``a runner that throws is a failed call of unknown cost, and the folder is still deleted`` () =
    let folders = ResizeArray<string>()

    let machine =
        {
            Claude.Run =
                fun _ _ folder _ _ _ ->
                    folders.Add folder
                    raise (InvalidOperationException "broken pipe somewhere")
            Claude.Find = fun _ -> Ok "/fake/claude"
        }

    match judge machine request with
    | Ok a -> failwith $"answered: {a}"
    | Error f ->
        Assert.Equal(CallFailed, f.Kind)
        Assert.Contains("broken pipe somewhere", JudgeError.message f)
        Assert.Equal(0.05m, f.UnreportedUpToUsd)

    Assert.False(Directory.Exists(Seq.exactlyOne folders))

[<Fact>]
let ``a command that can't be started or found isn't tried again`` () =
    let machine, seen =
        recording [ fun () -> Error "/fake/claude can't be started: permission denied" ]

    match judge machine request with
    | Ok a -> failwith $"answered: {a}"
    | Error f ->
        Assert.Equal(NotStarted, f.Kind)
        Assert.Contains("permission denied", JudgeError.message f)

    Assert.Equal(1, seen.Count)

    let missing =
        {
            Claude.Run = fun _ _ _ _ _ _ -> failwith "nothing should run"
            Claude.Find = fun _ -> Error "`claude` isn't on PATH"
        }

    match judge missing request with
    | Ok a -> failwith $"answered: {a}"
    | Error f ->
        Assert.Equal(NotStarted, f.Kind)
        Assert.Equal<string list>([ "`claude` isn't on PATH" ], f.Errors)

[<Theory>]
[<InlineData("--tools", "medium")>]
[<InlineData("-p", "medium")>]
[<InlineData("", "medium")>]
[<InlineData("claude sonnet", "medium")>]
[<InlineData("claude-sonnet-5-5", "huge")>]
[<InlineData("claude-sonnet-5-5", "")>]
[<InlineData("claude-sonnet-5-5", "--tools")>]
let ``a model or effort the CLI could misread runs nothing`` (model: string, effort: string) =
    let machine, seen = recording [ success ]

    let s =
        { Claude.defaults model with
            Effort = effort
        }

    match (Claude.providerWith machine s).Judge request CancellationToken.None with
    | Ok a -> failwith $"answered: {a}"
    | Error f ->
        Assert.Equal(NotStarted, f.Kind)
        Assert.Contains("ai.", JudgeError.message f)

    Assert.True(Result.isError ((Claude.providerWith machine s).Check()))
    Assert.Empty seen

[<Theory>]
[<InlineData(0.0)>]
[<InlineData(-1.0)>]
[<InlineData(3601.0)>]
[<InlineData(2592000.0)>]
let ``a time limit of nothing or over an hour runs nothing`` (seconds: float) =
    let machine, seen = recording [ success ]

    let s =
        { settings with
            TimeLimit = TimeSpan.FromSeconds seconds
        }

    match (Claude.providerWith machine s).Judge request CancellationToken.None with
    | Ok a -> failwith $"answered: {a}"
    | Error f -> Assert.Equal(NotStarted, f.Kind)

    Assert.Empty seen

[<Fact>]
let ``cancelling stops before the next attempt`` () =
    use stop = new CancellationTokenSource()

    let machine, seen =
        recording
            [
                fun () ->
                    stop.Cancel()
                    Ok(finished 0 (result model 0.01m """{"verdict":"perhaps"}"""))
            ]

    Assert.Throws<OperationCanceledException>(fun () ->
        (Claude.providerWith machine settings).Judge request stop.Token |> ignore)
    |> ignore

    Assert.Equal(1, seen.Count)
    Assert.False(Directory.Exists seen[0].Folder)

    let machine, seen = recording [ success ]

    Assert.Throws<OperationCanceledException>(fun () ->
        (Claude.providerWith machine settings).Judge request stop.Token |> ignore)
    |> ignore

    Assert.Empty seen

[<Fact>]
let ``the check runs --version in an empty folder and gives the command and its version`` () =
    let machine, seen = recording [ answers "2.1.319 (Claude Code)\n" ]

    match (Claude.providerWith machine settings).Check() with
    | Ok available ->
        Assert.Equal("/fake/claude", available.Command)
        Assert.Equal("2.1.319 (Claude Code)", available.Version)
    | Error e -> failwith e

    Assert.Equal<string list>([ "--version" ], seen[0].Arguments)
    Assert.True(seen[0].WasEmpty)
    Assert.False(Directory.Exists seen[0].Folder)

[<Fact>]
let ``the check fails, saying why, when --version fails, says nothing or the command is missing`` () =
    let check replies =
        let machine, _ = recording replies
        (Claude.providerWith machine settings).Check()

    match
        check
            [
                fun () ->
                    Ok
                        { finished 3 "" with
                            StandardError = "broken install"
                        }
            ]
    with
    | Ok a -> failwith $"available: {a}"
    | Error e ->
        Assert.Contains("exit code 3", e)
        Assert.Contains("broken install", e)

    Assert.True(Result.isError (check [ answers "  " ]))
    Assert.True(Result.isError (check [ fun () -> Ok { finished -1 "" with TimedOut = true } ]))
    Assert.True(Result.isError (check [ fun () -> Error "can't be started" ]))

    let missing =
        {
            Claude.Run = fun _ _ _ _ _ _ -> failwith "nothing should run"
            Claude.Find = fun _ -> Error "`claude` isn't on PATH: set ai.command"
        }

    match (Claude.providerWith missing settings).Check() with
    | Ok a -> failwith $"available: {a}"
    | Error e -> Assert.Contains("ai.command", e)

[<Fact>]
let ``the command line is the program and the call's arguments, without the prompt`` () =
    let machine, _ = recording [ success ]
    let line = (Claude.providerWith machine settings).CommandLine request
    Assert.Equal("/fake/claude", List.head line)
    Assert.Equal<string list>(Claude.arguments settings request.SystemPrompt request.MaxCostUsd, List.tail line)
    Assert.DoesNotContain(request.Prompt, line)

[<Theory>]
[<InlineData("0.05", "0.05")>]
[<InlineData("0.5", "0.5")>]
[<InlineData("1", "1")>]
[<InlineData("0.0499999999", "0.049999")>]
[<InlineData("0.0000014", "0.000001")>]
[<InlineData("12.34", "12.34")>]
let ``the ceiling is written in dollars, invariant, rounded down to 6 decimals`` (usd: string, text: string) =
    Assert.Equal(text, Claude.budgetText (Decimal.Parse(usd, Globalization.CultureInfo.InvariantCulture)))
