/// What a ranking gives (M4 decision D5), all in `.instar/rank/<time>/` beside the prompts, never in the input reports:
/// `ranking.json`, the console's order, and for each input report an HTML copy whose survivors show the verdict and
/// reason in the viewer's drawer (the embedded copy's `description`). The order is advice: likely real gaps first, by
/// the probability of a gap (the confidence of a not_equivalent verdict, one minus that of an equivalent one), then
/// likely equivalents, then the survivors not ranked, each with its reason. Nothing is dropped.
module Instar.Cli.RankOutput

open System
open System.Globalization
open System.IO
open System.Text
open System.Text.Encodings.Web
open System.Text.Json
open System.Text.Json.Nodes
open Instar.Ai
open Instar.Ai.Provider
open Instar.Ai.Verdict
open Instar.Report
open Instar.Report.Read
open Instar.Report.Combine
open Instar.Cli.RankPrompt

/// `ranking.json`'s format: changes whenever a field's meaning does.
let formatVersion = 1

/// What became of a survivor.
type Outcome =
    /// A verdict, and when it was kept if it came from the cache (D6).
    | Ranked of Answer * cached: RankCache.Kept option
    /// Why there is none: excluded, over a cap, a failed call...
    | NotRanked of reason: string

type Entry =
    {
        Survivor: Survivor
        /// The prompt it was, or would have been, sent: the exact bytes, relative to the ranking's folder.
        PromptFile: string option
        /// For a call that gave no verdict, what the provider wrote, relative to the ranking's folder.
        OutputFile: string option
        Outcome: Outcome
    }

/// A ranking, for its output.
type Record =
    {
        /// `.instar/rank/<time>/`.
        Folder: string
        /// The prompts were built for the benchmark's evaluation: comments stripped, the leak check run (D4).
        Benchmark: bool
        Started: DateTime
        WorkingDirectory: string
        Provider: string
        /// The command's full path, if found.
        Command: string option
        /// The CLI's report of its version, if it was checked.
        CliVersion: string option
        Model: string
        Effort: string
        MaxCalls: int
        MaxCostUsd: decimal
        PerCallUsd: decimal
        /// Each input report, with its JSON as read.
        Reports: (InputReport * string) list
        /// How many of the combined mutants have each status, every status listed (Combine.counts).
        Statuses: (Model.MutantStatus * int) list
        /// Every survivor, in report order.
        Entries: Entry list
        /// NoCoverage mutants: untested, never sent (D1).
        Untested: (CombinedFile * CombinedMutant) list
        /// The cache's file, and whether it was read (not with `--no-cache`).
        Cache: string * bool
        /// Calls made to the provider (cached verdicts aren't).
        Calls: int
        /// What the calls cost, as the provider reported it.
        CostUsd: decimal
        /// What calls killed while they ran may have spent besides, unreported.
        UnreportedUpToUsd: decimal
        /// Why calls stopped before every survivor was asked about, if they did.
        Stopped: string option
    }

/// The probability that a verdict's survivor is a real gap.
let gapProbability (j: Judgement) =
    match j.Verdict with
    | NotEquivalent -> j.Confidence
    | Equivalent -> 1.0 - j.Confidence

/// The model that answered, as the provider names it.
let answeredBy (a: Answer) =
    if String.IsNullOrEmpty a.AnsweredBy then
        None
    else
        Some a.AnsweredBy

/// Likely gaps by the probability of a gap, then likely equivalents the same way (the surest last), each in report
/// order when equal; then the survivors not ranked, in report order.
let ordered (entries: Entry list) =
    let ranked =
        entries
        |> List.choose (fun e ->
            match e.Outcome with
            | Ranked(a, _) -> Some(e, a)
            | NotRanked _ -> None)

    let byGap verdict =
        ranked
        |> List.filter (fun (_, a) -> a.Judgement.Verdict = verdict)
        |> List.sortBy (fun (_, a) -> -(gapProbability a.Judgement))

    let notRanked =
        entries
        |> List.choose (fun e ->
            match e.Outcome with
            | NotRanked reason -> Some(e, reason)
            | Ranked _ -> None)

    byGap NotEquivalent, byGap Equivalent, notRanked

let private invariant = CultureInfo.InvariantCulture

/// A number to two places.
let f2 (x: float) = x.ToString("F2", invariant)

let usd (amount: decimal) =
    "$" + amount.ToString("0.00####", invariant)

/// A cost as the provider reports it, a binary float's digits and all, rounded for people to read.
let usdShown (amount: decimal) = usd (Math.Round(amount, 4))

let private count (n: int) = n.ToString("N0", invariant)

/// Text on one line, cut to `width` characters.
let private oneLine (width: int) (text: string) =
    let flat =
        String.Join(" ", text.Split([| ' '; '\t'; '\r'; '\n' |], StringSplitOptions.RemoveEmptyEntries))

    if flat.Length > width then
        flat.Substring(0, width - 3) + "..."
    else
        flat

