/// Ranking after consent (M4 T5: D5 and D7, exit criterion 6), through `CommandLine.runWith` on a machine that
/// answers each call as the test says: the order, 4 calls at a time, both caps and the ceilings, three failures in a
/// row, the not-ranked list, `ranking.json`, the console and the HTML copies, and that no report changes.
module Instar.Cli.Tests.RankingTests

open System
open System.Globalization
open System.IO
open System.Security.Cryptography
open System.Text.Json
open System.Text.RegularExpressions
open System.Threading
open Xunit
open Instar.Ai
open Instar.Cli
open Instar.Cli.Tests.RankTests

/// The CLI's stream for a verdict, from the model the call asked for, at this cost.
let private replyWith (verdict: string) (confidence: float) (cost: decimal) (arguments: string list) =
    let model = modelOf arguments

    let c = cost.ToString(CultureInfo.InvariantCulture)
    let conf = confidence.ToString(CultureInfo.InvariantCulture)

    finished (
        streamOf (Some model)
        <| $"""{{"type":"result","subtype":"success","is_error":false,"result":"","total_cost_usd":{c},"""
           + $""""structured_output":{{"verdict":"{verdict}","confidence":{conf},"distinguishing_input":"input for {verdict}","reason":"because <&>"}},"""
           + $""""modelUsage":{{"{model}":{{"inputTokens":900,"outputTokens":120,"costUSD":{c}}}}}}}"""
    )

/// A call that fails: the CLI's error, ending its stream.
let private failing (_: string list) =
    { finished (
          streamOf
              None
              """{"type":"result","subtype":"error_during_execution","is_error":true,"result":"no login","total_cost_usd":0}"""
      ) with
        ExitCode = 1
    }

let private ceilingOf (arguments: string list) =
    arguments
    |> List.pairwise
    |> List.pick (fun (a, b) ->
        if a = "--max-budget-usd" then
            Some(Decimal.Parse(b, CultureInfo.InvariantCulture))
        else
            None)

/// The mutant's first line, from the prompt.
let private lineOf (input: string) =
    int (Regex.Match(input, @"changes lines? (\d+)").Groups[1].Value)

let private csharp = [ "rank"; "--consent" ] @ strykerReports

/// Runs `args` with `--output` in a folder of its own, and gives the outcome and the ranking's folder.
let private ranked (scene: Scene) (args: string list) (check: Outcome -> string -> unit) =
    withTempDir "instar-ranking-" (fun outputs ->
        let o = instar scene (args @ [ "--output"; outputs ])

        let folder =
            Directory.GetDirectories(Path.Combine(outputs, "rank")) |> Array.exactlyOne

        check o folder)

let private rankingJson (folder: string) =
    JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "ranking.json"))).RootElement

let private items (e: JsonElement) (name: string) =
    e.GetProperty(name).EnumerateArray() |> List.ofSeq

let private text (e: JsonElement) (name: string) = e.GetProperty(name).GetString()

// ---------------------------------------------------------------- the order

[<Fact>]
let ``likely gaps come first by the probability of a gap, then likely equivalents, then the not ranked`` () =
    // By line: even lines equivalent, odd not; the confidence from the line, so there are ties.
    let reply (arguments: string list) (input: string) =
        let line = lineOf input
        let verdict = if line % 2 = 0 then "equivalent" else "not_equivalent"
        Ok(replyWith verdict (0.5 + float (line % 5) / 10.0) 0.01m arguments)

    ranked { scene with Reply = reply } (csharp @ [ "--max-calls"; "15" ]) (fun o folder ->
        Assert.Equal(ExitCode.Success, o.Code)
        let r = rankingJson folder
        let order = items r "order"
        Assert.Equal(15, order.Length)
        Assert.Equal<int list>([ 1..15 ], order |> List.map (fun e -> e.GetProperty("rank").GetInt32()))

        let verdicts = order |> List.map (fun e -> text e "verdict")
        let gaps = verdicts |> List.takeWhile ((=) "not_equivalent") |> List.length
        Assert.True(gaps > 0 && gaps < 15)
        Assert.All(verdicts |> List.skip gaps, (fun v -> Assert.Equal("equivalent", v)))

        // Within each group, the probability of a gap never rises; equal ones keep report order.
        let key (e: JsonElement) =
            e.GetProperty("gapProbability").GetDouble(),
            (text e "file", e.GetProperty("location").GetProperty("start").GetProperty("line").GetInt32())

        for group in [ List.take gaps order; List.skip gaps order ] do
            for a, b in List.pairwise (group |> List.map key) do
                Assert.True(fst a > fst b || (fst a = fst b && snd a <= snd b), $"{a} before {b}")

        // The 6 over the cap of 15 calls are listed, in report order, after the ranked.
        let notRanked = items r "notRanked"
        Assert.Equal(6, notRanked.Length)

        Assert.All(
            notRanked,
            (fun e -> Assert.Equal("over the cap of 15 calls (ai.maxCalls or --max-calls)", text e "reason"))
        )

        let gapsAt = o.Out.IndexOf "Likely real gaps ("
        let equivalentsAt = o.Out.IndexOf "Likely equivalent ("
        let notRankedAt = o.Out.IndexOf "Not ranked (6):"
        Assert.True(0 < gapsAt && gapsAt < equivalentsAt && equivalentsAt < notRankedAt, o.Out))

