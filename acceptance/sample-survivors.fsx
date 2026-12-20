// Picks random survivors of a complete run for the audit by hand (M2 exit criterion 1), and writes a worksheet with what
// each one needs to be judged: the change as a diff in its context, the binding it's in, the tests that ran it, and a
// place for the verdict and its evidence.
//
//   dotnet fsi acceptance/sample-survivors.fsx <mutation-report.json> --out <worksheet.md> [--count <n>] [--seed <seed>]
//                                              [--only <verdict file>]
//
// `--only` samples only the survivors a verdict file lists, such as run.fsx's new-mutants.tsv (M6 exit criterion 4:
// the survivors of the new mutators).
//
// The choice is repeatable: survivors are ordered by a hash of the seed and their key (file, position, mutator and
// replacement), and the first n taken. So the same report and seed always give the same sample, whatever the mutants'
// ids or order, on any .NET; and when a later run moves a few verdicts, the rest of the sample stays. Default: 20, seed 1.
//
// Refuses the report of a partial, sampled or changed-code run, and a file that exists: it may hold an audit.

#load "reports.fsx"

open System
open System.IO
open System.Security.Cryptography
open System.Text
open System.Text.Json
open Reports

let usage () =
    eprintfn "usage: dotnet fsi acceptance/sample-survivors.fsx <mutation-report.json> --out <worksheet.md> [--count <n>] [--seed <seed>] [--only <verdict file>]"
    exit 2

let fail (message: string) =
    eprintfn "error: %s" message
    exit 2

let reportPath, options =
    match fsi.CommandLineArgs |> List.ofArray |> List.tail with
    | path :: rest when not (path.StartsWith "--") ->
        let rec pairs acc =
            function
            | (key: string) :: value :: rest when List.contains key [ "--out"; "--count"; "--seed"; "--only" ] -> pairs (Map.add key value acc) rest
            | [] -> acc
            | _ -> usage ()

        path, pairs Map.empty rest
    | _ -> usage ()

let number (name: string) (standard: int) =
    match options.TryFind name with
    | None -> standard
    | Some v ->
        match Int32.TryParse v with
        | true, n when n >= 1 -> n
        | _ -> usage ()

let count, seed = number "--count" 20, number "--seed" 1
let out = options.TryFind "--out" |> Option.defaultWith usage

if not (File.Exists reportPath) then
    fail $"no file {reportPath}"

if File.Exists out then
    fail $"{out} exists, and may hold an audit: move it or choose another file"

/// What the worksheet takes from the report beside its mutants: the sources, and each test's project and name by id.
let problems, all, sources, tests =
    withReport reportPath (fun report ->
        incomplete report,
        mutants report,
        Map [ for f in report.GetProperty("files").EnumerateObject() -> f.Name, f.Value.GetProperty("source").GetString() ],
        Map
            [
                match report.TryGetProperty "testFiles" with
                | true, files ->
                    for project in files.EnumerateObject() do
                        for t in project.Value.GetProperty("tests").EnumerateArray() ->
                            t.GetProperty("id").GetString(), (Path.GetFileNameWithoutExtension project.Name, t.GetProperty("name").GetString())
                | _ -> ()
            ])

if not problems.IsEmpty then
    fail $"""these survivors aren't a complete run's: {String.concat "; " problems}"""

/// The keys `--only` keeps, if given.
let only =
    options.TryFind "--only"
    |> Option.map (fun path ->
        if not (File.Exists path) then
            fail $"no file {path}"

        match readVerdicts path with
        | Ok rows -> rows |> List.map fst |> Set.ofList
        | Error e -> fail e)

let survivors =
    all
    |> List.filter (fun m -> m.Status = "Survived" && only |> Option.forall (fun keys -> keys.Contains(key m)))

let rank (m: Mutant) =
    SHA256.HashData(Encoding.UTF8.GetBytes $"{seed}\t{key m}") |> Convert.ToHexString

