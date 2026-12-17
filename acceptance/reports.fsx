/// Reads Instar's (and the trial's) mutation reports and the acceptance suite's verdict files: shared by run.fsx,
/// extract-expected.fsx and sample-survivors.fsx through #load.
///
/// A mutant is identified by its key (file, start, end, mutator, replacement), not by its id: ids depend on the order in
/// which a generator numbers mutants, and the product generator may number them differently from the PoC.
module Reports

open System
open System.IO
open System.Text.Json

type Mutant =
    {
        Id: string
        File: string
        /// Line and column, 1-based; the end is the first position after the mutated code.
        Start: int * int
        End: int * int
        Mutator: string
        Replacement: string
        Status: string
        /// The report's `statusReason`, or "".
        Reason: string
        /// The enclosing binding, or "".
        Binding: string
        /// Ids of the tests that reach it, as `testFiles` lists them.
        CoveredBy: string list
    }

/// Tabs, newlines and backslashes in replacements, escaped for a verdict file's line.
let escape (s: string) =
    s.Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\n", "\\n").Replace("\r", "\\r")

let private textOf (e: JsonElement) (name: string) =
    match e.TryGetProperty name with
    | true, v when v.ValueKind = JsonValueKind.String -> v.GetString()
    | _ -> ""

let private position (p: JsonElement) =
    p.GetProperty("line").GetInt32(), p.GetProperty("column").GetInt32()

/// Every mutant of a report, in source order.
let mutants (report: JsonElement) =
    [
        for file in report.GetProperty("files").EnumerateObject() do
            for m in file.Value.GetProperty("mutants").EnumerateArray() ->
                let location = m.GetProperty "location"

                {
                    Id = textOf m "id"
                    File = file.Name
                    Start = position (location.GetProperty "start")
                    End = position (location.GetProperty "end")
                    Mutator = m.GetProperty("mutatorName").GetString()
                    Replacement = textOf m "replacement"
                    Status = m.GetProperty("status").GetString()
                    Reason = textOf m "statusReason"
                    Binding =
                        match m.TryGetProperty "instar" with
                        | true, own -> textOf own "binding"
                        | _ -> ""
                    CoveredBy =
                        match m.TryGetProperty "coveredBy" with
                        | true, tests -> [ for t in tests.EnumerateArray() -> t.GetString() ]
                        | _ -> []
                }
    ]
    |> List.sortBy (fun m -> m.File, m.Start, m.End, m.Mutator, escape m.Replacement)

/// Reads a report file with `f`, whose result mustn't refer to the document.
let withReport (path: string) (f: JsonElement -> 'a) =
    use doc = JsonDocument.Parse(File.ReadAllText path)
    f doc.RootElement

/// The mutant's key: its line in a verdict file without the status.
let key (m: Mutant) =
    let at (line: int, column: int) = $"{line}:{column}"
    String.concat "\t" [ m.File; at m.Start; at m.End; m.Mutator; escape m.Replacement ]

/// Keys listed more than once.
let duplicates (rows: (string * string) list) =
    rows |> List.countBy fst |> List.filter (fun (_, n) -> n > 1) |> List.map fst

/// A verdict file's rows, (key, status), after its header; the error names a line without a tab.
let readVerdicts (path: string) =
    let rows = File.ReadAllLines path |> Array.skip 1 |> Array.filter (fun l -> l <> "") |> List.ofArray

    match rows |> List.tryFind (fun l -> not (l.Contains '\t')) with
    | Some l -> Error $"a line of {Path.GetFileName path} has no tab: {l}"
    | None ->
        Ok(
            rows
            |> List.map (fun l ->
                let cut = l.LastIndexOf '\t'
                l.Substring(0, cut), l.Substring(cut + 1))
        )

/// Writes a verdict file: the header, then one line per (key, status), in the order given.
let writeVerdicts (path: string) (rows: (string * string) list) =
    File.WriteAllLines(path, "file\tstart\tend\tmutator\treplacement\tstatus" :: (rows |> List.map (fun (k, s) -> $"{k}\t{s}")))

/// Why a report's verdicts aren't those of a complete run (`instar run --full`, no sample, ended by itself): empty when
/// they are.
let incomplete (report: JsonElement) =
    let config = report.GetProperty "config"
    let has (name: string) = config.TryGetProperty name |> fst

    [
        match config.TryGetProperty "full" with
        | true, full when full.ValueKind = JsonValueKind.True -> ()
        | _ -> "it isn't of a --full run"
        if has "samplePerClass" || has "sample" then
            "it's of a sample"
        match report.TryGetProperty "instar" with
        | true, own when fst (own.TryGetProperty "partial") -> "it's partial: the run was stopped before its end"
        | _ -> ()
    ]

let counts (statuses: string list) =
    statuses |> List.countBy id |> List.sortBy fst |> List.map (fun (s, n) -> $"{s} {n}") |> String.concat ", "