[<Fact>]
let ``the console gives each survivor's place, change, verdict, confidence and distinguishing input`` () =
    let reply (arguments: string list) (input: string) =
        if lineOf input = 6 then
            Ok(replyWith "equivalent" 0.7 0.0231948m arguments)
        else
            Ok(replyWith "not_equivalent" 0.6 0.0231948m arguments)

    let o = instar { scene with Reply = reply } [ "rank"; tinyReport; "--consent" ]
    Assert.Equal(ExitCode.Success, o.Code)
    let library = shownFull "/work/tiny/src/Tiny/Library.fs"

    let expected =
        String.concat
            "\n"
            [
                "Likely real gaps (1), the most likely first:"
                $"    1. {library}:7 Comparison: `>` -> `>=`: not_equivalent 0.60"
                "       input: input for not_equivalent"
                "Likely equivalent (1), the least sure first:"
                $"    2. {library}:6 Comparison: `<` -> `<=`: equivalent 0.70"
                "       input: input for equivalent"
            ]

    Assert.Contains(expected, o.Out.Replace("\r\n", "\n"))
    // The provider's binary-float cost, rounded for display.
    Assert.Contains("Ranked 2 of 2; 0 not ranked; $0.0464 spent in 2 calls, as the provider reported.", o.Out)
    Assert.Contains("Advice only: no report was changed.", o.Out)

// ---------------------------------------------------------------- 4 at a time, the caps and the ceilings

[<Fact>]
let ``calls run 4 at a time, never more`` () =
    let running = ref 0
    let most = ref 0
    use four = new ManualResetEventSlim false

    let reply (arguments: string list) (_: string) =
        let now = Interlocked.Increment running
        lock most (fun () -> most.Value <- max most.Value now)

        // Each call waits for 4 to be running at once (for 10 seconds at most), so the 4 show on a slow machine too,
        // where a call can end before the 4th has started (Windows CI, 2026-12-26: 3).
        if now >= 4 then
            four.Set()

        four.Wait(TimeSpan.FromSeconds 10.0) |> ignore
        Thread.Sleep 40
        Interlocked.Decrement running |> ignore
        Ok(replyWith "not_equivalent" 0.9 0.01m arguments)

    let o = instar { scene with Reply = reply } csharp
    Assert.Equal(ExitCode.Success, o.Code)
    Assert.Equal(22, o.Seen.Length)
    Assert.Equal(4, most.Value)
    Assert.Contains("Ranked 21 of 21", o.Out)

