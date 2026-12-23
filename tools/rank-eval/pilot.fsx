// M4's pilot (D10): measured usage before the evaluation. 15 survivors, each asked once of Haiku, Sonnet and Opus at
// medium effort, through the product's provider (Instar.Ai's `claude`, with its isolation), on the prompts
// prompts.fsx saved (T5's prompts byte for byte for 90 of the 100 audited survivors, a blank line apart for the rest).
// Calls go one at a time, so each one's time is its own.
//
//   dotnet build src/Instar.Ai
//   dotnet fsi tools/rank-eval/pilot.fsx [--dry-run] [--max-total 4.00] [--per-call 0.50]
//   dotnet fsi tools/rank-eval/pilot.fsx --summarise out/pilot/<time>/calls.jsonl
//
// Run with SDK 11's fsi (Instar.Ai is built on FSharp.Core 11): from a folder whose global.json selects SDK 11.
// Each call's ceiling is --per-call (the product's default, $0.50); no call starts that could take the total spent
// past --max-total. A model whose calls fail 3 times in a row is asked no more. Every call is appended to
// out/pilot/<time>/calls.jsonl as it ends (the answers' reasons included; out/ isn't in git), and the summary goes to
// results/pilot.md (numbers and verdicts only).

#r "../../src/Instar.Ai/bin/Debug/net10.0/Instar.Ai.dll"

open System
open System.Globalization
open System.IO
open System.Text
open System.Text.Json
open System.Text.Json.Nodes
open System.Threading
open Instar.Ai
open Instar.Ai.Provider

let args = fsi.CommandLineArgs |> Array.skip 1

let arg name =
    args
    |> Array.tryFindIndex ((=) name)
    |> Option.map (fun i -> args[i + 1])

let money (s: string) =
    Decimal.Parse(s, CultureInfo.InvariantCulture)

let here = __SOURCE_DIRECTORY__
let invariant = CultureInfo.InvariantCulture

/// The pilot's survivors. Acceptance: 10 of the 100, in proportion to each repository's share (FSharpLint 49 → 4,
/// FSharpx 31 → 3, Argu 17 → 2, FsToolkit 3 → 1), and within each repository evenly spaced by prompt size from its
/// smallest to its largest (one: the median), from results/prompts.tsv: 4.1 to 73.7 KB, the 100's smallest and
/// largest among them. Benchmark: 5 sites, F# and C#, equivalent and not.
let survivors =
    [
        "acceptance", "fsharplint-m2#1040"
        "acceptance", "fsharplint-m2#1756"
        "acceptance", "fsharplint-m6#1768"
        "acceptance", "fsharplint-m6#263"
        "acceptance", "fsharpx-m6#386"
        "acceptance", "fsharpx-m6#1291"
        "acceptance", "fsharpx-m2#707"
        "acceptance", "argu-m6#686"
        "acceptance", "argu-m6#266"
        "acceptance", "fstoolkit-m6#17"
        "fsharp-bench", "EdgeCases#8"
        "fsharp-bench", "EdgeCases#10"
        "fsharp-bench", "EdgeCasesPaket#5"
        "csharp-bench", "EdgeCasesCSharp:src/EdgeCases.Core/Arithmetic.cs:19:11"
        "csharp-bench", "EdgeCasesCSharp:src/EdgeCases.Core/Async.cs:39:28"
    ]

let models = [ "claude-haiku-5-5"; "claude-sonnet-5-5"; "claude-opus-5-5" ]
let effort = "medium"

/// prompts.fsx's file name for an entry.
let safe (id: string) =
    RegularExpressions.Regex.Replace(id, "[^A-Za-z0-9.-]+", "_")

let promptFile (set: string, id: string) =
    Path.Combine(here, "out", "prompts", set, safe id + ".txt")

/// The truth each set is scored by: the audit's for the acceptance set, "for any input" for the benchmarks.
let truths =
    [ "acceptance", "truth"; "fsharp-bench", "truthAnyInput"; "csharp-bench", "truthAnyInput" ]
    |> List.map (fun (set, field) ->
        let entries = JsonNode.Parse(File.ReadAllText(Path.Combine(here, set + ".json"))).AsArray()

        set,
        entries
        |> Seq.map (fun e -> e.["id"].GetValue<string>(), e.[field].GetValue<string>())
        |> Map.ofSeq)
    |> Map.ofList

