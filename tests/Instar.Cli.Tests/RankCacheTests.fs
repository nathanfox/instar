/// The ranking's cache (M4 T6, decision D6): a hit for the same question, a miss after any change to the survivor's
/// file, the tests, the prompts' versions, the model or the effort; `--no-cache`; a cached ranking makes no call and
/// asks no consent; failed calls aren't kept; lines cut short are passed over; two writers lose no line. Rankings share
/// a cache by sharing `--output`, through `CommandLine.runWith` on a machine that records every call.
module Instar.Cli.Tests.RankCacheTests

open System
open System.Diagnostics
open System.Globalization
open System.IO
open System.Text.Json
open System.Text.Json.Nodes
open System.Threading
open System.Threading.Tasks
open Xunit
open Instar.Ai
open Instar.Ai.Provider
open Instar.Cli
open Instar.Cli.Tests.RankTests

/// The CLI's stream for a verdict from the model asked for.
let private replyWith (verdict: string) (confidence: float) (arguments: string list) =
    let model = modelOf arguments
    let conf = confidence.ToString(CultureInfo.InvariantCulture)

    finished (
        streamOf (Some model)
        <| """{"type":"result","subtype":"success","is_error":false,"result":"","total_cost_usd":0.0125,"""
           + $""""structured_output":{{"verdict":"{verdict}","confidence":{conf},"distinguishing_input":"clamp 5 3 5","reason":"the bound <&>"}},"""
           + $""""modelUsage":{{"{model}":{{"inputTokens":900,"outputTokens":120,"cacheReadInputTokens":7,"cacheCreationInputTokens":2000,"costUSD":0.0125}}}}}}"""
    )

let private answering (confidence: float) =
    { scene with
        Reply = fun arguments _ -> Ok(replyWith "not_equivalent" confidence arguments)
    }

/// The calls made to the provider, `--version` left out.
let private calls (o: Outcome) =
    o.Seen |> List.filter (fun s -> s.Arguments <> [ "--version" ])

/// Runs `args` with `--output outputs`: rankings with the same `outputs` share its cache.
let private rankIn (outputs: string) (scene: Scene) (args: string list) =
    instar scene (args @ [ "--output"; outputs ])

let private cacheFile (outputs: string) =
    Path.Combine(outputs, "cache", "rank.jsonl")

/// The newest ranking's folder.
let private latest (outputs: string) =
    // In the same second, `<time>`, then `<time>-2` and on.
    let suffix (d: string) =
        match (Path.GetFileName d).Split '-' with
        | [| _; _; n |] -> int n
        | _ -> 1

    Directory.GetDirectories(Path.Combine(outputs, "rank")) |> Array.maxBy suffix

let private rankingJson (folder: string) =
    JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "ranking.json"))).RootElement

let private items (e: JsonElement) (name: string) =
    e.GetProperty(name).EnumerateArray() |> List.ofSeq

let private text (e: JsonElement) (name: string) = e.GetProperty(name).GetString()

let private consented = [ "rank"; tinyReport; "--consent" ]

/// The tiny report with its JSON changed, written into `dir`.
let private reportWith (dir: string) (name: string) (change: JsonNode -> unit) =
    let root = JsonNode.Parse(File.ReadAllText tinyReport)
    change root
    let path = Path.Combine(dir, name)
    File.WriteAllText(path, root.ToJsonString())
    path

// ---------------------------------------------------------------- a hit: no call, no consent