[<Fact>]
let ``the calls' ceilings and costs together never pass the cost cap, and the rest are listed over it`` () =
    let cap = 0.6m
    let held = ref 0m
    let spent = ref 0m
    let ceilings = Collections.Concurrent.ConcurrentBag<decimal>()

    let reply (arguments: string list) (_: string) =
        let ceiling = ceilingOf arguments
        ceilings.Add ceiling

        lock held (fun () ->
            held.Value <- held.Value + ceiling
            Assert.True(held.Value + spent.Value <= cap, $"{held.Value} held and {spent.Value} spent"))

        Thread.Sleep 20
        let cost = min ceiling 0.2m

        lock held (fun () ->
            held.Value <- held.Value - ceiling
            spent.Value <- spent.Value + cost)

        Ok(replyWith "not_equivalent" 0.9 cost arguments)

    ranked { scene with Reply = reply } (csharp @ [ "--max-cost-usd"; "0.6" ]) (fun o folder ->
        Assert.Equal(ExitCode.Success, o.Code)
        Assert.True(ceilings |> Seq.forall (fun c -> c <= 0.5m && c >= Rank.minimumCeilingUsd))
        // The first call gets $0.50, the second what is left of the cap: the smaller of the two.
        Assert.Contains(0.5m, ceilings)
        Assert.Contains(0.1m, ceilings)

        let r = rankingJson folder
        Assert.True(r.GetProperty("costUsd").GetDecimal() <= cap)
        Assert.Equal("over the cost cap of $0.60 (ai.maxCostUsd or --max-cost-usd)", text r "stopped")
        let notRanked = items r "notRanked"
        Assert.NotEmpty notRanked

        Assert.All(
            notRanked,
            (fun e -> Assert.Equal("over the cost cap of $0.60 (ai.maxCostUsd or --max-cost-usd)", text e "reason"))
        )

        Assert.Equal(21, (items r "order").Length + notRanked.Length))

[<Fact>]
let ``a call killed at its time limit counts its ceiling as spent, and its survivor is not ranked`` () =
    let reply (arguments: string list) (input: string) =
        if lineOf input = 6 then
            Ok
                { finished "" with
                    TimedOut = true
                    ExitCode = -1
                }
        else
            Ok(replyWith "not_equivalent" 0.9 0.01m arguments)

    ranked { scene with Reply = reply } [ "rank"; tinyReport; "--consent" ] (fun o folder ->
        Assert.Equal(ExitCode.CannotRun, o.Code)
        let r = rankingJson folder
        Assert.Equal(0.5m, r.GetProperty("unreportedUpToUsd").GetDecimal())
        let notRanked = items r "notRanked" |> List.exactlyOne
        Assert.StartsWith("the call failed: ", text notRanked "reason")
        Assert.Contains("up to $0.50 more that calls killed while they ran may have spent", o.Out))

[<Fact>]
let ``three failures in a row stop new calls: those running end, the rest are listed as not asked, and rank exits 4``
    ()
    =
    ranked
        { scene with
            Reply = fun arguments _ -> Ok(failing arguments)
        }
        csharp
        (fun o folder ->
            Assert.Equal(ExitCode.CannotRun, o.Code)
            Assert.Contains("some calls gave no verdict", o.Err)
            let r = rankingJson folder
            // 4 start at once, and one more after each of the first two failures; each is tried 3 times (D3).
            Assert.Equal(6, r.GetProperty("calls").GetInt32())
            Assert.Equal(1 + 6 * 3, o.Seen.Length)
            Assert.Equal("the ranking stopped after 3 calls failed in a row", text r "stopped")
            let reasons = items r "notRanked" |> List.map (fun e -> text e "reason")
            Assert.Equal(21, reasons.Length)

            Assert.Equal(
                6,
                reasons
                |> List.filter (fun t -> t.StartsWith "the call failed: ")
                |> List.length
            )

            Assert.Equal(
                15,
                reasons
                |> List.filter ((=) "not asked: the ranking stopped after 3 calls failed in a row")
                |> List.length
            ))

[<Fact>]
let ``one failed call lists its survivor as not ranked with the error, ranks the rest, and rank exits 4`` () =
    let reply (arguments: string list) (input: string) =
        if lineOf input = 6 then
            Ok(failing arguments)
        else
            Ok(replyWith "equivalent" 0.8 0.01m arguments)

    ranked { scene with Reply = reply } [ "rank"; tinyReport; "--consent" ] (fun o folder ->
        Assert.Equal(ExitCode.CannotRun, o.Code)
        let r = rankingJson folder
        Assert.Equal(1, r.GetProperty("ranked").GetInt32())
        let failed = items r "notRanked" |> List.exactlyOne
        Assert.Equal(6, failed.GetProperty("location").GetProperty("start").GetProperty("line").GetInt32())
        Assert.Contains("no login", text failed "reason")
        Assert.Equal("prompts/0001.txt", text failed "prompt")
        // What the CLI wrote for it is kept beside the prompts.
        Assert.Equal("outputs/0001.jsonl", text failed "output")
        Assert.Contains("\"result\":\"no login\"", File.ReadAllText(Path.Combine(folder, "outputs", "0001.jsonl")))
        Assert.Contains("Not ranked (1):", o.Out))

