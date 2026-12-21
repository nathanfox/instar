// M4 T1: builds the three evaluation sets of M4's D10 from mutation reports and labels, with no model calls.
//
//   dotnet fsi tools/rank-eval/sets.fsx [--bench <folder>] [--stryker <folder>]
//
//   --bench    a `scripts/benchmark.sh --out` folder: its two reports (EdgeCases, EdgeCasesPaket) are copied into
//              reports/ with their absolute root rewritten to /bench/<suite> (no machine paths in git). Without it the
//              copies already in reports/ are used.
//   --stryker  the C# benchmark's Stryker.NET 5.2.0 reports (default bench/results/stryker-20261207-175423; not in
//              git, as Stryker.NET writes a .gitignore beside them)
//
// Writes:
//   fsharp-bench.json  every survivor of the F# benchmark's run, with labels/fsharp-bench.tsv's two truths (as marked,
//                      and for any input, PoC 4's) checked against the //@ markers and poc/ai-judge/sites.json
//   csharp-bench.json  the 21 survivors of the seven Stryker.NET reports combined by mutant (M4 D8's rule), with
//                      labels/csharp-bench.tsv's truths checked against the markers
//   acceptance.json    the 100 audited survivors of acceptance/*/survivor-audit.md and new-mutators-audit.md, each
//                      pointing at its report (path and SHA-256) and mutant id, labelled by the audit's verdict; the
//                      reports are on the laptop only, under .vm-runs/
// Every entry names its reports by path from the repository's root, with their SHA-256, so a later reader can tell
// it reads the same report.

#load "Common.fsx"

open System
open System.IO
open System.Text.Json.Nodes
open System.Text.RegularExpressions
open RankEval

let args = fsi.CommandLineArgs |> Array.skip 1

let arg name =
    args |> Array.tryFindIndex ((=) name) |> Option.map (fun i -> args[i + 1])

let fail fmt = Printf.kprintf failwith fmt

// ---------------------------------------------------------------- labels

type Label =
    {
        Suite: string
        File: string
        Start: string
        Mutator: string
        Replacement: string
        TruthMarked: string
        TruthAnyInput: string
        Poc4Site: int
        Counterexample: string
        Note: string
    }

let readLabels (path: string) =
    File.ReadAllLines path
    |> Array.filter (fun l -> l <> "" && not (l.StartsWith "#"))
    |> Array.skip 1
    |> Array.map (fun l ->
        match l.Split '\t' with
        | [| suite; file; start; mutator; replacement; marked; any; site; cx; note |] ->
            for t in [ marked; any ] do
                if t <> "equivalent" && t <> "not_equivalent" then
                    fail "%s: truth '%s' in %s" path t l

            if any = "not_equivalent" && cx = "" then
                fail "%s: no counterexample for a not_equivalent truth: %s" path l

            {
                Suite = suite
                File = file
                Start = start
                Mutator = mutator
                Replacement = replacement
                TruthMarked = marked
                TruthAnyInput = any
                Poc4Site = int site
                Counterexample = cx
                Note = note
            }
        | cells -> fail "%s: %d cells, not 10: %s" path cells.Length l)
    |> Array.toList

let at (p: Position) = $"{p.Line}:{p.Column}"

/// The //@ marker of a line in the suite's file as it is now, or "". The C# baseline (2026-12-07) predates PoC 4's
/// marker changes, so the report's source may hold older comments and markers; its code must be the same.
let markerOn (suiteRoot: string) (file: string) (reportSource: string[]) (line: int) =
    let disk = lines (File.ReadAllText(Path.Combine(fromRoot suiteRoot, file)))

    if stripComments disk <> stripComments reportSource then
        fail "%s/%s's code differs from the report's" suiteRoot file

    let l = disk[line - 1]
    let i = l.IndexOf "//@"
    if i < 0 then "" else l.Substring(i + 3).Trim()