[<Fact>]
let ``a second ranking of the same reports makes no call, starts nothing and asks no consent`` () =
    withTempDir "instar-cache-" (fun outputs ->
        let first = rankIn outputs (answering 0.9) consented
        Assert.Equal(ExitCode.Success, first.Code)
        Assert.Equal(2, (calls first).Length)

        // No terminal and no --consent; then a terminal with no consent kept; then no command on PATH at all.
        for scene in
            [
                scene
                { scene with Terminal = true }
                { scene with
                    Found = Error "claude isn't on PATH"
                }
            ] do
            let o = rankIn outputs scene [ "rank"; tinyReport ]
            Assert.Equal(ExitCode.Success, o.Code)
            // Nothing of the provider was started, not even `--version`, and nothing was asked.
            Assert.Empty o.Seen
            Assert.Equal(0, o.Asked)
            Assert.Contains("Cached:    2 verdicts from ", o.Out)
            Assert.Contains("Calls:     0, one per survivor", o.Out)
            Assert.Contains("Cost:      nothing to pay for: no call is made", o.Out)
            Assert.Contains("Nothing to send.", o.Out)
            Assert.DoesNotContain("[y/N]", o.Out)
            Assert.Contains("not_equivalent 0.90 (cached)", o.Out)
            Assert.Contains("Ranked 2 of 2 (2 from the cache); 0 not ranked; $0.00 spent in 0 calls", o.Out)

            let r = rankingJson (latest outputs)
            Assert.Equal(2, r.GetProperty("fromCache").GetInt32())
            Assert.Equal(0, r.GetProperty("calls").GetInt32())
            Assert.Equal(0m, r.GetProperty("costUsd").GetDecimal())
            Assert.True(r.GetProperty("cache").GetProperty("read").GetBoolean())
            Assert.All(items r "order", (fun e -> Assert.True(e.GetProperty("cached").GetBoolean()))))

[<Fact>]
let ``a cached verdict is the answer as it was given, with when and from which CLI it was kept`` () =
    withTempDir "instar-cache-" (fun outputs ->
        rankIn outputs (answering 0.85) consented |> ignore
        let asked = rankingJson (latest outputs)
        let o = rankIn outputs scene [ "rank"; tinyReport ]
        Assert.Empty o.Seen
        let cached = rankingJson (latest outputs)

        for a, c in List.zip (items asked "order") (items cached "order") do
            for field in
                [
                    "file"
                    "mutant"
                    "verdict"
                    "distinguishingInput"
                    "reason"
                    "model"
                    "prompt"
                ] do
                Assert.Equal(text a field, text c field)

            for field in [ "confidence"; "costUsd"; "attempts" ] do
                Assert.Equal(a.GetProperty(field).GetDecimal(), c.GetProperty(field).GetDecimal())

            Assert.Equal(a.GetProperty("models").GetRawText(), c.GetProperty("models").GetRawText())
            Assert.False(a.GetProperty("cached").GetBoolean())
            Assert.Equal(JsonValueKind.Null, a.GetProperty("cache").ValueKind)
            Assert.True(c.GetProperty("cached").GetBoolean())
            let kept = c.GetProperty "cache"

            Assert.Equal(
                DateTime(2026, 12, 22, 10, 0, 0).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ"),
                text kept "kept"
            )

            Assert.Equal("2.1.319 (Claude Code)", text kept "cliVersion")

        // The HTML copy says it is cached, and since when.
        let html =
            Directory.GetFiles(Path.Combine(latest outputs, "html"))
            |> Array.exactlyOne
            |> File.ReadAllText

        Assert.Contains("by claude-sonnet-5-5 (cached, asked 2026-12-22)", html))

// ---------------------------------------------------------------- misses

[<Fact>]
let ``a change to the survivor's file asks again`` () =
    withTempDir "instar-cache-" (fun outputs ->
        withTempDir "instar-cache-reports-" (fun reports ->
            let changed =
                reportWith reports "changed.json" (fun root ->
                    let file = root["files"]["src/Tiny/Library.fs"]
                    file["source"] <- JsonValue.Create(file["source"].GetValue<string>() + "// a comment\n"))

            rankIn outputs (answering 0.9) consented |> ignore
            let o = rankIn outputs (answering 0.9) [ "rank"; changed; "--consent" ]
            Assert.Equal(2, (calls o).Length)
            // Then the changed file's answers are kept too.
            let again = rankIn outputs scene [ "rank"; changed ]
            Assert.Empty again.Seen
            Assert.Equal(ExitCode.Success, again.Code)))

