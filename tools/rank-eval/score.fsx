// M4 T8: scores the evaluation's rankings (evaluate.sh's folder) against the sets' labels. PoC 4's score.fsx,
// extended for D10 and exit criteria 1 to 3.
//
//   dotnet fsi tools/rank-eval/score.fsx <evaluation folder> [--out <file.md>] [--calls <file.tsv>]
//
// Each run's last ranking.json is read, and each of its survivors matched to exactly one entry of its set by file,
// start and mutator; a survivor of no entry, or an entry of no survivor, fails the scoring. "Equivalent" is the
// positive class: the verdict that would hide a survivor, so precision on it is the headline. A verdict's
// probability of "equivalent" is one minus its probability of a gap, as the product orders survivors (D5).
//
// - The benchmark sets are scored against "for any input" (exit criterion 1's truth) and "as marked".
// - The acceptance set against the audits. FSharpx's hash-seed pair (#386 and #1523, real gaps by the audit's rule)
//   is scored both ways.
// - AUC with a 95% interval from 2,000 bootstrap samples of survivors (each survivor's verdicts from every run kept
//   together), seeded, so the figures are the same on every run.
// - Criterion 1 for each model: AUC ≥ 0.95 and precision ≥ 0.9 on the F# benchmark against "for any input", over its
//   runs pooled, and no planted gap (marked `survived`) called equivalent in any run.
// - D10's rule: the default model is the cheapest that meets criterion 1, and on the 100 AUC ≥ 0.85 and precision on
//   "equivalent" ≥ 0.8 (the audits' labels).

open System
open System.Globalization
open System.IO
open System.Text
open System.Text.Json.Nodes

let args = fsi.CommandLineArgs |> Array.skip 1

let arg name =
    args |> Array.tryFindIndex ((=) name) |> Option.map (fun i -> args[i + 1])

let here = __SOURCE_DIRECTORY__
let invariant = CultureInfo.InvariantCulture

let folder =
    match args |> Array.tryHead with
    | Some f when not (f.StartsWith "--") -> Path.GetFullPath f
    | _ -> failwith "usage: dotnet fsi tools/rank-eval/score.fsx <evaluation folder> [--out <file.md>] [--calls <file.tsv>]"

let outFile = arg "--out" |> Option.defaultValue (Path.Combine(here, "results", "eval.md"))
let callsFile = arg "--calls" |> Option.defaultValue (Path.Combine(here, "results", "eval-calls.tsv"))

// ------------------------------------------------------------------------------------------------ the sets

type Entry =
    {
        Set: string
        Id: string
        Repository: string option
        File: string
        Line: int
        Column: int
        Mutator: string
        Replacement: string option
        /// The truth the set is scored by first: "for any input" (benchmarks), the audit's (acceptance).
        Truth: string
        /// The benchmarks' truth as marked.
        Marked: string option
        /// A benchmark gap planted on purpose (marked `survived`).
        Planted: bool
        HashSeed: bool
    }

let str (n: JsonNode) (name: string) =
    match n.[name] with
    | null -> None
    | v -> Some(v.GetValue<string>())

let entries =
    [ "fsharp-bench"; "csharp-bench"; "acceptance" ]
    |> List.collect (fun set ->
        JsonNode.Parse(File.ReadAllText(Path.Combine(here, set + ".json"))).AsArray()
        |> Seq.map (fun e ->
            let bench = set <> "acceptance"
            let marked = if bench then str e "truthMarked" else None

            {
                Set = set
                Id = e.["id"].GetValue<string>()
                Repository = str e "repository"
                File = e.["file"].GetValue<string>()
                Line = e.["start"].["line"].GetValue<int>()
                Column = e.["start"].["column"].GetValue<int>()
                Mutator = e.["mutator"].GetValue<string>()
                Replacement = str e "replacement"
                Truth = (if bench then (str e "truthAnyInput").Value else (str e "truth").Value)
                Marked = marked
                Planted = (marked = Some "not_equivalent")
                HashSeed = (match e.["hashSeed"] with null -> false | v -> v.GetValue<bool>())
            })
        |> List.ofSeq)

// ------------------------------------------------------------------------------------------------ the rankings

type Verdict =
    {
        Entry: Entry
        Model: string
        Run: int
        Verdict: string
        Confidence: float
        PEquivalent: float
        CostUsd: float
        Seconds: float
    }