[<Fact>]
let ``an answer from a model other than the one asked for is refused, and what the CLI wrote is kept`` () =
    // The CLI's own small model writing more than the one asked for doesn't matter: the answer's message decides.
    let reply (arguments: string list) (input: string) =
        let model = modelOf arguments

        let usage =
            $"""{{"type":"result","subtype":"success","is_error":false,"result":"","total_cost_usd":0.01,"structured_output":{{"verdict":"equivalent","confidence":0.8,"distinguishing_input":"none","reason":"r"}},"modelUsage":{{"claude-haiku-5-5":{{"inputTokens":3000,"outputTokens":5000,"costUSD":0.001}},"{model}":{{"inputTokens":2,"outputTokens":300,"costUSD":0.009}}}}}}"""

        let answeredBy = if lineOf input = 6 then "claude-opus-5-5" else model
        Ok(finished (streamOf (Some answeredBy) usage))

    ranked { scene with Reply = reply } [ "rank"; tinyReport; "--consent" ] (fun o folder ->
        Assert.Equal(ExitCode.CannotRun, o.Code)
        let r = rankingJson folder
        Assert.Equal(1, r.GetProperty("ranked").GetInt32())
        let refused = items r "notRanked" |> List.exactlyOne
        Assert.Contains("the answer came from claude-opus-5-5, not claude-sonnet-5-5", text refused "reason")
        let kept = File.ReadAllText(Path.Combine(folder, text refused "output"))
        Assert.Contains("\"model\":\"claude-opus-5-5\"", kept)
        // The CLI's line about the session isn't kept.
        Assert.DoesNotContain("\"subtype\":\"init\"", kept)
        // The answer accepted names the model that gave it, not the one that wrote most.
        Assert.Equal("claude-sonnet-5-5", text (items r "order" |> List.exactlyOne) "model"))

[<Fact>]
let ``a failed call's output that can't be saved loses only that, not the ranking`` () =
    withTempDir "instar-ranking-" (fun outputs ->
        // A file where the outputs' folder would go.
        let reply (arguments: string list) (_: string) =
            for folder in Directory.GetDirectories(Path.Combine(outputs, "rank")) do
                File.WriteAllText(Path.Combine(folder, "outputs"), "in the way")

            Ok(failing arguments)

        let o =
            instar { scene with Reply = reply } [ "rank"; tinyReport; "--consent"; "--output"; outputs ]

        Assert.Equal(ExitCode.CannotRun, o.Code)

        let folder =
            Directory.GetDirectories(Path.Combine(outputs, "rank")) |> Array.exactlyOne

        let notRanked = items (rankingJson folder) "notRanked"
        Assert.Equal(2, notRanked.Length)
        Assert.All(notRanked, (fun e -> Assert.Equal(JsonValueKind.Null, e.GetProperty("output").ValueKind))))

[<Fact>]
let ``run --rank keeps the run's exit code when every call fails`` () =
    let o =
        instar
            { scene with
                Reply = fun arguments _ -> Ok(failing arguments)
            }
            [ "run"; "--rank"; "--consent" ]

    Assert.Equal(ExitCode.BelowThreshold, o.Code)
    Assert.Contains("Ranked 0 of 2; 2 not ranked", o.Out)

[<Fact>]
let ``Ctrl+C during the calls cancels them, writes what was ranked, and rank exits 130`` () =
    use stop = new CancellationTokenSource()
    let calls = ref 0

    let reply (arguments: string list) (_: string) =
        if Interlocked.Increment calls = 6 then
            stop.Cancel()
            raise (OperationCanceledException stop.Token)

        Thread.Sleep 20
        Ok(replyWith "not_equivalent" 0.9 0.01m arguments)

    ranked
        { scene with
            Reply = reply
            Interrupt = stop.Token
        }
        csharp
        (fun o folder ->
            Assert.Equal(ExitCode.Interrupted, o.Code)
            let r = rankingJson folder
            let reasons = items r "notRanked" |> List.map (fun e -> text e "reason")
            Assert.Contains("not asked: the ranking was interrupted", reasons)
            // A call cancelled while it ran may have spent its ceiling.
            Assert.True(r.GetProperty("unreportedUpToUsd").GetDecimal() >= 0.5m)
            Assert.Equal(21, (items r "order").Length + reasons.Length)
            Assert.True(File.Exists(Path.Combine(folder, "html", "EdgeCases.Tests.MSTest--EdgeCases.Core.html"))))