/// A project root holding the tiny solution's test project, for the F# excerpts, with its tests' source given.
let private withTests (root: string) (source: string) =
    let project = Path.Combine(root, "tests", "Tiny.Tests")
    Directory.CreateDirectory project |> ignore

    File.WriteAllText(
        Path.Combine(project, "Tiny.Tests.fsproj"),
        """<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><Compile Include="Tests.fs" /></ItemGroup></Project>"""
    )

    File.WriteAllText(Path.Combine(project, "Tests.fs"), source)

let private tinyTests (keeps: string) =
    String.concat
        "\n"
        [
            "module Tiny.LibraryTests"
            ""
            "open Xunit"
            "open Tiny.Library"
            ""
            "[<Fact>]"
            $"let ``clamp keeps a value within the bounds`` () = Assert.Equal({keeps})"
            ""
            "[<Fact>]"
            "let ``clamp raises a value below the bounds`` () = Assert.Equal(0, clamp 0 10 -3)"
            ""
        ]

[<Fact>]
let ``a change to the tests excerpted, or to the covering tests' names, asks again`` () =
    withTempDir "instar-cache-" (fun outputs ->
        withTempDir "instar-cache-root-" (fun root ->
            withTests root (tinyTests "5, clamp 0 10 5")

            let report =
                reportWith root "report.json" (fun r -> r["projectRoot"] <- JsonValue.Create root)

            let first = rankIn outputs (answering 0.9) [ "rank"; report; "--consent" ]
            Assert.Equal(2, (calls first).Length)
            // The excerpt is in the prompt.
            Assert.Contains("Assert.Equal(5, clamp 0 10 5)", (calls first).Head.Input)
            Assert.Empty (rankIn outputs scene [ "rank"; report ]).Seen

            // A test's source changes.
            withTests root (tinyTests "10, clamp 0 10 10")
            let o = rankIn outputs (answering 0.9) [ "rank"; report; "--consent" ]
            Assert.Equal(2, (calls o).Length)

            // A covering test is renamed in the report: both survivors are covered by it.
            let renamed =
                reportWith root "renamed.json" (fun r ->
                    r["projectRoot"] <- JsonValue.Create root

                    let project = r["testFiles"].["tests/Tiny.Tests/Tiny.Tests.fsproj"]
                    let test = project["tests"].[1]
                    test["name"] <- JsonValue.Create "Tiny.LibraryTests.clamp keeps a value in range")

            let o = rankIn outputs (answering 0.9) [ "rank"; renamed; "--consent" ]
            Assert.Equal(2, (calls o).Length)))

[<Theory>]
[<InlineData("""{ "ai": { "model": "claude-opus-5-5" } }""")>]
[<InlineData("""{ "ai": { "effort": "high" } }""")>]
[<InlineData("""{ "ai": { "command": "other-claude" } }""")>]
let ``another model, effort or command asks again, and then is cached on its own`` (config: string) =
    withTempDir "instar-cache-" (fun outputs ->
        rankIn outputs (answering 0.9) consented |> ignore

        let configured =
            { answering 0.9 with
                Config = Some config
            }

        let o = rankIn outputs configured consented
        Assert.Equal(2, (calls o).Length)
        Assert.Empty (rankIn outputs { configured with Reply = scene.Reply } [ "rank"; tinyReport ]).Seen
        // The first settings' verdicts are still there.
        Assert.Empty (rankIn outputs scene [ "rank"; tinyReport ]).Seen)

let private context: RankCache.Context =
    {
        Provider = "claude"
        Command = "claude"
        Model = "claude-sonnet-5-5"
        Effort = "medium"
        Schema = Verdict.schema
        SystemPromptVersion = SystemPrompt.version
        PromptVersion = RankPrompt.version
    }

let private anAnswer (confidence: float) : Answer =
    {
        Judgment =
            {
                Verdict = Verdict.NotEquivalent
                Confidence = confidence
                DistinguishingInput = "clamp 5 3 5\nand \"more\""
                Reason = "r"
            }
        AnsweredBy = "claude-sonnet-5-5"
        Models =
            [
                {
                    Model = "claude-sonnet-5-5"
                    InputTokens = 2L
                    OutputTokens = 300L
                    CacheReadInputTokens = 755L
                    CacheCreationInputTokens = 3716L
                    CostUsd = 0.0231948m
                }
            ]
        CostUsd = 0.0231948m
        Attempts = 1
        Duration = TimeSpan.FromMilliseconds 6200.0
    }