type Missing = { Entry: Entry; Model: string; Run: int; Reason: string }

let runName = RegularExpressions.Regex(@"^(?<group>.+)-(?<model>haiku|sonnet|opus)-(?<run>\d+)$")

let lastRanking (runFolder: string) =
    let rank = Path.Combine(runFolder, "out", "rank")

    if Directory.Exists rank then
        Directory.GetDirectories rank
        |> Array.sort
        |> Array.tryLast
        |> Option.map (fun d -> Path.Combine(d, "ranking.json"))
        |> Option.filter File.Exists
    else
        None

let rankings =
    Directory.GetDirectories(Path.Combine(folder, "runs"))
    |> Array.sort
    |> Array.choose (fun d ->
        let m = runName.Match(Path.GetFileName d)

        if not m.Success then
            None
        else
            let group = m.Groups["group"].Value
            let set = if group.StartsWith "acceptance" then "acceptance" else group
            let model = $"""claude-{m.Groups["model"].Value}-5-5"""
            let run = int m.Groups["run"].Value

            match lastRanking d with
            | None -> failwithf "%s: no ranking.json: the run hasn't been made" d
            | Some f -> Some(group, set, model, run, JsonNode.Parse(File.ReadAllText f)))
    |> List.ofArray

let matchEntry (set: string) (n: JsonNode) =
    let file = n.["file"].GetValue<string>().Replace('\\', '/')
    let line = n.["location"].["start"].["line"].GetValue<int>()
    let column = n.["location"].["start"].["column"].GetValue<int>()
    let mutator = n.["mutator"].GetValue<string>()
    let replacement = str n "replacement"

    let found =
        entries
        |> List.filter (fun e ->
            e.Set = set
            && e.Line = line
            && e.Column = column
            && e.Mutator = mutator
            && (e.Replacement.IsNone || replacement.IsNone || e.Replacement = replacement)
            && (match e.Repository with
                | Some repo -> file.EndsWith $"/sources/{repo}/{e.File}"
                | None -> file = e.File || file.EndsWith("/" + e.File)))

    match found with
    | [ e ] -> e
    | [] -> failwithf "%s: %s:%d:%d (%s) is in a ranking but in no entry of the set" set file line column mutator
    | many -> failwithf "%s: %s:%d:%d (%s) matches %d entries" set file line column mutator many.Length

let num (n: JsonNode) (name: string) =
    match n.[name] with
    | null -> 0.0
    | v -> v.GetValue<float>()

let verdicts, missing =
    rankings
    |> List.map (fun (_, set, model, run, r) ->
        let ranked =
            r.["order"].AsArray()
            |> Seq.map (fun n ->
                {
                    Entry = matchEntry set n
                    Model = model
                    Run = run
                    Verdict = n.["verdict"].GetValue<string>()
                    Confidence = num n "confidence"
                    PEquivalent = 1.0 - num n "gapProbability"
                    CostUsd = num n "costUsd"
                    Seconds = num n "durationMs" / 1000.0
                })
            |> List.ofSeq

        let notRanked =
            r.["notRanked"].AsArray()
            |> Seq.map (fun n ->
                {
                    Entry = matchEntry set n
                    Model = model
                    Run = run
                    Reason = n.["reason"].GetValue<string>()
                })
            |> List.ofSeq

        ranked, notRanked)
    |> List.unzip
    |> fun (a, b) -> List.concat a, List.concat b

// Every entry answered or listed once in each of its set's runs.
let runsOf =
    rankings
    |> List.map (fun (_, set, model, run, _) -> set, model, run)
    |> List.distinct

for set, model, run in runsOf do
    let seen =
        (verdicts |> List.filter (fun v -> v.Entry.Set = set && v.Model = model && v.Run = run) |> List.map (fun v -> v.Entry.Id))
        @ (missing |> List.filter (fun m -> m.Entry.Set = set && m.Model = model && m.Run = run) |> List.map (fun m -> m.Entry.Id))

    let expected = entries |> List.filter (fun e -> e.Set = set) |> List.map (fun e -> e.Id)

    if List.sort seen <> List.sort expected then
        let absent = expected |> List.except seen
        let twice = seen |> List.countBy id |> List.filter (fun (_, n) -> n > 1) |> List.map fst
        failwithf "%s, %s, run %d: absent %A, twice %A" set model run absent twice

// ------------------------------------------------------------------------------------------------ the measures