let separator = "\n\n=====\n\n"

let request (file: string) (ceiling: decimal) =
    let saved = File.ReadAllText file

    match saved.IndexOf separator with
    | -1 -> failwithf "%s has no separator line (=====): not a file prompts.fsx wrote" file
    | i ->
        let rest = saved.Substring(i + separator.Length)

        {
            SystemPrompt = saved.Substring(0, i)
            Prompt = (if rest.EndsWith "\n" then rest.Substring(0, rest.Length - 1) else rest)
            MaxCostUsd = ceiling
        }

let bytes (s: string) = Encoding.UTF8.GetByteCount s

// ------------------------------------------------------------------------------------------------ the summary

let median (xs: float list) =
    match List.sort xs with
    | [] -> nan
    | s when s.Length % 2 = 1 -> s[s.Length / 2]
    | s -> (s[s.Length / 2 - 1] + s[s.Length / 2]) / 2.0

let summarise (callsFile: string) =
    let calls =
        File.ReadAllLines callsFile
        |> Array.filter (fun l -> l.Trim() <> "")
        |> Array.map (fun l -> JsonNode.Parse l)
        |> List.ofArray

    let str (n: JsonNode) (name: string) =
        match n.[name] with
        | null -> ""
        | v -> v.ToJsonString().Trim('"')

    let num (n: JsonNode) (name: string) =
        match n.[name] with
        | null -> 0.0
        | v -> v.GetValue<float>()

    let ok (n: JsonNode) = n.["error"] = null
    // Calls the cap or the failures in a row stopped: never sent, so not in the calls, failures, cost or time.
    let sent (n: JsonNode) = not ((str n "error").StartsWith "not asked")
    let sb = StringBuilder()
    let line (s: string) = sb.AppendLine s |> ignore
    let f0 (x: float) = x.ToString("N0", invariant)
    let f1 (x: float) = x.ToString("0.0", invariant)
    let f4 (x: float) = x.ToString("0.0000", invariant)

    line "# M4's pilot: measured usage"
    line ""
    line $"""From `{Path.GetRelativePath(Path.Combine(here, "..", ".."), callsFile)}` (not in git), written by `pilot.fsx`."""
    line "Tokens are the asked model's: in = input + cache writes + cache reads. The CLI's other models (its own"
    line "Haiku) are counted apart. Costs are as the CLI reports them, at API rates."
    line ""
    line "## Per model"
    line ""
    line "| Model | Calls | Not asked | Verdicts | Failed | Agree with the truth | In, mean (max) | Out, mean (max) | Cost | Cost a call, mean (max) | The CLI's other models | Time, median (max) |"
    line "|---|---|---|---|---|---|---|---|---|---|---|---|"

    for model in models do
        let all = calls |> List.filter (fun c -> str c "model" = model)
        let mine = all |> List.filter sent
        let answered = mine |> List.filter ok
        let agree = answered |> List.filter (fun c -> str c "verdict" = str c "truth") |> List.length
        let inT = answered |> List.map (fun c -> num c "inTokens")
        let outT = answered |> List.map (fun c -> num c "outTokens")
        let cost = mine |> List.sumBy (fun c -> num c "costUsd")
        let costs = mine |> List.map (fun c -> num c "costUsd")
        let other = mine |> List.sumBy (fun c -> num c "otherCostUsd")
        let secs = mine |> List.map (fun c -> num c "seconds")
        let mx xs = if List.isEmpty xs then 0.0 else List.max xs
        let mean xs = if List.isEmpty xs then 0.0 else List.average xs

        line (
            $"| {model} | {mine.Length} | {all.Length - mine.Length} | {answered.Length} | {mine.Length - answered.Length} | {agree} of {answered.Length} "
            + $"| {f0 (mean inT)} ({f0 (mx inT)}) | {f0 (mean outT)} ({f0 (mx outT)}) | ${f4 cost} "
            + $"| ${f4 (mean costs)} (${f4 (mx costs)}) | ${f4 other} | {f1 (median secs)} s ({f1 (mx secs)} s) |"
        )

    let total = calls |> List.sumBy (fun c -> num c "costUsd")
    line ""
    line $"In all: {(calls |> List.filter sent).Length} calls sent, ${f4 total}."
    line ""
    line "## Per call"
    line ""
    line "| Survivor | Set | Prompt bytes | Model | Verdict | Confidence | Truth | In | Out | Cost | Time | Attempts | Error |"
    line "|---|---|---|---|---|---|---|---|---|---|---|---|---|"

    for c in calls do
        let verdict = if ok c then str c "verdict" else "—"
        let confidence = if ok c then (num c "confidence").ToString("0.00", invariant) else "—"

        line (
            $"""| {str c "id"} | {str c "set"} | {f0 (num c "promptBytes")} | {str c "model"} | {verdict} | {confidence} """
            + $"""| {str c "truth"} | {f0 (num c "inTokens")} | {f0 (num c "outTokens")} | ${f4 (num c "costUsd")} """
            + $"""| {f1 (num c "seconds")} s | {str c "attempts"} | {str c "error"} |"""
        )

    // The evaluation's calls and cost again (D10), from a straight line per model through the answered calls' cost and
    // time against their prompt's size, applied to every saved prompt's size (results/prompts.tsv).
    let fit (points: (float * float) list) =
        match points with
        | [] -> nan, nan // no answered call: no line, and the estimate shows NaN
        | _ ->
            let n = float points.Length
            let mx = points |> List.averageBy fst
            let my = points |> List.averageBy snd
            let sxx = points |> List.sumBy (fun (x, _) -> (x - mx) * (x - mx))
            let sxy = points |> List.sumBy (fun (x, y) -> (x - mx) * (y - my))
            let b = if n < 2.0 || sxx = 0.0 then 0.0 else sxy / sxx
            my - b * mx, b

    let sizes =
        File.ReadAllLines(Path.Combine(here, "results", "prompts.tsv"))
        |> Array.skip 1
        |> Array.map (fun l -> l.Split '\t')
        |> Array.map (fun c -> c[0], float c[7])
        |> List.ofArray

    let lines =
        models
        |> List.map (fun model ->
            let answered = calls |> List.filter (fun c -> str c "model" = model && ok c)
            let cost = fit (answered |> List.map (fun c -> num c "promptBytes", num c "costUsd"))
            let time = fit (answered |> List.map (fun c -> num c "promptBytes", num c "seconds"))
            model, (cost, time))
        |> Map.ofList

    let predict model set =
        let (ca, cb), (ta, tb) = lines[model]
        let mine = sizes |> List.filter (fun (s, _) -> s = set) |> List.map snd
        mine.Length, mine |> List.sumBy (fun x -> ca + cb * x), mine |> List.sumBy (fun x -> ta + tb * x)

    line ""
    line "## The evaluation, estimated again"
    line ""
    line "Per model, a straight line through the answered calls' cost and time against prompt size (bytes sent:"
    line "system prompt, prompt and schema), applied to each saved prompt's size."
    line ""
    line "| Model | Cost a call | Time a call |"
    line "|---|---|---|"

    for model in models do
        let (ca, cb), (ta, tb) = lines[model]
        line $"""| {model} | ${f4 ca} + ${(cb * 1000.0).ToString("0.0000", invariant)} a KB | {f1 ta} s + {(tb * 1000.0).ToString("0.00", invariant)} s a KB |"""

    let sets = [ "fsharp-bench"; "csharp-bench"; "acceptance" ]

    let option (name: string) (runs: (string * int) list) (onSets: string list) =
        let parts =
            [
                for set in onSets do
                    for model, k in runs do
                        let n, c, t = predict model set
                        yield set, model, n * k, c * float k, t * float k
            ]

        let calls = parts |> List.sumBy (fun (_, _, n, _, _) -> n)
        let cost = parts |> List.sumBy (fun (_, _, _, c, _) -> c)
        let seconds = parts |> List.sumBy (fun (_, _, _, _, t) -> t)
        line $"""| {name} | {calls} | ${cost.ToString("0.00", invariant)} | {f0 (seconds / 4.0 / 60.0)} min |"""
        parts

    line ""
    line "| D10 option | Calls | Cost | Time, 4 at a time |"
    line "|---|---|---|---|"
    let a = option "A: three sets; Haiku ×3, Sonnet ×3, Opus ×1" [ models[0], 3; models[1], 3; models[2], 1 ] sets
    option "B: three sets; Sonnet ×3" [ (models[1], 3) ] sets |> ignore
    option "C: the F# benchmark only; Haiku ×3, Sonnet ×3, Opus ×1" [ models[0], 3; models[1], 3; models[2], 1 ] [ "fsharp-bench" ] |> ignore
    line ""
    line "Option A by set and model:"
    line ""
    line "| Set | Model | Calls | Cost |"
    line "|---|---|---|---|"

    for set, model, n, c, _ in a do
        line $"""| {set} | {model} | {n} | ${c.ToString("0.00", invariant)} |"""

    let out = Path.Combine(here, "results", "pilot.md")
    File.WriteAllText(out, sb.ToString())
    printfn "%s" (sb.ToString())
    printfn "Written to %s" out