let private now () = DateTime(2026, 12, 23, 9, 30, 0)

[<Fact>]
let ``the key changes with every part of the question, and only with them`` () =
    let k = RankCache.key context "system" "prompt"
    Assert.Equal(64, k.Length)
    Assert.Equal(k, RankCache.key context "system" "prompt")

    let others =
        [
            RankCache.key context "system!" "prompt"
            RankCache.key context "system" "prompt!"
            RankCache.key { context with Provider = "other" } "system" "prompt"
            RankCache.key { context with Command = "/opt/claude" } "system" "prompt"
            RankCache.key
                { context with
                    Model = "claude-opus-5-5"
                }
                "system"
                "prompt"
            RankCache.key { context with Effort = "high" } "system" "prompt"
            RankCache.key { context with Schema = "{}" } "system" "prompt"
            RankCache.key
                { context with
                    SystemPromptVersion = context.SystemPromptVersion + 1
                }
                "system"
                "prompt"
            RankCache.key
                { context with
                    PromptVersion = context.PromptVersion + 1
                }
                "system"
                "prompt"
            // Parts don't run into each other.
            RankCache.key context "systemp" "rompt"
        ]

    Assert.Equal(others.Length, (k :: others |> List.distinct).Length - 1)

[<Fact>]
let ``a new prompt version or system prompt version misses what the old one kept`` () =
    withTempDir "instar-cache-" (fun outputs ->
        let cache = RankCache.at outputs context true now
        Assert.Equal(Ok(), cache.Keep "2.1.319 (Claude Code)" "system" "prompt" (anAnswer 0.7))

        let reopened (c: RankCache.Context) =
            (RankCache.at outputs c true now).Find "system" "prompt"

        Assert.True((reopened context).IsSome)

        Assert.True(
            (reopened
                { context with
                    PromptVersion = context.PromptVersion + 1
                })
                .IsNone
        )

        Assert.True(
            (reopened
                { context with
                    SystemPromptVersion = context.SystemPromptVersion + 1
                })
                .IsNone
        ))

[<Fact>]
let ``a kept line reads back as the answer given, on one line`` () =
    let a = anAnswer 0.7

    let kept: RankCache.Kept =
        {
            On = now().ToUniversalTime()
            CliVersion = "2.1.319 (Claude Code)"
        }

    let line = RankCache.line (RankCache.key context "s" "p") context kept a
    Assert.DoesNotContain("\n", line)

    match RankCache.parseLine line with
    | Some(k, c) ->
        Assert.Equal(RankCache.key context "s" "p", k)
        Assert.Equal(a, c.Answer)
        Assert.Equal(kept, c.Kept)
    | None -> failwith "the line didn't read back"

[<Theory>]
[<InlineData("")>]
[<InlineData("{\"version\":1,\"key\":\"ab")>]
[<InlineData("not json")>]
[<InlineData("[]")>]
let ``a line that isn't a whole entry of this format reads as nothing`` (line: string) =
    Assert.True((RankCache.parseLine line).IsNone)

[<Fact>]
let ``lines of another format, or with an answer outside the schema, read as nothing`` () =
    let kept: RankCache.Kept =
        {
            On = now().ToUniversalTime()
            CliVersion = "v"
        }

    let line =
        RankCache.line (RankCache.key context "s" "p") context kept (anAnswer 0.7)

    Assert.True((RankCache.parseLine line).IsSome)
    Assert.True((RankCache.parseLine (line.Replace("\"version\":1", "\"version\":2"))).IsNone)
    Assert.True((RankCache.parseLine (line.Replace("\"confidence\":0.7", "\"confidence\":1.7"))).IsNone)
    Assert.True((RankCache.parseLine (line.Replace("\"key\":\"", "\"key\":\"x"))).IsNone)