/// A truth as marked must agree with the marker: equivalent where it says equiv (or equiv-given), not_equivalent
/// where it says survived.
let checkMarker (label: Label) (marker: string) =
    let ok =
        if label.TruthMarked = "equivalent" then
            marker.Contains "equiv"
        else
            marker.Contains "survived"

    if not ok then
        fail "%s:%s is %s as marked, but its marker is '%s'" label.File label.Start label.TruthMarked marker

let poc4Sites =
    readSet (fromRoot "poc/ai-judge/sites.json")
    |> List.map (fun s -> num s "site", s)
    |> Map.ofList

let checkPoc4 (label: Label) =
    if label.Poc4Site > 0 then
        let s = poc4Sites[label.Poc4Site]
        let line = int (label.Start.Split(':')[0])

        if not (label.File.EndsWith(str s "file")) || num s "line" <> line then
            fail "%s:%s: PoC 4's site %d is %s:%d" label.File label.Start label.Poc4Site (str s "file") (num s "line")

        if
            str s "truthMarked" <> label.TruthMarked
            || str s "truthAnyInput" <> label.TruthAnyInput
        then
            fail
                "%s:%s: PoC 4's site %d has truths %s and %s"
                label.File
                label.Start
                label.Poc4Site
                (str s "truthMarked")
                (str s "truthAnyInput")

/// Each survivor has exactly one label and each label one survivor.
let matchLabels (what: string) (labels: Label list) (survivors: (string * string * Mutant) list) =
    let keyOf (suite, file, (m: Mutant)) = suite, file, at m.Start, m.Mutator

    let byKey =
        labels
        |> List.map (fun l -> (l.Suite, l.File, l.Start, l.Mutator), l)
        |> Map.ofList

    if byKey.Count <> labels.Length then
        fail "%s: two labels with one key" what

    let unlabelled = survivors |> List.filter (keyOf >> byKey.ContainsKey >> not)

    let unused =
        labels
        |> List.filter (fun l ->
            survivors
            |> List.exists (fun s -> keyOf s = (l.Suite, l.File, l.Start, l.Mutator))
            |> not)

    if not unlabelled.IsEmpty || not unused.IsEmpty then
        fail
            "%s: survivors without a label: %A; labels without a survivor: %A"
            what
            (unlabelled |> List.map keyOf)
            (unused |> List.map (fun l -> l.Suite, l.File, l.Start, l.Mutator))

    survivors
    |> List.map (fun s ->
        let l = byKey[keyOf s]
        let _, _, m = s

        if not (m.Replacement.StartsWith l.Replacement) then
            fail "%s:%s: the report's replacement is '%s', the label's '%s'" l.File l.Start m.Replacement l.Replacement

        s, l)

let reportRef (path: string) (m: Mutant) =
    JsonObject(
        dict
            [
                "path", JsonValue.Create(relative path) :> JsonNode
                "sha256", JsonValue.Create(sha256 path)
                "mutant", JsonValue.Create m.Id
                "status", JsonValue.Create m.Status
            ]
    )
    :> JsonNode

let entry (fields: (string * JsonNode) list) =
    JsonObject(fields |> List.filter (fun (_, v) -> not (isNull v)) |> dict) :> JsonNode

let s (v: string) = JsonValue.Create v :> JsonNode
let i (v: int) = JsonValue.Create v :> JsonNode
let b (v: bool) = JsonValue.Create v :> JsonNode

let mutantFields (file: string) (source: string[]) (m: Mutant) =
    [
        "file", s file
        "start", posNode m.Start :> JsonNode
        "end", posNode m.End :> JsonNode
        "mutator", s m.Mutator
        "original", s (originalText source m)
        "replacement", s m.Replacement
        "binding", s m.Binding
        "statusReason", s m.Reason
    ]

let labelFields (l: Label) (marker: string) =
    [
        "marker", s marker
        "truthMarked", s l.TruthMarked
        "truthAnyInput", s l.TruthAnyInput
        "poc4Site", (if l.Poc4Site > 0 then i l.Poc4Site else null)
        "counterexample", s l.Counterexample
        "note", s l.Note
    ]