// ------------------------------------------------------------------------------------------------ the calls

match arg "--summarise" with
| Some file ->
    summarise (Path.GetFullPath file)
    exit 0
| None -> ()

let dryRun = Array.contains "--dry-run" args
let maxTotal = arg "--max-total" |> Option.map money |> Option.defaultValue 4.00m
let perCall = arg "--per-call" |> Option.map money |> Option.defaultValue 0.50m

let missing =
    survivors |> List.filter (fun s -> not (File.Exists(promptFile s)))

if not missing.IsEmpty then
    failwithf "no saved prompt for %A: run prompts.fsx first" missing

let providers =
    models
    |> List.map (fun m -> m, Claude.provider { Claude.defaults m with Effort = effort })
    |> Map.ofList

let available =
    match providers[models.Head].Check() with
    | Ok a -> a
    | Error e ->
        eprintfn "%s" e
        exit 4

printfn "CLI: %s (%s)" available.Version available.Command
printfn "Effort: %s; each call's ceiling $%s; no call past $%s in all" effort (perCall.ToString invariant) (maxTotal.ToString invariant)

for s in survivors do
    let r = request (promptFile s) perCall
    printfn "  %-14s %-58s %7d bytes" (fst s) (snd s) (bytes r.SystemPrompt + bytes r.Prompt + bytes Verdict.schema)