// ---------------------------------------------------------------- --no-cache, the dry run

[<Fact>]
let ``--no-cache asks again, and its answers replace those kept`` () =
    withTempDir "instar-cache-" (fun outputs ->
        rankIn outputs (answering 0.6) consented |> ignore
        let o = rankIn outputs (answering 0.95) (consented @ [ "--no-cache" ])
        Assert.Equal(2, (calls o).Length)

        Assert.Contains(
            "Cache:     not read (--no-cache): every survivor is asked, and the answers are kept in place of those before",
            o.Out
        )

        Assert.False((rankingJson (latest outputs)).GetProperty("cache").GetProperty("read").GetBoolean())
        // Both answers are in the file; the last for a key wins.
        Assert.Equal(4, File.ReadAllLines(cacheFile outputs).Length)
        let cached = rankIn outputs scene [ "rank"; tinyReport ]
        Assert.Empty cached.Seen
        Assert.Contains("not_equivalent 0.95 (cached)", cached.Out)
        Assert.DoesNotContain("0.60", cached.Out))

[<Fact>]
let ``the dry run reads the cache and never writes it; with --no-cache it plans every call`` () =
    withTempDir "instar-cache-" (fun outputs ->
        let dry = rankIn outputs scene [ "rank"; tinyReport; "--dry-run" ]
        Assert.Contains("Calls:     2,", dry.Out)
        Assert.False(File.Exists(cacheFile outputs))
        Assert.False(Directory.Exists(Path.Combine(outputs, "cache")))

        rankIn outputs (answering 0.9) consented |> ignore
        let before = File.ReadAllBytes(cacheFile outputs)

        let dry = rankIn outputs scene [ "rank"; tinyReport; "--dry-run" ]
        Assert.Empty dry.Seen
        Assert.Contains("Cached:    2 verdicts from ", dry.Out)
        Assert.Contains("Calls:     0,", dry.Out)
        Assert.Contains("Dry run: nothing was sent.", dry.Out)

        let noCache = rankIn outputs scene [ "rank"; tinyReport; "--dry-run"; "--no-cache" ]
        Assert.Empty noCache.Seen
        Assert.Contains("Calls:     2,", noCache.Out)
        Assert.DoesNotContain("Cached:", noCache.Out)
        Assert.Equal<byte[]>(before, File.ReadAllBytes(cacheFile outputs)))

[<Theory>]
[<InlineData("run --no-cache", "--no-cache applies only with --rank")>]
[<InlineData("rank --withdraw-consent --no-cache", "--withdraw-consent does nothing else")>]
let ``--no-cache without --rank, or with --withdraw-consent, is a usage error`` (args: string, error: string) =
    let o = instar scene (List.ofArray (args.Split ' '))
    Assert.Equal(ExitCode.UsageError, o.Code)
    Assert.Contains(error, o.Err)
    Assert.Empty o.Seen

[<Fact>]
let ``run --rank uses the cache too, and --no-cache there asks again`` () =
    withTempDir "instar-cache-" (fun outputs ->
        let first = rankIn outputs (answering 0.9) [ "run"; "--rank"; "--consent" ]
        Assert.Equal(2, (calls first).Length)
        let second = rankIn outputs scene [ "run"; "--rank" ]
        Assert.Equal(ExitCode.BelowThreshold, second.Code)
        Assert.Empty second.Seen
        Assert.Contains("Ranked 2 of 2 (2 from the cache)", second.Out)

        let again =
            rankIn outputs (answering 0.9) [ "run"; "--rank"; "--consent"; "--no-cache" ]

        Assert.Equal(2, (calls again).Length))

// ---------------------------------------------------------------- what is kept