// ---------------------------------------------------------------- the F# benchmark

let fsharpSuites = [ "EdgeCases"; "EdgeCasesPaket" ]
let reportsDir = Directory.CreateDirectory(Path.Combine(here, "reports")).FullName

match arg "--bench" with
| Some folder ->
    for suite in fsharpSuites do
        let from = Path.Combine(folder, suite, "mutation-report.json")
        let text = File.ReadAllText from
        let report = JsonNode.Parse text
        let projectRoot = report["projectRoot"].GetValue<string>()
        let rewritten = text.Replace(projectRoot, $"/bench/{suite}")
        let home = Environment.GetFolderPath Environment.SpecialFolder.UserProfile

        for machine in [ home; Path.GetTempPath().TrimEnd('/'); "/private/var/" ] do
            if rewritten.Contains machine then
                fail "%s still holds a machine path (%s) after rewriting its root" from machine

        File.WriteAllText(Path.Combine(reportsDir, $"{suite}.json"), rewritten)
        printfn "copied %s to reports/%s.json (root %s rewritten to /bench/%s)" from suite projectRoot suite
| None -> ()

let fsharpLabels = readLabels (Path.Combine(here, "labels", "fsharp-bench.tsv"))

let fsharpEntries =
    let survivors =
        [
            for suite in fsharpSuites do
                let path = Path.Combine(reportsDir, $"{suite}.json")
                let r = readReport path

                for m in r.Mutants do
                    if m.Status = "Survived" then
                        yield suite, m.File, m
        ]

    matchLabels "F# benchmark" fsharpLabels survivors
    |> List.map (fun ((suite, file, m), l) ->
        let path = Path.Combine(reportsDir, $"{suite}.json")
        let report = readReport path
        let source = lines report.Sources[file]
        let marker = markerOn $"bench/{suite}" file source m.End.Line
        checkMarker l marker
        checkPoc4 l

        entry (
            [
                "id", s $"{suite}#{m.Id}"
                "suite", s suite
                "language", s "fsharp"
                "root", s $"bench/{suite}"
            ]
            @ mutantFields file source m
            @ [ ("reports", JsonArray(reportRef path m) :> JsonNode) ]
            @ labelFields l marker
        ))

// ---------------------------------------------------------------- the C# benchmark

let strykerDir =
    arg "--stryker"
    |> Option.defaultValue (fromRoot "bench/results/stryker-20261207-175423")

let csharpRoot = "bench/EdgeCasesCSharp"

/// Stryker.NET's keys are absolute paths on the machine that ran it: the part after the suite's folder.
let suiteRelative (key: string) =
    let marker = "/EdgeCasesCSharp/"
    let i = key.Replace('\\', '/').IndexOf marker

    if i < 0 then
        fail "%s is not under EdgeCasesCSharp" key

    key.Replace('\\', '/').Substring(i + marker.Length)

let csharpLabels = readLabels (Path.Combine(here, "labels", "csharp-bench.tsv"))

let strykerReports =
    Directory.GetFiles(strykerDir, "mutation-report.json", SearchOption.AllDirectories)
    |> Array.sort
    |> Array.map readReport
    |> Array.toList