printfn "Calls: %d (%d survivors × %d models)" (survivors.Length * models.Length) survivors.Length models.Length

if dryRun then
    let first = request (promptFile survivors.Head) perCall

    let shown (a: string) =
        if a = "" then "\"\"" elif a.Length > 60 then $"<{bytes a} bytes>" else a

    printfn "First call: %s" (providers[models.Head].CommandLine first |> List.map shown |> String.concat " ")
    printfn "Dry run: nothing sent."
    exit 0

let stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", invariant)
let folder = Path.Combine(here, "out", "pilot", stamp)
Directory.CreateDirectory folder |> ignore
let callsFile = Path.Combine(folder, "calls.jsonl")
let mutable spent = 0m
let mutable unreported = 0m
let mutable failuresInARow = Map.empty<string, int>
let mutable n = 0

let failed (model: string) =
    failuresInARow.TryFind model |> Option.defaultValue 0


for s in survivors do
    for model in models do
        n <- n + 1
        let set, id = s
        let r = request (promptFile s) perCall
        let truth = truths[set].[id]

        let skip =
            if spent + unreported + perCall > maxTotal then
                Some $"not asked: ${spent + unreported} spent, and this call's ceiling would pass ${maxTotal}"
            elif failed model >= 3 then
                Some $"not asked: {model} failed 3 times in a row"
            else
                None

        let record =
            match skip with
            | Some why ->
                printfn "%2d. %s on %s: %s" n model id why

                {|
                    id = id
                    set = set
                    model = model
                    effort = effort
                    truth = truth
                    promptBytes = bytes r.SystemPrompt + bytes r.Prompt + bytes Verdict.schema
                    verdict = (null: string)
                    confidence = 0.0
                    distinguishingInput = (null: string)
                    reason = (null: string)
                    answeredBy = (null: string)
                    inTokens = 0L
                    outTokens = 0L
                    cacheRead = 0L
                    cacheWritten = 0L
                    otherCostUsd = 0m
                    models = []
                    costUsd = 0m
                    unreportedUpToUsd = 0m
                    attempts = 0
                    seconds = 0.0
                    error = why
                |}
            | None ->
                let started = Diagnostics.Stopwatch.StartNew()
                let result = providers[model].Judge r CancellationToken.None
                let seconds = started.Elapsed.TotalSeconds

                match result with
                | Ok a ->
                    failuresInARow <- failuresInARow.Add(model, 0)
                    spent <- spent + a.CostUsd
                    let asked, others = a.Models |> List.partition (fun m -> m.Model.StartsWith model)
                    let sum f = asked |> List.sumBy f
                    let j = a.Judgement

                    printfn
                        "%2d. %s on %s: %s %.2f (truth %s), $%s, %.1f s, %d attempt(s)"
                        n
                        model
                        id
                        (Verdict.name j.Verdict)
                        j.Confidence
                        truth
                        (Math.Round(a.CostUsd, 4).ToString invariant)
                        seconds
                        a.Attempts

                    {|
                        id = id
                        set = set
                        model = model
                        effort = effort
                        truth = truth
                        promptBytes = bytes r.SystemPrompt + bytes r.Prompt + bytes Verdict.schema
                        verdict = Verdict.name j.Verdict
                        confidence = j.Confidence
                        distinguishingInput = j.DistinguishingInput
                        reason = j.Reason
                        answeredBy = a.AnsweredBy
                        inTokens =
                            sum (fun m -> m.InputTokens + m.CacheCreationInputTokens + m.CacheReadInputTokens)
                        outTokens = sum (fun m -> m.OutputTokens)
                        cacheRead = sum (fun m -> m.CacheReadInputTokens)
                        cacheWritten = sum (fun m -> m.CacheCreationInputTokens)
                        otherCostUsd = others |> List.sumBy (fun m -> m.CostUsd)
                        models =
                            a.Models
                            |> List.map (fun m ->
                                {|
                                    model = m.Model
                                    inputTokens = m.InputTokens
                                    outputTokens = m.OutputTokens
                                    cacheReadInputTokens = m.CacheReadInputTokens
                                    cacheCreationInputTokens = m.CacheCreationInputTokens
                                    costUsd = m.CostUsd
                                |})
                        costUsd = a.CostUsd
                        unreportedUpToUsd = 0m
                        attempts = a.Attempts
                        seconds = seconds
                        error = (null: string)
                    |}
                | Error e ->
                    failuresInARow <- failuresInARow.Add(model, failed model + 1)
                    spent <- spent + e.CostUsd
                    unreported <- unreported + e.UnreportedUpToUsd
                    let message = JudgeError.message e
                    printfn "%2d. %s on %s: no verdict (%A): %s, %.1f s" n model id e.Kind message seconds

                    e.Output
                    |> Option.iter (fun o -> File.WriteAllText(Path.Combine(folder, $"{n:D2}-output.jsonl"), o))

                    {|
                        id = id
                        set = set
                        model = model
                        effort = effort
                        truth = truth
                        promptBytes = bytes r.SystemPrompt + bytes r.Prompt + bytes Verdict.schema
                        verdict = (null: string)
                        confidence = 0.0
                        distinguishingInput = (null: string)
                        reason = (null: string)
                        answeredBy = (null: string)
                        inTokens = 0L
                        outTokens = 0L
                        cacheRead = 0L
                        cacheWritten = 0L
                        otherCostUsd = 0m
                        models = []
                        costUsd = e.CostUsd
                        unreportedUpToUsd = e.UnreportedUpToUsd
                        attempts = e.Errors.Length
                        seconds = seconds
                        error = $"{e.Kind}: {message}"
                    |}

        File.AppendAllText(callsFile, JsonSerializer.Serialize record + "\n")

printfn "Spent $%s as reported (up to $%s more unreported)" (spent.ToString invariant) (unreported.ToString invariant)
summarise callsFile
