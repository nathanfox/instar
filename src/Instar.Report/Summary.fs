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

let private columns =
    [ "Score"; "Killed"; "Timeout"; "Survived"; "No cov."; "Errors"; "Ignored" ]

let private cells (c: Counts) =
    [
        formatScore c
        string c.Killed
        string c.Timeout
        string c.Survived
        string c.NoCoverage
        string (invalid c)
        string (c.Ignored + c.Pending)
    ]

let private bandText (t: Thresholds) =
    function
    | High -> $"at or above the high threshold, {t.High}%%"
    | Low -> $"below the high threshold, {t.High}%%, and at or above the low, {t.Low}%%"
    | Danger -> $"below the low threshold, {t.Low}%%"

/// The summary's lines. At most `survivors` survivors are listed (all of them when None).
let lines (survivors: int option) (report: Report) : string list =
    let byFile =
        [ for KeyValue(path, file) in report.Files -> path, ofMutants file.Mutants ]

    let total = ofReport report

    let rows =
        [
            yield "File" :: columns
            for path, c in byFile -> path :: cells c
            yield "All files" :: cells total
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

    let verdict =
        match band report.Thresholds total with
        | None ->
            [
                $"Mutation score: n/a. None of the {Metrics.total total} mutants got a verdict that counts towards the score."
            ]
        | Some b ->
            [
                $"Mutation score: {formatScore total} ({detected total} of {valid total} detected), {bandText report.Thresholds b}."
                if belowBreak report.Thresholds total then
                    $"The score is below the break threshold, {report.Thresholds.Break}%%: the run fails."
            ]

    let survived =
        [
            for path, m in mutants report do
                if m.Status = Survived then
                    let source = report.Files[path].Source
                    let replacement = m.Replacement |> Option.defaultValue "?"

                    $"  {path}:{m.Location.Start.Line}:{m.Location.Start.Column}  {m.MutatorName}: `{original source m.Location}` -> `{replacement}`"
        ]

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
    ]