let csharpEntries, csharpCounts =
    let all =
        [
            for r in strykerReports do
                for m in r.Mutants ->
                    let file = suiteRelative m.File
                    (file, m.Start, m.End, m.Mutator, m.Replacement), (r, m)
        ]
        |> List.groupBy fst
        |> List.map (fun (k, ms) -> k, List.map snd ms)

    // M4 D8: a file is the same only if its source is identical in every report that has it.
    for file, sources in
        strykerReports
        |> List.collect (fun r -> r.Sources |> Map.toList |> List.map (fun (k, v) -> suiteRelative k, v))
        |> List.groupBy fst do
        if (sources |> List.map snd |> List.distinct).Length > 1 then
            fail "%s: its source differs between reports" file

    // ...and every report that has the file has the same mutants in it (the same Stryker.NET and mutator settings).
    for file, keySets in
        strykerReports
        |> List.collect (fun r ->
            r.Mutants
            |> List.groupBy (fun m -> suiteRelative m.File)
            |> List.map (fun (file, ms) ->
                file, (r.Path, ms |> List.map (fun m -> m.Start, m.End, m.Mutator, m.Replacement) |> Set.ofList)))
        |> List.groupBy fst do
        match keySets |> List.map snd |> List.distinctBy snd with
        | [ _ ] -> ()
        | (first, _) :: (other, _) :: _ ->
            fail "%s: %s and %s have different mutants in it" file (relative first) (relative other)
        | [] -> ()

    let combined =
        all
        |> List.map (fun (k, ms) -> k, ms, combinedStatus (ms |> List.map (fun (_, m) -> m.Status)))

    let counts = combined |> List.countBy (fun (_, _, st) -> st)

    let survivors =
        combined
        |> List.filter (fun (_, _, st) -> st = "Survived")
        |> List.map (fun ((file, _, _, _, _), ms, _) ->
            let _, m = ms |> List.find (fun (_, m) -> m.Status = "Survived")
            "EdgeCasesCSharp", file, { m with File = file })

    let entries =
        matchLabels "C# benchmark" csharpLabels survivors
        |> List.map (fun ((suite, file, m), l) ->
            let key = file, m.Start, m.End, m.Mutator, m.Replacement
            let _, ms = all |> List.find (fst >> (=) key)
            let r, _ = ms.Head

            let source =
                lines (
                    r.Sources
                    |> Map.toList
                    |> List.find (fun (k, _) -> suiteRelative k = file)
                    |> snd
                )

            let marker = markerOn csharpRoot file source m.End.Line
            checkMarker l marker

            entry (
                [
                    "id", s $"{suite}:{file}:{at m.Start}"
                    "suite", s suite
                    "language", s "csharp"
                    "root", s csharpRoot
                ]
                @ mutantFields file source m
                @ [
                    ("reports",
                     JsonArray(ms |> List.map (fun (r, m) -> reportRef r.Path m) |> List.toArray) :> JsonNode)
                ]
                @ labelFields l marker
            ))

    entries, counts

// ---------------------------------------------------------------- the acceptance survivors

let headingRx = Regex(@"^## (\d+)\. #(\d+) `([^`]+):(\d+):(\d+)`")
let changeRx = Regex(@"^- \*\*Change:\*\* ([A-Za-z]+),")
let verdictRx = Regex(@"^- \*\*Verdict:\*\* (.+)$")
let runRx = Regex(@"^- \*\*Run:\*\* `([^`]+)`")

let audits =
    [
        for repo in [ "argu"; "fstoolkit"; "fsharpx"; "fsharplint" ] do
            for kind, file in [ "m2", "survivor-audit.md"; "m6", "new-mutators-audit.md" ] do
                let path = fromRoot $"acceptance/{repo}/{file}"

                if File.Exists path then
                    yield repo, kind, path
    ]