let sample =
    survivors
    |> List.sortBy rank
    |> List.truncate count
    |> List.sortBy (fun m -> m.File, m.Start, m.End, m.Mutator, m.Replacement)

if sample.IsEmpty then
    fail "the run has no survivors"

// ---------- the worksheet ----------

/// Text as Markdown code on one line, whatever backticks and line breaks are in it.
let code (s: string) =
    let s = s.Replace("\r", "").Replace("\n", "⏎")

    let longest =
        RegularExpressions.Regex.Matches(s, "`+") |> Seq.map _.Length |> Seq.fold max 0

    let fence = String('`', longest + 1)
    let pad = if longest > 0 || s = "" then " " else ""
    $"{fence}{pad}{s}{pad}{fence}"

/// The lines a mutant changes, before and after, with the lines around them, as a diff.
let diff (m: Mutant) =
    let lines = sources[m.File].Replace("\r\n", "\n").Split '\n'
    let around = 6
    let (startLine, startColumn), (endLine, endColumn) = m.Start, m.End
    let before = lines[startLine - 1 .. endLine - 1]
    let head = before[0].Substring(0, startColumn - 1)
    let tail = (Array.last before).Substring(endColumn - 1)

    let original =
        let joined = String.concat "\n" before
        joined.Substring(head.Length, joined.Length - head.Length - tail.Length)

    original,
    [
        for l in lines[max 0 (startLine - 1 - around) .. startLine - 2] -> " " + l
        for l in before -> "-" + l
        for l in (head + m.Replacement + tail).Replace("\r\n", "\n").Split '\n' -> "+" + l
        for l in lines[endLine .. min (lines.Length - 1) (endLine - 1 + around)] -> " " + l
    ]

/// The tests that reach a mutant, by project, at most so many named: a survivor passed all of them.
let reaching (m: Mutant) =
    let named = 8

    m.CoveredBy
    |> List.choose tests.TryFind
    |> List.groupBy fst
    |> List.map (fun (project, of') ->
        let names = of' |> List.map snd
        let shown = names |> List.truncate named |> List.map code |> String.concat ", "
        let more = if names.Length > named then $", and {names.Length - named} more" else ""
        $"{project}, {names.Length}: {shown}{more}")

let entry (number: int) (m: Mutant) =
    let original, change = diff m
    let line, column = m.Start

    [
        ""
        $"## {number}. #{m.Id} `{m.File}:{line}:{column}`"
        ""
        $"- **Change:** {m.Mutator}, {code original} → {code m.Replacement}"
        if m.Binding <> "" then
            $"- **In:** {code m.Binding}"
        $"- **Ran:** {m.Reason}"
        for r in reaching m do
            $"- **Tests that reach it:** {r}"
        ""
        "```diff"
        yield! change
        "```"
        ""
        "- **Verdict:** TODO (real gap, equivalent or tool error)"
        "- **Evidence:** TODO"
    ]

let ids = sample |> List.map _.Id |> String.concat " "

let header =
    [
        "# Survivor audit: TODO"
        ""
        $"- **Run:** `{Path.GetFullPath reportPath}`"
        $"- **Sample:** {sample.Length} of {survivors.Length} survivors, drawn by `acceptance/sample-survivors.fsx` with seed {seed}"
        $"- **Ids:** {ids}"
        ""
        "Each survivor gets one verdict:"
        ""
        "- **Real gap:** a test could kill it. Shown by a probe through the public API: the same calls, with and without the"
        "  mutant, give different results (`acceptance/run-probe.sh`, on the run's own instrumented build)."
        "- **Equivalent:** no test can. Argued from the code, naming what makes it so; a probe that shows no difference"
        "  isn't an argument."
        "- **Tool error:** the tests do kill it, or the mutant isn't the change reported. Each is a bug to fix before the"
        "  run can be a reference."
    ]

let text = String.concat "\n" (header @ (sample |> List.mapi (fun i m -> entry (i + 1) m) |> List.concat)) + "\n"
File.WriteAllText(out, text)
printfn "%d of %d survivors -> %s" sample.Length survivors.Length out