[<Fact>]
let ``failed calls and refused answers aren't kept`` () =
    withTempDir "instar-cache-" (fun outputs ->
        let failing =
            { scene with
                Reply =
                    fun _ _ ->
                        Ok
                            { finished (
                                  streamOf
                                      None
                                      """{"type":"result","subtype":"error_during_execution","is_error":true,"result":"no login","total_cost_usd":0}"""
                              ) with
                                ExitCode = 1
                            }
            }

        let o = rankIn outputs failing consented
        Assert.Equal(ExitCode.CannotRun, o.Code)
        Assert.False(File.Exists(cacheFile outputs))

        // An answer from another model than the one asked for.
        let otherModel =
            { scene with
                Reply =
                    fun arguments input ->
                        let answer = replyWith "equivalent" 0.9 arguments

                        Ok
                            { answer with
                                StandardOutput = answer.StandardOutput.Replace(modelOf arguments, "claude-opus-5-5")
                            }
            }

        let o = rankIn outputs otherModel consented
        Assert.Equal(ExitCode.CannotRun, o.Code)
        Assert.Contains("not claude-sonnet-5-5, the model asked for", o.Out)
        Assert.False(File.Exists(cacheFile outputs))

        let o = rankIn outputs (answering 0.9) consented
        Assert.Equal(2, (calls o).Length))

[<Fact>]
let ``under the call cap, the next ranking asks about the rest; without consent it sends nothing`` () =
    withTempDir "instar-cache-" (fun outputs ->
        let capped = consented @ [ "--max-calls"; "1" ]
        let first = rankIn outputs (answering 0.9) capped
        Assert.Equal(1, (calls first).Length)

        // Some cached, some not: the gate stands as before, and nothing is started.
        let refused = rankIn outputs scene [ "rank"; tinyReport; "--max-calls"; "1" ]
        Assert.Equal(ExitCode.CannotRun, refused.Code)
        Assert.Empty refused.Seen
        Assert.Contains("Nothing was sent: there is no terminal to ask on", refused.Out)

        let second = rankIn outputs (answering 0.9) capped
        Assert.Equal(1, (calls second).Length)
        Assert.NotEqual<string>((calls first).Head.Input, (calls second).Head.Input)
        Assert.Contains("Ranked 2 of 2 (1 from the cache); 0 not ranked", second.Out)

        let third = rankIn outputs scene [ "rank"; tinyReport ]
        Assert.Empty third.Seen
        Assert.Contains("Ranked 2 of 2 (2 from the cache)", third.Out))

// ---------------------------------------------------------------- the file

[<Fact>]
let ``a line cut short is passed over and said, and the next line starts on a line of its own`` () =
    withTempDir "instar-cache-" (fun outputs ->
        let cache = RankCache.at outputs context true now
        Assert.Equal(Ok(), cache.Keep "v" "s" "first" (anAnswer 0.1))
        // A write cut short: no line's end.
        File.AppendAllText(cacheFile outputs, """{"version":1,"key":"ab""")

        let reopened = RankCache.at outputs context true now

        Assert.Equal<string list>(
            [ "1 line couldn't be read and was passed over: its survivor is asked again" ],
            reopened.Problems
        )

        Assert.True((reopened.Find "s" "first").IsSome)
        Assert.Equal(Ok(), reopened.Keep "v" "s" "second" (anAnswer 0.2))

        let lines = File.ReadAllLines(cacheFile outputs)
        Assert.Equal(3, lines.Length)
        Assert.Equal("""{"version":1,"key":"ab""", lines[1])

        let again = RankCache.at outputs context true now
        Assert.True((again.Find "s" "first").IsSome)
        Assert.Equal(0.2, (again.Find "s" "second").Value.Answer.Judgment.Confidence)
        Assert.Equal(1, again.Problems.Length))

[<Fact>]
let ``the summary says when lines of the cache were passed over, and their survivors are asked`` () =
    withTempDir "instar-cache-" (fun outputs ->
        rankIn outputs (answering 0.9) consented |> ignore
        let lines = File.ReadAllLines(cacheFile outputs)
        File.WriteAllLines(cacheFile outputs, [ lines[0]; lines[1].Substring(0, 40) ])
        let o = rankIn outputs (answering 0.9) consented
        Assert.Contains("Cached:    1 verdict from ", o.Out)
        Assert.Contains("rank.jsonl: 1 line couldn't be read and was passed over", o.Out)
        Assert.Equal(1, (calls o).Length))

