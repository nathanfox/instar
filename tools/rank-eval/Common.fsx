/// M4 T1's evaluation sets: shared by sets.fsx, counterexamples.fsx and prompts.fsx through #load.
///
/// Reads both tools' mutation reports (Instar's and Stryker.NET's, schema 1 and 2 as far as these scripts need), the
/// sets' JSON, and holds the benchmark's comment stripping and leak check (PoC 4's). The product's reader is M4 T2's,
/// in Instar.Report; nothing in src/ depends on this file.
module RankEval

open System
open System.IO
open System.Security.Cryptography
open System.Text
open System.Text.Json
open System.Text.Json.Nodes

/// The repository's root.
let root = Path.GetFullPath(Path.Combine(__SOURCE_DIRECTORY__, "..", ".."))

/// tools/rank-eval itself.
let here = __SOURCE_DIRECTORY__

/// Output nobody commits: prompts, rebuilt test sources, counterexample builds (ignored by git).
let outDir = Path.Combine(here, "out")

/// A path relative to the repository's root, `/`-separated.
let relative (path: string) =
    Path.GetRelativePath(root, path).Replace('\\', '/')

let fromRoot (path: string) = Path.Combine(root, path)

let sha256 (path: string) =
    Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes path))

/// A source text's lines, without line ends.
let lines (text: string) =
    text.Split('\n') |> Array.map (fun l -> l.TrimEnd('\r'))

// ---------------------------------------------------------------- reports

/// 1-based line and column; an end is the first position after the code.
type Position = { Line: int; Column: int }

type Test =
    {
        Id: string
        Name: string
        /// Instar: the test project (`testFiles`' key); Stryker.NET: the test file (its key there).
        Group: string
        /// Stryker.NET only: where the test is in its file.
        Location: (Position * Position) option
    }

type Mutant =
    {
        Id: string
        /// The report's key for the file.
        File: string
        Start: Position
        End: Position
        Mutator: string
        Replacement: string
        Status: string
        /// `statusReason`, or "".
        Reason: string
        /// Instar's `instar.binding`, or "".
        Binding: string
        CoveredBy: string list
    }

type Report =
    {
        Path: string
        Tool: string
        /// Each file's `source`, by the report's key.
        Sources: Map<string, string>
        Languages: Map<string, string>
        Mutants: Mutant list
        Tests: Map<string, Test>
        /// Stryker.NET's test files' `source`, by the report's key (absent from Instar's reports).
        TestSources: Map<string, string>
    }

let private text (e: JsonElement) (name: string) =
    match e.TryGetProperty name with
    | true, v when v.ValueKind = JsonValueKind.String -> v.GetString()
    | _ -> ""

let private position (p: JsonElement) =
    {
        Line = p.GetProperty("line").GetInt32()
        Column = p.GetProperty("column").GetInt32()
    }

let private location (e: JsonElement) =
    match e.TryGetProperty "location" with
    | true, l ->
        let start = position (l.GetProperty "start")

        let finish =
            match l.TryGetProperty "end" with
            | true, e -> position e
            | _ -> start

        Some(start, finish)
    | _ -> None

let readReport (path: string) =
    use doc = JsonDocument.Parse(File.ReadAllText path)
    let r = doc.RootElement
    let files = r.GetProperty("files").EnumerateObject() |> Seq.toList

    let tests =
        match r.TryGetProperty "testFiles" with
        | true, tf ->
            [
                for group in tf.EnumerateObject() do
                    for t in group.Value.GetProperty("tests").EnumerateArray() ->
                        let id = text t "id"

                        id,
                        {
                            Id = id
                            Name = text t "name"
                            Group = group.Name
                            Location = location t
                        }
            ]
            |> Map.ofList
        | _ -> Map.empty

    let testSources =
        match r.TryGetProperty "testFiles" with
        | true, tf ->
            [
                for group in tf.EnumerateObject() do
                    match group.Value.TryGetProperty "source" with
                    | true, s when s.ValueKind = JsonValueKind.String -> yield group.Name, s.GetString()
                    | _ -> ()
            ]
            |> Map.ofList
        | _ -> Map.empty

    {
        Path = path
        Tool =
            match r.TryGetProperty "instar" with
            | true, _ -> "instar"
            | _ -> "stryker"
        Sources = files |> List.map (fun f -> f.Name, text f.Value "source") |> Map.ofList
        Languages = files |> List.map (fun f -> f.Name, text f.Value "language") |> Map.ofList
        Mutants =
            [
                for f in files do
                    for m in f.Value.GetProperty("mutants").EnumerateArray() ->
                        let start, finish = (location m).Value

                        {
                            Id = text m "id"
                            File = f.Name
                            Start = start
                            End = finish
                            Mutator = text m "mutatorName"
                            Replacement = text m "replacement"
                            Status = text m "status"
                            Reason = text m "statusReason"
                            Binding =
                                match m.TryGetProperty "instar" with
                                | true, own -> text own "binding"
                                | _ -> ""
                            CoveredBy =
                                match m.TryGetProperty "coveredBy" with
                                | true, c when c.ValueKind = JsonValueKind.Array ->
                                    [ for t in c.EnumerateArray() -> t.GetString() ]
                                | _ -> []
                        }
            ]
        Tests = tests
        TestSources = testSources
    }

/// The mutant's key across reports of one library (M3 D2, M4 D8): file, start, end, mutator, replacement.
let mutantKey (m: Mutant) =
    m.File, m.Start, m.End, m.Mutator, m.Replacement