let isEq (v: Verdict) = v.Verdict = "equivalent"

/// The chance a random equivalent's verdict gives "equivalent" a higher probability than a random gap's; ties half.
let auc (truth: Verdict -> bool) (vs: Verdict list) =
    let pos = vs |> List.filter truth |> List.map (fun v -> v.PEquivalent) |> Array.ofList
    let neg = vs |> List.filter (truth >> not) |> List.map (fun v -> v.PEquivalent) |> Array.ofList

    if pos.Length = 0 || neg.Length = 0 then
        nan
    else
        let mutable s = 0.0

        for p in pos do
            for n in neg do
                s <- s + (if p > n then 1.0 elif p = n then 0.5 else 0.0)

        s / float (pos.Length * neg.Length)

/// AUC's 95% interval: 2,000 samples of the survivors with replacement, each survivor's verdicts kept together.
let interval (truth: Verdict -> bool) (vs: Verdict list) =
    let bySurvivor = vs |> List.groupBy (fun v -> v.Entry.Id) |> List.map snd |> Array.ofList
    let rng = Random 20261223

    let samples =
        [|
            for _ in 1..2000 do
                let pick = [ for _ in 1 .. bySurvivor.Length -> bySurvivor[rng.Next bySurvivor.Length] ] |> List.concat
                let a = auc truth pick
                if not (Double.IsNaN a) then yield a
        |]
        |> Array.sort

    if samples.Length < 100 then
        nan, nan
    else
        samples[int (0.025 * float samples.Length)], samples[min (samples.Length - 1) (int (0.975 * float samples.Length))]

type Measures =
    {
        Calls: int
        Equivalents: int
        SaidEquivalent: int
        Correct: int
        Precision: float
        Recall: float
        Auc: float
        Low: float
        High: float
    }

let measures (truth: Verdict -> bool) (vs: Verdict list) =
    let said = vs |> List.filter isEq
    let tp = said |> List.filter truth |> List.length
    let actual = vs |> List.filter truth |> List.length
    let low, high = interval truth vs

    {
        Calls = vs.Length
        Equivalents = actual
        SaidEquivalent = said.Length
        Correct = tp
        Precision = (if said.IsEmpty then nan else float tp / float said.Length)
        Recall = (if actual = 0 then nan else float tp / float actual)
        Auc = auc truth vs
        Low = low
        High = high
    }

let anyInput (v: Verdict) = v.Entry.Truth = "equivalent"
let asMarked (v: Verdict) = v.Entry.Marked = Some "equivalent"
let hashSeedEquivalent (v: Verdict) = v.Entry.HashSeed || v.Entry.Truth = "equivalent"

let models = [ "claude-haiku-5-5"; "claude-sonnet-5-5"; "claude-opus-5-5" ]
let sets = [ "fsharp-bench"; "csharp-bench"; "acceptance" ]

let of' set model =
    verdicts |> List.filter (fun v -> v.Entry.Set = set && v.Model = model)

let runCount set model =
    runsOf |> List.filter (fun (s, m, _) -> s = set && m = model) |> List.length

// ------------------------------------------------------------------------------------------------ the page

let sb = StringBuilder()
let line (s: string) = sb.AppendLine s |> ignore
let f2 (x: float) = if Double.IsNaN x then "—" else x.ToString("0.00", invariant)
let f4 (x: float) = x.ToString("0.0000", invariant)

let median (xs: float list) =
    match List.sort xs with
    | [] -> nan
    | s when s.Length % 2 = 1 -> s[s.Length / 2]
    | s -> (s[s.Length / 2 - 1] + s[s.Length / 2]) / 2.0

let row (label: string) (model: string) (runs: int) (m: Measures) =
    line (
        $"| {label} | {model} | {runs} | {m.Calls} | {m.Equivalents} | {m.SaidEquivalent} | {m.Correct} | {f2 m.Precision} "
        + $"| {f2 m.Recall} | {f2 m.Auc} ({f2 m.Low} to {f2 m.High}) |"
    )

line "# M4's evaluation (T8)"
line ""
line $"""From `{Path.GetRelativePath(Path.Combine(here, "..", ".."), folder)}` (not in git), scored by `score.fsx`."""
line "\"Equivalent\" is the positive class; AUC ranks by each verdict's probability of \"equivalent\", with a 95% interval"
line "from 2,000 bootstrap samples of survivors. Several runs are pooled."
line ""

