/// The console summary: a table of files, the score against the thresholds, and the survivors.
module Instar.Report.Summary

open System
open Instar.Config.Settings
open Instar.Report.Model
open Instar.Report.Metrics

/// The original text a mutant replaces, from its file's source: the first line of it when it spans several.
let original (source: string) (location: Location) =
    let lines = source.Split '\n'

    let line n =
        if n >= 1 && n <= lines.Length then
            lines[n - 1].TrimEnd '\r'
        else
            ""

    let first = line location.Start.Line
    let start = min (location.Start.Column - 1) first.Length |> max 0

    if location.End.Line = location.Start.Line then
        let length = min (location.End.Column - 1) first.Length - start |> max 0
        first.Substring(start, length)
    else
        first.Substring(start).TrimEnd() + " ..."

let private columns (partial: bool) =
    [
        "Score"
        "Killed"
        "Timeout"
        "Survived"
        "No cov."
        "Errors"
        "Ignored"
        // Only in a partial report.
        if partial then
            "Not run"
    ]

let private cells (partial: bool) (c: Counts) =
    [
        formatScore c
        string c.Killed
        string c.Timeout
        string c.Survived
        string c.NoCoverage
        string (invalid c)
        string c.Ignored
        if partial then
            string c.Pending
    ]

let private bandText (t: Thresholds) =
    function
    | High -> $"at or above the high threshold, {t.High}%%"
    | Low -> $"below the high threshold, {t.High}%%, and at or above the low, {t.Low}%%"
    | Danger -> $"below the low threshold, {t.Low}%%"

/// How many different reasons for not running mutants are listed.
let private reasonsShown = 5

/// What the mutants that weren't run would have needed, where that's dear: a budget leaves those for last, so a partial
/// score says least about them.
let private dearNotRun (report: Report) =
    let classes =
        mutants report
        |> List.filter (fun (_, m) -> m.Status = Pending)
        |> List.map (fun (_, m) -> m.Costs |> List.choose _.Class |> set)

    let count cost =
        classes |> List.filter (Set.contains cost) |> List.length

    [
        match count Fresh with
        | 0 -> ()
        | n -> $"  {n} of them need a test process of their own (code that runs once per process)."
        match count WarmWide with
        | 0 -> ()
        | n -> $"  {n} of them are reached by half of a suite's tests or more."
    ]

/// The summary's lines. At most `survivors` survivors are listed (all of them when None). With mutants that weren't run,
/// the score is said to be partial, and why they weren't is listed.
let lines (survivors: int option) (report: Report) : string list =
    let byFile =
        [ for KeyValue(path, file) in report.Files -> path, ofMutants file.Mutants ]

    let total = ofReport report
    let partial = isPartial report

    let rows =
        [
            yield "File" :: columns partial
            for path, c in byFile -> path :: cells partial c
            yield "All files" :: cells partial total
        ]

    let widths =
        rows
        |> List.transpose
        |> List.map (fun column -> column |> List.map String.length |> List.max)

    // The file column is left-aligned, the numbers right-aligned.
    let format (row: string list) =
        List.zip row widths
        |> List.mapi (fun i (cell, width) -> if i = 0 then cell.PadRight width else cell.PadLeft width)
        |> String.concat "  "
        |> _.TrimEnd()

    let rule = widths |> List.map (fun w -> String('-', w)) |> String.concat "  "

    let table =
        [ format rows.Head; rule ]
        @ (rows.Tail |> List.take byFile.Length |> List.map format)
        @ [ rule; format (List.last rows) ]

    // The score is of the mutants that ran: left out, as the schema's metrics do, and said so.
    let partly =
        if partial then
            $"; partial, as {total.Pending} of {Metrics.total total} mutants weren't run"
        else
            ""

    let soFar = survivedSoFar report

    // What the break threshold made of it; with mutants that survived so far, it judges another score than the one shown.
    let judged =
        let limit = report.Thresholds.Break

        [
            if soFar > 0 && limit > 0 then
                let counted =
                    if soFar = 1 then
                        "one mutant that has survived so far as a survivor"
                    else
                        $"{soFar} mutants that have survived so far as survivors"

                let judged = formatScore (forBreak report)

                if failsBreak report then
                    $"Counting the {counted}, it's {judged}, below the break threshold, {limit}%%: the run fails."
                else
                    $"Counting the {counted}, it's {judged}, not below the break threshold, {limit}%%."
            elif failsBreak report then
                $"The score is below the break threshold, {limit}%%: the run fails."
        ]

    let verdict =
        match band report.Thresholds total with
        | _ when isUntested report -> [ $"Mutation score: n/a{partly}: no mutant has been tested." ]
        | None ->
            [
                $"Mutation score: n/a. None of the {Metrics.total total} mutants got a verdict that counts towards the score{partly}."
                yield! judged
            ]
        | Some b ->
            [
                $"Mutation score: {formatScore total} ({detected total} of {valid total} detected{partly}), {bandText report.Thresholds b}."
                yield! judged
            ]

    let survived =
        [
            for path, m in mutants report do
                if m.Status = Survived then
                    let source = report.Files[path].Source
                    let replacement = m.Replacement |> Option.defaultValue "?"

                    $"  {path}:{m.Location.Start.Line}:{m.Location.Start.Column}  {m.MutatorName}: `{original source m.Location}` -> `{replacement}`"
        ]

    let pending =
        mutants report
        |> List.choose (fun (_, m) ->
            if m.Status = Pending then
                Some(m.StatusReason |> Option.defaultValue "not run")
            else
                None)

    let notRun =
        pending
        |> List.countBy (fun reason ->
            match reason.IndexOf(survivedOthers, StringComparison.Ordinal) with
            | -1 -> reason
            | i -> reason.Substring(0, i))
        |> List.sortByDescending snd

    let shown =
        match survivors with
        | Some n when survived.Length > n -> List.take (max 0 n) survived
        | _ -> survived

    [
        yield! table
        yield ""
        yield! verdict

        if not survived.IsEmpty then
            yield ""
            yield $"Survived ({survived.Length}):"
            yield! shown

            if shown.Length < survived.Length then
                yield $"  ... and {survived.Length - shown.Length} more: see the HTML report."

        if not notRun.IsEmpty then
            yield ""
            yield $"Not run ({total.Pending}):"

            for reason, count in List.truncate reasonsShown notRun do
                yield $"  {count}: {reason}"

            if notRun.Length > reasonsShown then
                yield $"  ... and {notRun.Length - reasonsShown} more reasons: see the HTML report."

            yield! dearNotRun report

            // One test project detecting a mutant settles it; surviving takes them all, so a partial score leans high.
            if soFar > 0 then
                yield
                    $"  {soFar} of them survived the tests that did run, and aren't in the score, which is likely too high."
    ]