// ---------------------------------------------------------------- the caps on the command line

[<Fact>]
let ``--max-calls and --max-cost-usd override instar.json's caps`` () =
    let config = Some """{ "ai": { "maxCalls": 5, "maxCostUsd": 2 } }"""

    let o =
        instar
            { scene with Config = config }
            [
                "rank"
                tinyReport
                "--dry-run"
                "--max-calls"
                "1"
                "--max-cost-usd"
                "0.75"
            ]

    Assert.Equal(ExitCode.Success, o.Code)
    Assert.Contains("Calls:     1, one per survivor (caps: 1 calls and $0.75,", o.Out)
    Assert.Contains("Not sent:  1 over the cap of 1 calls (ai.maxCalls or --max-calls)", o.Out)

    let fromFile =
        instar { scene with Config = config } [ "rank"; tinyReport; "--dry-run" ]

    Assert.Contains("(caps: 5 calls and $2.00,", fromFile.Out)

[<Theory>]
[<InlineData("run --max-calls 3", "--max-calls applies only with --rank")>]
[<InlineData("run --max-cost-usd 1", "--max-cost-usd applies only with --rank")>]
[<InlineData("rank --withdraw-consent --max-calls 2", "--withdraw-consent does nothing else")>]
[<InlineData("rank r.json --max-calls 0", "--max-calls must be from 1 to 100000, not 0")>]
[<InlineData("rank r.json --max-cost-usd 0",
             "--max-cost-usd must be a number of US dollars above 0 and at most 1000, not 0")>]
[<InlineData("run --rank --max-cost-usd 1001",
             "--max-cost-usd must be a number of US dollars above 0 and at most 1000, not 1001")>]
let ``caps out of range, or without --rank, are usage errors, and nothing runs`` (args: string, error: string) =
    let o = instar scene (List.ofArray (args.Split ' '))
    Assert.Equal(ExitCode.UsageError, o.Code)
    Assert.Contains(error, o.Err)
    Assert.DoesNotContain("(the run)", o.Out)
    Assert.Empty o.Seen

[<Fact>]
let ``the plan printed before any call gives the expected cost at the model's rates`` () =
    let o = instar scene [ "rank"; tinyReport; "--dry-run" ]

    Assert.Matches(
        @"Cost:      about \$0\.\d\d expected at claude-sonnet-5-5's API rates \(\$2\.00 and \$10\.00 per million tokens in and out\), an estimate",
        o.Out
    )

    let unknown =
        instar
            { scene with
                Config = Some """{ "ai": { "model": "claude-test-1" } }"""
            }
            [ "rank"; tinyReport; "--dry-run" ]

    Assert.Contains("Cost:      no rates known for claude-test-1, so no estimate: the cost cap bounds it", unknown.Out)

    let capped =
        instar scene ([ "rank"; "--dry-run"; "--max-cost-usd"; "0.01" ] @ strykerReports)

    Assert.Contains("more than the cost cap, which stops the calls at $0.01", capped.Out)

// ---------------------------------------------------------------- the output and criterion 6

let private sha (path: string) =
    Convert.ToHexString(SHA256.HashData(File.ReadAllBytes path))

/// The report a ranking's HTML copy embeds.
let private embedded (html: string) =
    let line = html.Split('\n') |> Array.find (fun l -> l.StartsWith "app.report = ")

    JsonDocument.Parse(line.Substring("app.report = ".Length).TrimEnd(';')).RootElement

/// Each mutant's (file, id) and status, and its description, in a report's JSON.
let private mutants (report: JsonElement) =
    [
        for file in report.GetProperty("files").EnumerateObject() do
            for m in file.Value.GetProperty("mutants").EnumerateArray() ->
                let description =
                    match m.TryGetProperty "description" with
                    | true, d when d.ValueKind = JsonValueKind.String -> Some(d.GetString())
                    | _ -> None

                (file.Name, m.GetProperty("id").GetString()), (m.GetProperty("status").GetString(), description)
    ]
    |> Map.ofList