let header () =
    line "| Truth | Model | Runs | Calls | Equivalent | Said equivalent | Correct | Precision | Recall | AUC (95%) |"
    line "|---|---|---|---|---|---|---|---|---|---|"

for set in sets do
    line $"## {set}"
    line ""
    header ()

    for model in models do
        let vs = of' set model

        if not vs.IsEmpty then
            match set with
            | "acceptance" ->
                row "the audits" model (runCount set model) (measures anyInput vs)
                row "hash seed as equivalent" model (runCount set model) (measures hashSeedEquivalent vs)
            | _ ->
                row "for any input" model (runCount set model) (measures anyInput vs)
                row "as marked" model (runCount set model) (measures asMarked vs)

    line ""
    line "Real gaps called equivalent (against the first truth):"
    line ""

    let wrong =
        verdicts
        |> List.filter (fun v -> v.Entry.Set = set && isEq v && not (anyInput v))
        |> List.sortBy (fun v -> v.Entry.Id, v.Model, v.Run)

    if wrong.IsEmpty then
        line "- none"
    else
        for v in wrong do
            let planted = if v.Entry.Planted then ", a planted gap" else ""
            let seed = if v.Entry.HashSeed then ", a hash-seed survivor" else ""
            line $"- `{v.Entry.Id}` ({v.Entry.File}:{v.Entry.Line}, {v.Entry.Mutator}{planted}{seed}): {v.Model} run {v.Run}, confidence {f2 v.Confidence}"

    line ""
    line "Stability (models with several runs): survivors whose verdict differs between runs."
    line ""

    for model in models do
        let n = runCount set model

        if n > 1 then
            let bySurvivor = of' set model |> List.groupBy (fun v -> v.Entry.Id)
            let complete = bySurvivor |> List.filter (fun (_, vs) -> vs.Length = n)

            let unstable =
                complete
                |> List.filter (fun (_, vs) -> (vs |> List.map isEq |> List.distinct).Length > 1)
                |> List.map fst

            let all = entries |> List.filter (fun e -> e.Set = set) |> List.length
            let shown = if unstable.IsEmpty then "" else $""": {String.Join(", ", unstable)}"""
            line $"- {model}, {n} runs: {complete.Length - unstable.Length} of {all} stable{shown}"

    if set = "acceptance" then
        line ""
        line "Equivalents among the last 20 of the order (the audits' 14; each run's two groups ordered as one):"
        line ""

        for model in models do
            let perRun =
                [
                    for run in 1 .. runCount set model ->
                        let order =
                            of' set model
                            |> List.filter (fun v -> v.Run = run)
                            |> List.sortBy (fun v -> -(1.0 - v.PEquivalent), v.Entry.Id)

                        order |> List.skip (max 0 (order.Length - 20)) |> List.filter anyInput |> List.length
                ]

            if not perRun.IsEmpty then
                line $"""- {model}: {String.Join(", ", perRun)} of 14 (run by run)"""

    line ""

// ---------------------------------------------------------------- cost, time and what wasn't ranked

line "## Cost and time"
line ""
line "| Set | Model | Calls | Not ranked | Cost | A call, mean | Time a call, median (max) |"
line "|---|---|---|---|---|---|---|"

for set in sets do
    for model in models do
        let vs = of' set model
        let ms = missing |> List.filter (fun m -> m.Entry.Set = set && m.Model = model)

        if not (vs.IsEmpty && ms.IsEmpty) then
            let cost = vs |> List.sumBy (fun v -> v.CostUsd)
            let secs = vs |> List.map (fun v -> v.Seconds)
            let mean = if vs.IsEmpty then 0.0 else cost / float vs.Length
            let mx = if secs.IsEmpty then 0.0 else List.max secs
            line $"""| {set} | {model} | {vs.Length} | {ms.Length} | ${cost.ToString("0.00", invariant)} | ${f4 mean} | {(median secs).ToString("0.0", invariant)} s ({mx.ToString("0.0", invariant)} s) |"""

// Every ranking each run made, a resumed run's earlier ones included: they spent too.
let allRankings =
    Directory.GetFiles(Path.Combine(folder, "runs"), "ranking.json", SearchOption.AllDirectories)
    |> Array.filter (fun f -> f.Contains $"{Path.DirectorySeparatorChar}out{Path.DirectorySeparatorChar}rank{Path.DirectorySeparatorChar}")
    |> Array.map (fun f -> JsonNode.Parse(File.ReadAllText f))
    |> List.ofArray