let acceptanceEntries =
    [
        for repo, kind, auditPath in audits do
            let text = File.ReadAllLines auditPath

            let run =
                text
                |> Array.pick (fun l ->
                    let m = runRx.Match l
                    if m.Success then Some m.Groups[1].Value else None)

            // "- **Hash seeds:** #386 and #1523 change only the seed of a hash code": real gaps by the audit's rule,
            // scored both ways (M4 D10).
            let hashSeeds =
                text
                |> Array.filter (fun l -> l.StartsWith "- **Hash seeds:**")
                |> Array.collect (fun l ->
                    Regex.Matches(l, @"#(\d+)")
                    |> Seq.map (fun m -> m.Groups[1].Value)
                    |> Array.ofSeq)
                |> Set.ofArray

            let reportPath = fromRoot run
            let report = readReport reportPath
            let byId = report.Mutants |> List.map (fun m -> m.Id, m) |> Map.ofList

            let repoJson =
                JsonNode.Parse(File.ReadAllText(fromRoot $"acceptance/{repo}/repo.json"))

            let sections =
                text
                |> Array.indexed
                |> Array.choose (fun (n, l) ->
                    let m = headingRx.Match l
                    if m.Success then Some(n, m) else None)

            for si, (n, h) in Array.indexed sections do
                let stop =
                    if si + 1 < sections.Length then
                        fst sections[si + 1]
                    else
                        text.Length

                let body = text[n + 1 .. stop - 1]

                let pick (rx: Regex) =
                    body
                    |> Array.tryPick (fun l ->
                        let m = rx.Match l
                        if m.Success then Some m.Groups[1].Value else None)
                    |> Option.defaultWith (fun () -> fail "%s: item %s lacks %O" auditPath h.Groups[1].Value rx)

                let id = h.Groups[2].Value
                let file = h.Groups[3].Value
                let line, column = int h.Groups[4].Value, int h.Groups[5].Value

                let m =
                    byId
                    |> Map.tryFind id
                    |> Option.defaultWith (fun () -> fail "%s: #%s is not in %s" auditPath id run)

                if m.File <> file || m.Start <> { Line = line; Column = column } then
                    fail
                        "%s: #%s is at %s:%s in the report, %s:%d:%d in the audit"
                        auditPath
                        id
                        m.File
                        (at m.Start)
                        file
                        line
                        column

                if m.Status <> "Survived" then
                    fail "%s: #%s is %s in the report" auditPath id m.Status

                let mutator = pick changeRx

                if mutator <> m.Mutator then
                    fail "%s: #%s is %s in the report, %s in the audit" auditPath id m.Mutator mutator

                let truth =
                    match pick verdictRx with
                    | "Real gap" -> "not_equivalent"
                    | "Equivalent" -> "equivalent"
                    | v -> fail "%s: #%s has verdict '%s'" auditPath id v

                let source = lines report.Sources[m.File]

                yield
                    entry (
                        [
                            "id", s $"{repo}-{kind}#{id}"
                            "repository", s repo
                            "language", s "fsharp"
                            "commit", s (repoJson["commit"].GetValue<string>())
                            "audit", s (relative auditPath)
                            "auditItem", i (int h.Groups[1].Value)
                        ]
                        @ mutantFields m.File source m
                        @ [
                            "reports", JsonArray(reportRef reportPath m) :> JsonNode
                            "truth", s truth
                            "hashSeed", b (hashSeeds.Contains id)
                        ]
                    )
    ]

// ---------------------------------------------------------------- write

writeSet (Path.Combine(here, "fsharp-bench.json")) fsharpEntries
writeSet (Path.Combine(here, "csharp-bench.json")) csharpEntries
writeSet (Path.Combine(here, "acceptance.json")) acceptanceEntries

let countBy (key: string) (es: JsonNode list) =
    es
    |> List.countBy (fun e -> str e key)
    |> List.map (fun (k, n) -> $"{n} {k}")
    |> String.concat ", "

printfn
    "fsharp-bench.json: %d survivors (%s as marked; %s for any input)"
    fsharpEntries.Length
    (countBy "truthMarked" fsharpEntries)
    (countBy "truthAnyInput" fsharpEntries)

printfn
    "csharp-bench.json: %d survivors (%s as marked; %s for any input); the %d mutants combined: %A"
    csharpEntries.Length
    (countBy "truthMarked" csharpEntries)
    (countBy "truthAnyInput" csharpEntries)
    (csharpCounts |> List.sumBy snd)
    csharpCounts

printfn
    "acceptance.json: %d survivors (%s; %s); hash-seed pair: %d"
    acceptanceEntries.Length
    (countBy "truth" acceptanceEntries)
    (countBy "repository" acceptanceEntries)
    (acceptanceEntries
     |> List.filter (fun e -> e["hashSeed"].GetValue<bool>())
     |> List.length)