let private originalOf (s: Survivor) =
    original (lines s.File.Source) s.Mutant.Key

/// file:line mutator: `before` -> `after`.
let private place (workingDirectory: string) (s: Survivor) =
    let k = s.Mutant.Key
    let before = originalOf s |> Option.defaultValue "?" |> oneLine 40
    let after = k.Replacement |> Option.defaultValue "?" |> oneLine 40
    $"{shown workingDirectory s.FullPath}:{k.Start.Line} {k.Mutator}: `{before}` -> `{after}`"

/// The output's names for the input reports' HTML copies: `html/<report's name>.html`, numbered when names repeat.
let private htmlNames (reports: InputReport list) =
    reports
    |> List.mapFold
        (fun (taken: Set<string>) r ->
            let stem = Path.GetFileNameWithoutExtension r.Path

            let name =
                Seq.initInfinite (fun i -> if i = 0 then $"{stem}.html" else $"{stem}-{i + 1}.html")
                |> Seq.find (fun n -> not (taken.Contains(n.ToLowerInvariant())))

            (r.Path, "html/" + name), taken.Add(name.ToLowerInvariant()))
        Set.empty
    |> fst
    |> Map.ofList

// ---------------------------------------------------------------- ranking.json

let private writeKey (w: Utf8JsonWriter) (workingDirectory: string) (s: Survivor) =
    let k = s.Mutant.Key

    let position (name: string) (p: Model.Position) =
        w.WriteStartObject name
        w.WriteNumber("line", p.Line)
        w.WriteNumber("column", p.Column)
        w.WriteEndObject()

    w.WriteString("report", s.Report.Path)
    w.WriteString("file", shown workingDirectory s.FullPath)
    w.WriteString("mutant", s.Id)
    w.WriteStartObject "location"
    position "start" k.Start
    position "end" k.End
    w.WriteEndObject()
    w.WriteString("mutator", k.Mutator)

    match originalOf s with
    | Some o -> w.WriteString("original", o)
    | None -> w.WriteNull "original"

    match k.Replacement with
    | Some r -> w.WriteString("replacement", r)
    | None -> w.WriteNull "replacement"

let private optional (w: Utf8JsonWriter) (name: string) (value: string option) =
    match value with
    | Some v -> w.WriteString(name, v)
    | None -> w.WriteNull name

let private money (amount: decimal) = Math.Round(amount, 6)