[<Fact>]
let ``a cache that can't be written loses its verdicts, not the ranking, and is tried once`` () =
    withTempDir "instar-cache-" (fun outputs ->
        // A folder where the file would go.
        Directory.CreateDirectory(cacheFile outputs) |> ignore
        let clock = Stopwatch.StartNew()
        let o = rankIn outputs (answering 0.9) consented
        Assert.Equal(ExitCode.Success, o.Code)
        Assert.Contains("Ranked 2 of 2; 0 not ranked", o.Out)

        let warnings =
            o.Out.Split('\n')
            |> Array.filter (fun l -> l.StartsWith "WARNING: a verdict couldn't be kept")

        Assert.Equal(1, warnings.Length)
        Assert.Contains("The ranking goes on without keeping its verdicts", warnings[0])
        // At most one wait for the lock.
        Assert.True(clock.Elapsed < RankCache.lockWait + RankCache.lockWait, $"{clock.Elapsed}"))

[<Fact>]
let ``a cache that can't be read is said, and every survivor is asked`` () =
    if OperatingSystem.IsWindows() then
        Assert.Skip "file modes are POSIX"

    withTempDir "instar-cache-" (fun outputs ->
        rankIn outputs (answering 0.9) consented |> ignore
        File.SetUnixFileMode(cacheFile outputs, UnixFileMode.None)

        try
            // As root, modes don't stop reading.
            if
                (try
                    File.ReadAllText(cacheFile outputs) |> ignore
                    true
                 with :? UnauthorizedAccessException ->
                     false)
            then
                Assert.Skip "running as root"

            let o = rankIn outputs (answering 0.9) consented
            Assert.Contains("rank.jsonl: it couldn't be read", o.Out)
            Assert.Equal(2, (calls o).Length)
        finally
            File.SetUnixFileMode(cacheFile outputs, UnixFileMode.UserRead ||| UnixFileMode.UserWrite))

[<Fact>]
let ``two caches on one file, keeping from many threads at once, lose no line`` () =
    withTempDir "instar-cache-" (fun outputs ->
        // Two openings of the file, as two Instar processes would have.
        let caches =
            [|
                RankCache.at outputs context true now
                RankCache.at outputs context true now
            |]

        let keeping =
            [|
                for t in 0..7 ->
                    Task.Run(fun () ->
                        for i in 0..24 do
                            caches[t % 2].Keep "v" "s" $"prompt {t} {i}" (anAnswer 0.5)
                            |> Result.defaultWith failwith)
            |]

        Task.WaitAll keeping
        let lines = File.ReadAllLines(cacheFile outputs)
        Assert.Equal(200, lines.Length)
        Assert.All(lines, (fun l -> Assert.True((RankCache.parseLine l).IsSome, l)))
        let reopened = RankCache.at outputs context true now
        Assert.Empty reopened.Problems

        for t in 0..7 do
            for i in 0..24 do
                Assert.True((reopened.Find "s" $"prompt {t} {i}").IsSome))

[<Fact>]
let ``a write waits for another process's hold on the file`` () =
    withTempDir "instar-cache-" (fun outputs ->
        let cache = RankCache.at outputs context true now
        Assert.Equal(Ok(), cache.Keep "v" "s" "first" (anAnswer 0.1))
        let held = new ManualResetEventSlim()
        let releasing = new ManualResetEventSlim()

        let holder =
            Task.Run(fun () ->
                use _ =
                    new FileStream(cacheFile outputs, FileMode.Open, FileAccess.ReadWrite, FileShare.None)

                held.Set()
                Thread.Sleep 400
                releasing.Set())

        held.Wait()
        Assert.Equal(Ok(), cache.Keep "v" "s" "second" (anAnswer 0.2))
        // By order, not by the clock: a loaded machine can be late to see the hold (264 ms of its 400 were left on CI).
        Assert.True(releasing.IsSet, "written while the file was held")
        holder.Wait()
        Assert.Equal(2, File.ReadAllLines(cacheFile outputs).Length))