[<Fact>]
let ``criterion 6: every survivor is in the output, ranked or not with the reason, and no report changes`` () =
    let before = strykerReports |> List.map sha

    ranked scene (csharp @ [ "--max-calls"; "5" ]) (fun o folder ->
        Assert.Equal(ExitCode.Success, o.Code)
        Assert.Equal<string list>(before, strykerReports |> List.map sha)

        let r = rankingJson folder
        Assert.Equal(21, r.GetProperty("survivors").GetInt32())
        Assert.Equal(5, (items r "order").Length)
        Assert.Equal(16, (items r "notRanked").Length)
        Assert.Equal(1, (items r "untested").Length)
        Assert.Equal(7, (items r "reports").Length)

        // Every report has its HTML copy: the same mutants and statuses as the report, with the ranking in each
        // survivor's description.
        let mutable described = 0

        for report in items r "reports" do
            let input =
                strykerReports
                |> List.find (fun p -> p.EndsWith(Path.GetFileName(text report "path")))

            let original = mutants (JsonDocument.Parse(File.ReadAllText input).RootElement)

            let copy =
                mutants (embedded (File.ReadAllText(Path.Combine(folder, text report "html"))))

            Assert.Equal<string list>(
                original |> Map.toList |> List.map (fst >> string),
                copy |> Map.toList |> List.map (fst >> string)
            )

            for KeyValue(key, (status, description)) in copy do
                let originalStatus, originalDescription = original[key]
                Assert.Equal(originalStatus, status)

                match description with
                | Some d when d.StartsWith "Instar's ranking" ->
                    // Survived here, or not reached here and survived in another report.
                    Assert.Contains(status, [ "Survived"; "NoCoverage" ])
                    described <- described + 1
                    // The report's own description follows the ranking's.
                    originalDescription |> Option.iter (fun own -> Assert.EndsWith("\n\n" + own, d))
                | _ -> Assert.Equal(originalDescription, description)

        // Each combined survivor is described in every report that has it.
        Assert.True(described >= 21, $"{described} described")
        Assert.Contains("Advice only: no report was changed.", o.Out))

[<Fact>]
let ``ranking.json records each verdict with its survivor, model, prompt and cost, and the ranking's command and totals``
    ()
    =
    ranked scene [ "rank"; tinyReport; "--consent" ] (fun _ folder ->
        let r = rankingJson folder
        Assert.Equal(1, r.GetProperty("formatVersion").GetInt32())
        let provider = r.GetProperty "provider"
        Assert.Equal("claude", text provider "name")
        Assert.Equal(fakeCommand, text provider "command")
        Assert.Equal("2.1.319 (Claude Code)", text provider "cliVersion")
        Assert.Equal("claude-sonnet-5-5", text provider "model")
        Assert.Equal("medium", text provider "effort")
        Assert.Equal(SystemPrompt.version, r.GetProperty("systemPromptVersion").GetInt32())
        Assert.Equal(RankPrompt.version, r.GetProperty("promptVersion").GetInt32())
        Assert.Equal(2, r.GetProperty("calls").GetInt32())
        Assert.Equal(0.02m, r.GetProperty("costUsd").GetDecimal())
        Assert.Equal(JsonValueKind.Null, r.GetProperty("stopped").ValueKind)

        let first = items r "order" |> List.head
        // Paths as the output gives them: with `/` (D5).
        Assert.Equal(tinyReport.Replace('\\', '/'), text first "report")
        Assert.Equal(shownFull "/work/tiny/src/Tiny/Library.fs", text first "file")
        Assert.Equal("2", text first "mutant")
        Assert.Equal("Comparison", text first "mutator")
        Assert.Equal("<", text first "original")
        Assert.Equal("<=", text first "replacement")
        Assert.Equal("not_equivalent", text first "verdict")
        Assert.Equal(0.9, first.GetProperty("confidence").GetDouble())
        Assert.Equal(0.9, first.GetProperty("gapProbability").GetDouble())
        Assert.Equal("n = lo", text first "distinguishingInput")
        Assert.Equal("r", text first "reason")
        Assert.Equal("claude-sonnet-5-5", text first "model")
        Assert.False(first.GetProperty("cached").GetBoolean())
        Assert.Equal("prompts/0001.txt", text first "prompt")
        Assert.True(File.Exists(Path.Combine(folder, text first "prompt")))
        Assert.Equal(1, first.GetProperty("attempts").GetInt32())

        let model = items first "models" |> List.exactlyOne
        Assert.Equal(900L, model.GetProperty("inputTokens").GetInt64())
        Assert.Equal(120L, model.GetProperty("outputTokens").GetInt64()))