/// `ranking.json`'s text.
let json (record: Record) =
    let gaps, equivalents, notRanked = ordered record.Entries
    let html = htmlNames (record.Reports |> List.map fst)
    let wd = record.WorkingDirectory

    use stream = new MemoryStream()

    (use w =
        new Utf8JsonWriter(
            stream,
            JsonWriterOptions(Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping)
        )

     w.WriteStartObject()
     w.WriteNumber("formatVersion", formatVersion)
     w.WriteString("started", record.Started.ToString("yyyy-MM-ddTHH:mm:ss", invariant))
     w.WriteStartObject "provider"
     w.WriteString("name", record.Provider)
     optional w "command" record.Command
     optional w "cliVersion" record.CliVersion
     w.WriteString("model", record.Model)
     w.WriteString("effort", record.Effort)
     w.WriteEndObject()
     w.WriteNumber("systemPromptVersion", SystemPrompt.version)
     w.WriteNumber("promptVersion", RankPrompt.version)
     w.WriteBoolean("benchmark", record.Benchmark)
     w.WriteStartObject "caps"
     w.WriteNumber("maxCalls", record.MaxCalls)
     w.WriteNumber("maxCostUsd", record.MaxCostUsd)
     w.WriteNumber("perCallUsd", record.PerCallUsd)
     w.WriteEndObject()
     // The reports' mutants, combined (D8): a reader can check what combining gave, as the nightly check of
     // Stryker.NET's latest release does (bench/stryker-latest.sh).
     w.WriteNumber("mutants", record.Statuses |> List.sumBy snd)
     w.WriteStartObject "statuses"

     for status, n in record.Statuses do
         w.WriteNumber(Model.MutantStatus.name status, n)

     w.WriteEndObject()
     w.WriteNumber("survivors", record.Entries.Length)
     w.WriteNumber("ranked", gaps.Length + equivalents.Length)

     w.WriteNumber(
         "fromCache",
         record.Entries
         |> List.filter (fun e ->
             match e.Outcome with
             | Ranked(_, Some _) -> true
             | _ -> false)
         |> List.length
     )

     w.WriteStartObject "cache"
     w.WriteString("file", shown wd (fst record.Cache))
     w.WriteBoolean("read", snd record.Cache)
     w.WriteEndObject()
     w.WriteNumber("calls", record.Calls)
     w.WriteNumber("costUsd", money record.CostUsd)
     w.WriteNumber("unreportedUpToUsd", money record.UnreportedUpToUsd)
     optional w "stopped" record.Stopped
     w.WriteStartArray "reports"

     for r, _ in record.Reports do
         w.WriteStartObject()
         w.WriteString("path", r.Path)
         w.WriteString("html", html[r.Path])
         w.WriteEndObject()

     w.WriteEndArray()

     // In the order: likely gaps, then likely equivalents.
     w.WriteStartArray "order"

     for i, (e, a) in List.indexed (gaps @ equivalents) do
         let j = a.Judgement

         let cached =
             match e.Outcome with
             | Ranked(_, c) -> c
             | NotRanked _ -> None

         w.WriteStartObject()
         w.WriteNumber("rank", i + 1)
         writeKey w wd e.Survivor
         w.WriteString("verdict", Verdict.name j.Verdict)
         w.WriteNumber("confidence", j.Confidence)
         w.WriteNumber("gapProbability", Math.Round(gapProbability j, 6))
         w.WriteString("distinguishingInput", j.DistinguishingInput)
         w.WriteString("reason", j.Reason)
         optional w "model" (answeredBy a)
         w.WriteStartArray "models"

         for m in a.Models do
             w.WriteStartObject()
             w.WriteString("model", m.Model)
             w.WriteNumber("inputTokens", m.InputTokens)
             w.WriteNumber("outputTokens", m.OutputTokens)
             w.WriteNumber("cacheReadInputTokens", m.CacheReadInputTokens)
             w.WriteNumber("cacheCreationInputTokens", m.CacheCreationInputTokens)
             w.WriteNumber("costUsd", money m.CostUsd)
             w.WriteEndObject()

         w.WriteEndArray()
         w.WriteNumber("systemPromptVersion", SystemPrompt.version)
         w.WriteNumber("promptVersion", RankPrompt.version)
         w.WriteBoolean("cached", cached.IsSome)

         // When and from which CLI a cached verdict was kept: its cost, attempts, time and models are that call's.
         match cached with
         | Some kept ->
             w.WriteStartObject "cache"
             w.WriteString("kept", kept.On.ToString("yyyy-MM-ddTHH:mm:ssZ", invariant))
             w.WriteString("cliVersion", kept.CliVersion)
             w.WriteEndObject()
         | None -> w.WriteNull "cache"

         optional w "prompt" e.PromptFile
         w.WriteNumber("costUsd", money a.CostUsd)
         w.WriteNumber("attempts", a.Attempts)
         w.WriteNumber("durationMs", int64 (Math.Round a.Duration.TotalMilliseconds))
         w.WriteEndObject()

     w.WriteEndArray()
     w.WriteStartArray "notRanked"

     for e, reason in notRanked do
         w.WriteStartObject()
         writeKey w wd e.Survivor
         w.WriteString("reason", reason)
         optional w "prompt" e.PromptFile
         optional w "output" e.OutputFile
         w.WriteEndObject()

     w.WriteEndArray()
     w.WriteStartArray "untested"

     for f, m in record.Untested do
         let report, mutant = List.head m.From

         w.WriteStartObject()
         w.WriteString("report", report.Path)

         w.WriteString(
             "file",
             shown
                 wd
                 (if Path.IsPathRooted f.Path then
                      f.Path
                  else
                      Path.Combine(report.ProjectRoot |> Option.defaultValue wd, f.Path))
         )

         w.WriteString("mutant", mutant.Id)
         w.WriteNumber("line", m.Key.Start.Line)
         w.WriteString("mutator", m.Key.Mutator)
         w.WriteEndObject()

     w.WriteEndArray()
     w.WriteEndObject())

    Encoding.UTF8.GetString(stream.ToArray()) + "\n"

// ---------------------------------------------------------------- the HTML copies

/// A survivor's description in the HTML copies: the ranking's advice, then the report's own description, if any.
let description (rank: int option) (total: int) (e: Entry) (own: string option) =
    let advice =
        match e.Outcome, rank with
        | Ranked(a, cached), Some r ->
            let j = a.Judgement

            let likely =
                match j.Verdict with
                | NotEquivalent -> "likely a real gap"
                | Equivalent -> "likely equivalent"

            let cachedNote =
                match cached with
                | Some kept -> $""" (cached, asked {kept.On.ToLocalTime().ToString("yyyy-MM-dd", invariant)})"""
                | None -> ""

            let by =
                answeredBy a
                |> Option.map (fun m -> $", by {m}")
                |> Option.defaultValue ""
                |> fun by -> by + cachedNote

            $"Instar's ranking, advice only: #{r} of {total}, {likely}: {Verdict.name j.Verdict} at {f2 j.Confidence} confidence (a gap's probability {f2 (gapProbability j)}){by}.\n"
            + $"Distinguishing input: {j.DistinguishingInput}\n"
            + $"Reason: {j.Reason}"
        | NotRanked reason, _ -> $"Instar's ranking: not ranked: {reason}."
        | Ranked _, None -> "Instar's ranking: ranked."

    match own with
    | Some d when d.Trim() <> "" -> advice + "\n\n" + d
    | _ -> advice