let spent = allRankings |> List.sumBy (fun r -> num r "costUsd")
let calls = allRankings |> List.sumBy (fun r -> int (num r "calls"))
line ""
line $"""In all: {calls} calls, ${spent.ToString("0.00", invariant)} as the CLI reported it."""

if not missing.IsEmpty then
    line ""
    line "Not ranked:"
    line ""

    for m in missing do
        line $"- `{m.Entry.Id}` ({m.Model} run {m.Run}): {m.Reason}"

// ---------------------------------------------------------------- the criteria and D10's rule

line ""
line "## Exit criterion 1 and D10's rule"
line ""

/// Survivors of a set a model's runs didn't rank (a call that failed, a cap): a criterion isn't met over a set it
/// didn't judge whole, so a model can't pass by failing on the hard survivors.
let notRanked set model =
    missing |> List.filter (fun m -> m.Entry.Set = set && m.Model = model) |> List.length

let criterion1 model =
    let vs = of' "fsharp-bench" model
    let m = measures anyInput vs
    let planted = vs |> List.filter (fun v -> v.Entry.Planted && isEq v)
    let met = m.Auc >= 0.95 && m.Precision >= 0.9 && planted.IsEmpty && notRanked "fsharp-bench" model = 0
    m, planted.Length, met

let acceptanceRule model =
    let m = measures anyInput (of' "acceptance" model)
    m, m.Auc >= 0.85 && m.Precision >= 0.8 && notRanked "acceptance" model = 0

line "| Model | F# benchmark AUC (≥ 0.95) | Precision (≥ 0.9) | Planted gaps called equivalent (0) | Not ranked (0) | Criterion 1 | The 100: AUC (≥ 0.85) | Precision (≥ 0.8) | Not ranked (0) | D10's rule |"
line "|---|---|---|---|---|---|---|---|---|---|"

let meets =
    [
        for model in models do
            if not (of' "fsharp-bench" model).IsEmpty then
                let m1, planted, c1 = criterion1 model
                let ma, ra = acceptanceRule model
                let yes b = if b then "met" else "not met"
                line $"""| {model} | {f2 m1.Auc} | {f2 m1.Precision} | {planted} | {notRanked "fsharp-bench" model} | {yes c1} | {f2 ma.Auc} | {f2 ma.Precision} | {notRanked "acceptance" model} | {yes (c1 && ra)} |"""
                yield model, c1 && ra
    ]

line ""

match meets |> List.tryFind snd with
| Some(model, _) -> line $"D10's rule: the default model is **{model}**, the cheapest that meets it (models in price order)."
| None -> line "D10's rule: **no model meets it**. Criterion 2 says M4 stops here for the owner."

// ---------------------------------------------------------------- criterion 3

line ""
line "## Exit criterion 3: C# through Stryker.NET's reports"
line ""

for group, _, model, run, r in rankings |> List.filter (fun (g, _, _, _, _) -> g = "csharp-bench") do
    line (
        $"""- {model} run {run}: {num r "mutants"} mutants combined, {num r "survivors"} survivors, {num r "ranked"} ranked, """
        + $"""{r.["notRanked"].AsArray().Count} not ranked, {r.["untested"].AsArray().Count} untested; benchmark option {r.["benchmark"]}"""
    )

File.WriteAllText(outFile, sb.ToString())
printf "%s" (sb.ToString())
printfn "Written to %s" outFile

// ---------------------------------------------------------------- per call, without the models' text

let tsv = StringBuilder()
tsv.AppendLine "set\tid\tmodel\trun\tverdict\tconfidence\ttruth\tmarked\tcostUsd\tseconds" |> ignore

for v in verdicts |> List.sortBy (fun v -> v.Entry.Set, v.Entry.Id, v.Model, v.Run) do
    tsv.AppendLine(
        String.Join(
            "\t",
            [
                v.Entry.Set
                v.Entry.Id
                v.Model
                string v.Run
                v.Verdict
                f2 v.Confidence
                v.Entry.Truth
                (v.Entry.Marked |> Option.defaultValue "")
                f4 v.CostUsd
                v.Seconds.ToString("0.0", invariant)
            ]
        )
    )
    |> ignore

File.WriteAllText(callsFile, tsv.ToString())
printfn "Per call: %s" callsFile