[<Fact>]
let ``ranking.json gives the combined mutants by status: the seven C# reports' 267, as T2 combined them`` () =
    ranked scene csharp (fun o folder ->
        Assert.Equal(0, o.Code)
        // No name twice in an object: readers differ on which one they take.
        let r =
            JsonDocument
                .Parse(
                    File.ReadAllText(Path.Combine(folder, "ranking.json")),
                    JsonDocumentOptions(AllowDuplicateProperties = false)
                )
                .RootElement

        Assert.Equal(267, r.GetProperty("mutants").GetInt32())

        let statuses =
            r.GetProperty("statuses").EnumerateObject()
            |> Seq.map (fun p -> p.Name, p.Value.GetInt32())
            |> List.ofSeq

        // Every status, in the schema's order, 0 included.
        Assert.Equal<string list>(
            [
                "Killed"
                "Survived"
                "NoCoverage"
                "CompileError"
                "RuntimeError"
                "Timeout"
                "Ignored"
                "Pending"
            ],
            statuses |> List.map fst
        )

        let count name =
            statuses |> List.find (fst >> (=) name) |> snd

        Assert.Equal(267, statuses |> List.sumBy snd)
        Assert.Equal(211, count "Killed" + count "Timeout" + count "RuntimeError")
        Assert.Equal(21, count "Survived")
        Assert.Equal(1, count "NoCoverage")
        Assert.Equal(13, count "CompileError")
        Assert.Equal(21, count "Ignored")
        Assert.Equal(0, count "Pending")
        // The survivors ranked are the Survived, and the untested the NoCoverage.
        Assert.Equal(21, r.GetProperty("survivors").GetInt32())
        Assert.Equal(21, r.GetProperty("ranked").GetInt32())
        Assert.Empty(items r "notRanked")
        Assert.Equal(1, (items r "untested").Length))

[<Fact>]
let ``the benchmark's internal option shows in the plan and in ranking.json, and only when it's on`` () =
    for on in [ true; false ] do
        ranked { scene with Benchmark = on } csharp (fun o folder ->
            Assert.Equal(0, o.Code)
            Assert.Equal(on, o.Out.Contains "Benchmark: comments stripped and PoC 4's leak check run")
            Assert.Equal(on, (rankingJson folder).GetProperty("benchmark").GetBoolean())
            Assert.Equal(21, (rankingJson folder).GetProperty("ranked").GetInt32()))

[<Fact>]
let ``the HTML copy's descriptions escape the model's text for the page`` () =
    let reply (arguments: string list) (_: string) =
        Ok(replyWith "equivalent" 0.75 0.01m arguments)

    ranked { scene with Reply = reply } [ "rank"; tinyReport; "--consent" ] (fun _ folder ->
        let html = File.ReadAllText(Path.Combine(folder, "html", "tiny-report.html"))
        Assert.DoesNotContain("because <&>", html)
        let copy = mutants (embedded html)
        let _, description = copy[("src/Tiny/Library.fs", "2")]

        Assert.Equal(
            Some
                "Instar's ranking, advice only: #1 of 2, likely equivalent: equivalent at 0.75 confidence (a gap's probability 0.25), by claude-sonnet-5-5.\nDistinguishing input: input for equivalent\nReason: because <&>",
            description
        ))

[<Fact>]
let ``a dry run writes no ranking.json and no HTML copies`` () =
    ranked scene [ "rank"; tinyReport; "--dry-run" ] (fun _ folder ->
        Assert.False(File.Exists(Path.Combine(folder, "ranking.json")))
        Assert.False(Directory.Exists(Path.Combine(folder, "html"))))

[<Fact>]
let ``with every survivor excluded nothing is started, and ranking.json still lists each with its reason`` () =
    let config = Some """{ "ai": { "exclude": [ "/work/tiny/src/**" ] } }"""

    ranked { scene with Config = config } [ "rank"; tinyReport; "--consent" ] (fun o folder ->
        Assert.Empty o.Seen
        Assert.Equal(ExitCode.Success, o.Code)

        let reasons =
            items (rankingJson folder) "notRanked" |> List.map (fun e -> text e "reason")

        Assert.Equal<string list>([ "its file is in ai.exclude"; "its file is in ai.exclude" ], reasons)
        Assert.Contains("Not ranked (2):", o.Out))