let private idText (n: JsonNode) =
    match n with
    | :? JsonValue as v when v.GetValueKind() = JsonValueKind.String -> v.GetValue<string>()
    | n -> n.ToJsonString()

/// An input report's JSON with each survivor's `description` set, for `<script>`: `<`, `>`, `&` and non-ASCII escaped.
let annotated (descriptions: Map<string * string, string>) (text: string) =
    let root = JsonNode.Parse text

    match root["files"] with
    | :? JsonObject as files ->
        for file in files do
            let path = file.Key.Replace('\\', '/')

            match file.Value with
            | :? JsonObject as f ->
                match f["mutants"] with
                | :? JsonArray as mutants ->
                    for m in mutants do
                        match m with
                        | :? JsonObject as o when not (isNull o["id"]) ->
                            match descriptions.TryFind(path, idText o["id"]) with
                            | Some d -> o["description"] <- JsonValue.Create d
                            | None -> ()
                        | _ -> ()
                | _ -> ()
            | _ -> ()
    | _ -> ()

    root.ToJsonString(JsonSerializerOptions(Encoder = JavaScriptEncoder.Default))

/// Each input report's HTML copy: (its path in the folder, the page).
let htmlCopies (record: Record) =
    let gaps, equivalents, _ = ordered record.Entries
    let rankedTotal = gaps.Length + equivalents.Length

    let ranks =
        (gaps @ equivalents)
        |> List.mapi (fun i (e, _) -> (e.Survivor.File.Path, e.Survivor.Mutant.Key), i + 1)
        |> Map.ofList

    // Every report that has a survivor gets its description, under that report's own id for it.
    let byReport =
        record.Entries
        |> List.collect (fun e ->
            let rank = ranks.TryFind(e.Survivor.File.Path, e.Survivor.Mutant.Key)

            e.Survivor.Mutant.From
            |> List.map (fun (r, m) ->
                r.Path, ((e.Survivor.File.Path, m.Id), description rank rankedTotal e m.Description)))
        |> List.groupBy fst
        |> List.map (fun (path, ds) -> path, ds |> List.map snd |> Map.ofList)
        |> Map.ofList

    let names = htmlNames (record.Reports |> List.map fst)

    record.Reports
    |> List.map (fun (r, text) ->
        let descriptions = byReport.TryFind r.Path |> Option.defaultValue Map.empty
        names[r.Path], Html.pageWith $"ranked by Instar: {r.Path}" (annotated descriptions text))

// ---------------------------------------------------------------- the console

/// The order as the console prints it.
let consoleLines (record: Record) =
    let gaps, equivalents, notRanked = ordered record.Entries
    let wd = record.WorkingDirectory

    let verdictLine (i: int) (e: Entry, a: Answer) =
        let j = a.Judgement

        let cached =
            match e.Outcome with
            | Ranked(_, Some _) -> " (cached)"
            | _ -> ""

        [
            $"  {i, 3}. {place wd e.Survivor}: {Verdict.name j.Verdict} {f2 j.Confidence}{cached}"
            $"       input: {oneLine 160 j.DistinguishingInput}"
        ]

    [
        if not gaps.IsEmpty then
            $"Likely real gaps ({count gaps.Length}), the most likely first:"

            for i, g in List.indexed gaps do
                yield! verdictLine (i + 1) g
        if not equivalents.IsEmpty then
            $"Likely equivalent ({count equivalents.Length}), the least sure first:"

            for i, q in List.indexed equivalents do
                yield! verdictLine (gaps.Length + i + 1) q
        if not notRanked.IsEmpty then
            $"Not ranked ({count notRanked.Length}):"

            for e, reason in notRanked do
                $"       {place wd e.Survivor}: {reason}"
        if not record.Untested.IsEmpty then
            $"Untested, without coverage, not sent ({count record.Untested.Length}): listed in ranking.json"
    ]

/// Writes `ranking.json` and the HTML copies into the ranking's folder.
let write (record: Record) =
    let utf8 = UTF8Encoding(false)
    File.WriteAllText(Path.Combine(record.Folder, "ranking.json"), json record, utf8)
    Directory.CreateDirectory(Path.Combine(record.Folder, "html")) |> ignore

    for name, page in htmlCopies record do
        File.WriteAllText(Path.Combine(record.Folder, name), page, utf8)