/// M4 D8's rule for one mutant's statuses in several reports: a mix of CompileError or Ignored with other statuses is
/// refused; detected in any is detected; else survived in any is survived; else the status all agree on.
let combinedStatus (statuses: string list) =
    let detected = set [ "Killed"; "Timeout"; "RuntimeError" ]
    let distinct = List.distinct statuses

    if
        distinct.Length > 1
        && (List.contains "CompileError" distinct || List.contains "Ignored" distinct)
    then
        failwithf "mixed statuses %A: CompileError or Ignored with others" distinct
    elif statuses |> List.exists detected.Contains then
        "Detected"
    elif statuses |> List.contains "Survived" then
        "Survived"
    else
        match List.distinct statuses with
        | [ s ] -> s
        | many -> failwithf "mixed statuses %A" many

/// The file's text from `start` to `end`.
let originalText (source: string[]) (m: Mutant) =
    let s, e = m.Start.Line - 1, m.End.Line - 1

    if s = e then
        source[s].Substring(m.Start.Column - 1, m.End.Column - m.Start.Column)
    else
        [
            source[s].Substring(m.Start.Column - 1)
            yield! source[s + 1 .. e - 1]
            source[e].Substring(0, m.End.Column - 1)
        ]
        |> String.concat "\n"

/// The mutant's lines before and after the change.
let changedLines (source: string[]) (m: Mutant) =
    let s, e = m.Start.Line - 1, m.End.Line - 1
    let before = source[s..e]
    let prefix = source[s].Substring(0, m.Start.Column - 1)
    let suffix = source[e].Substring(min source[e].Length (m.End.Column - 1))
    before, lines (prefix + m.Replacement + suffix)

/// The whole file with the mutant applied.
let mutatedSource (source: string[]) (m: Mutant) =
    let _, after = changedLines source m

    Array.concat [ source[.. m.Start.Line - 2]; after; source[m.End.Line ..] ]
    |> String.concat "\n"

// ---------------------------------------------------------------- the benchmark's comments

/// PoC 4's rule: comment lines become empty lines (so line numbers stay true) and `//@` markers are cut off. The
/// benchmark's comments and markers state the answers; users' comments are kept (M4 D4).
let stripComments (ls: string[]) =
    ls
    |> Array.map (fun l ->
        if l.TrimStart().StartsWith "//" then
            ""
        else
            let i = l.IndexOf "//@"
            if i >= 0 then l.Substring(0, i).TrimEnd() else l)

/// PoC 4's leak check, over everything taken from the benchmark.
let leakWords = [ "equiv"; "planted"; "gap"; "never tested"; "surviv"; "//@" ]

let leak (material: string) =
    let lower = material.ToLowerInvariant()

    leakWords
    |> List.tryFind lower.Contains
    |> Option.map (fun w ->
        let i = lower.IndexOf w
        let from = max 0 (i - 80)
        w, material.Substring(from, min 160 (material.Length - from)).Replace("\n", " / "))

// ---------------------------------------------------------------- the sets

let setFiles =
    [
        "fsharp-bench", Path.Combine(here, "fsharp-bench.json")
        "csharp-bench", Path.Combine(here, "csharp-bench.json")
        "acceptance", Path.Combine(here, "acceptance.json")
    ]

let jsonOptions = JsonSerializerOptions(WriteIndented = true)

let writeSet (path: string) (entries: JsonNode list) =
    let a = JsonArray(entries |> List.toArray)
    File.WriteAllText(path, a.ToJsonString jsonOptions + "\n")

let readSet (path: string) =
    JsonNode.Parse(File.ReadAllText path).AsArray() |> Seq.toList

let str (n: JsonNode) (name: string) =
    match n[name] with
    | null -> ""
    | v -> v.GetValue<string>()

let num (n: JsonNode) (name: string) =
    match n[name] with
    | null -> 0
    | v -> v.GetValue<int>()

let pos (n: JsonNode) (name: string) =
    {
        Line = num n[name] "line"
        Column = num n[name] "column"
    }

let posNode (p: Position) =
    JsonObject(
        dict
            [
                "line", JsonValue.Create p.Line :> JsonNode
                "column", JsonValue.Create p.Column
            ]
    )

/// A set entry's reports: path (from the repository's root), SHA-256 and the mutant's id in each.
let reportsOf (entry: JsonNode) =
    entry["reports"].AsArray()
    |> Seq.map (fun r -> str r "path", str r "sha256", str r "mutant", str r "status")
    |> Seq.toList

/// Reads each report once, checking its SHA-256 against the set's.
let reportCache () =
    let cache = Collections.Generic.Dictionary<string, Report>()

    fun (path: string, hash: string) ->
        match cache.TryGetValue path with
        | true, r -> r
        | _ ->
            let full = fromRoot path

            if not (File.Exists full) then
                failwithf "%s is missing (the acceptance reports are on the laptop only, under .vm-runs/)" path

            let actual = sha256 full

            if actual <> hash then
                failwithf "%s: SHA-256 %s, the set has %s" path actual hash

            let r = readReport full
            cache[path] <- r
            r

/// Writes a markdown table.
let table (header: string list) (rows: string list list) =
    let sb = StringBuilder()

    let line (cells: string list) =
        sb.AppendLine("| " + String.Join(" | ", cells) + " |") |> ignore

    line header
    line (header |> List.map (fun _ -> "---"))
    rows |> List.iter line
    sb.ToString()
