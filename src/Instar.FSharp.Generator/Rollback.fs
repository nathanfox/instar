/// Rollback: mapping the instrumented build's compile errors back to the sites that caused them, so those sites can be
/// dropped (rendered as the original code) and the build retried.
module Instar.FSharp.Generator.Rollback

open System
open System.Collections.Generic
open System.IO
open System.Text.RegularExpressions
open Instar.FSharp.Generator.Generation

/// An error from the build output.
type CompileError =
    {
        /// The file, or the tool (`MSBUILD`), or "" when the line names neither.
        File: string
        /// 0 when the error has no position.
        Line: int
        /// 1-based, as the compiler reports it; 0 when the error has no position.
        Column: int
        /// `FS0001` for the F# compiler; other tools' codes (`MSB3021`, `NU1101`, `CS0246`) can't map to a site.
        Code: string
        Message: string
    }

// `path(line,col): error FS0001: message [project]`, as MSBuild prints the F# compiler's errors (also with a range
// `(line,col,endLine,endCol)`), and other tools' errors, with or without a file: `x.fsproj : error NU1101: ...`.
let private errorPattern =
    Regex(
        @"^\s*(?:(?<file>.+?)(?:\((?<line>\d+),(?<col>\d+)(?:,\d+,\d+)?\))?\s*:\s*)?error (?<code>[A-Za-z]+\d+)\s*:\s*(?<msg>.*?)(\s+\[[^\]]*\])?\s*$",
        RegexOptions.Compiled
    )

/// The errors in build output lines, each once (MSBuild repeats them in its summary).
let parse (lines: string seq) =
    lines
    |> Seq.choose (fun l ->
        let m = errorPattern.Match l

        if m.Success then
            Some
                {
                    File = m.Groups["file"].Value.Trim()
                    Line =
                        if m.Groups["line"].Success then
                            int m.Groups["line"].Value
                        else
                            0
                    Column =
                        if m.Groups["col"].Success then
                            int m.Groups["col"].Value
                        else
                            0
                    Code = m.Groups["code"].Value
                    Message = m.Groups["msg"].Value
                }
        else
            None)
    |> Seq.distinct
    |> List.ofSeq

/// The sites the errors map to, and the errors that map to none.
type Mapping =
    {
        Sites: int list
        /// The first error that maps to each of the sites.
        Causes: Map<int, CompileError>
        Unmapped: CompileError list
    }

let private operatorChars = "!%&*+-./<=>?@^|~"
let private switchId = Regex(@"instarOn (\d+)", RegexOptions.Compiled)
let private quoted = Regex(@"'([^' ]+)'", RegexOptions.Compiled)

let private token =
    Regex(@"[A-Za-z_][\w']*|[!%&*+\-./<=>?@^|~]+", RegexOptions.Compiled)

/// Maps compile errors to the live sites of a generation:
///   - an error in an operator module maps to the site whose switch is on the failing line (its first `instarOn`);
///   - an error in an instrumented file maps to the site whose marker is nearest the error's column on its line;
///   - any other error (in a file without sites, or another project) can come from an inline function whose mutated
///     code changed its constraints: it maps to every site of each inline function that the message names (a caller in
///     another assembly: "The type 'string' does not support the operator 'addGeneric'"; PoC 2 also matched a generic
///     site's enclosing binding there) or that the error's line uses (a caller in the same project, where the message
///     names only the operator: "... the operator '-'"). The line is matched by name alone, so a qualified `List.map`
///     also matches an inline `map` of the user's: at worst a few extra sites are dropped, where no match at all
///     would leave the build failing.
/// Errors from other tools than the F# compiler map to no site. Source lines of files that weren't instrumented are read
/// from disk.
/// `ignoreCase` follows the file system, for matching the error's path with the generated files'.
let map (ignoreCase: bool) (generation: Generation) (errors: CompileError list) =
    let comparer =
        if ignoreCase then
            StringComparer.OrdinalIgnoreCase
        else
            StringComparer.Ordinal

    let key (path: string) =
        try
            Path.GetFullPath path
        with _ ->
            path

    let lines (text: string) =
        text.Split('\n') |> Array.map (fun l -> l.TrimEnd '\r')

    let lineOf (text: string[]) (line: int) =
        if line >= 1 && line <= text.Length then
            text[line - 1]
        else
            ""

    let modules = Dictionary<string, string[]>(comparer)

    for m in generation.OperatorModules do
        modules[key m.Path] <- lines m.Text

    let live = generation.Sites |> List.filter (fun s -> not s.Dropped)

    let instrumented = Dictionary<string, string[] * NumberedSite list>(comparer)

    for f in generation.Files do
        let sites =
            live
            |> List.filter (fun s -> s.Project = f.Project && comparer.Equals(s.File, f.Source))

        instrumented[key f.Path] <- (lines f.Text, sites)

    let nearestMarker (text: string) (column: int) (sites: NumberedSite list) =
        let col = column - 1

        // Where the marker occurs in the text, in order.
        let occurrences (marker: string) =
            0
            |> List.unfold (fun from ->
                match text.IndexOf(marker, from, StringComparison.Ordinal) with
                | -1 -> None
                | i -> Some(i, i + 1))

        [
            for s in sites do
                for i in occurrences s.Marker do
                    // `+.!` mustn't match the start of `+.!%`; markers ending in a space can't run on.
                    let end' = i + s.Marker.Length

                    if
                        end' >= text.Length
                        || s.Marker.EndsWith ' '
                        || not (operatorChars.Contains text[end'])
                    then
                        yield abs (i - col), s.Id
        ]
        |> List.sortBy fst
        |> List.tryHead
        |> Option.map snd

    let sources = Dictionary<string, string[]>(comparer)

    let sourceLine (file: string) (line: int) =
        match instrumented.TryGetValue(key file) with
        | true, (text, _) -> lineOf text line
        | _ ->
            match sources.TryGetValue(key file) with
            | true, text -> lineOf text line
            | _ ->
                let text =
                    try
                        lines (File.ReadAllText file)
                    with _ ->
                        [||]

                sources[key file] <- text
                lineOf text line

    let viaInline (e: CompileError) =
        let named = quoted.Matches e.Message |> Seq.map (fun g -> g.Groups[1].Value) |> set

        // The identifiers and operators the error's line uses (`Ops.addGeneric` gives `Ops` and `addGeneric`).
        let used = token.Matches(sourceLine e.File e.Line) |> Seq.map _.Value |> set

        live
        |> List.filter (fun s ->
            (s.Site.Generic && named.Contains s.Site.Enclosing)
            || (s.Site.InlineFunction
                |> Option.exists (fun n -> named.Contains n || used.Contains n)))
        |> List.map _.Id

    let causes = SortedDictionary<int, CompileError>()
    let unmapped = ResizeArray<CompileError>()

    for e in
        errors
        |> List.filter (fun e -> not (e.Code.StartsWith("FS", StringComparison.Ordinal))) do
        unmapped.Add e

    for e in
        errors
        |> List.filter (fun e -> e.Code.StartsWith("FS", StringComparison.Ordinal)) do
        let direct =
            match modules.TryGetValue(key e.File) with
            | true, text ->
                let m = switchId.Match(lineOf text e.Line)
                if m.Success then Some(int m.Groups[1].Value) else None
            | _ ->
                match instrumented.TryGetValue(key e.File) with
                | true, (text, sites) -> nearestMarker (lineOf text e.Line) e.Column sites
                | _ -> None

        match direct with
        | Some id -> causes.TryAdd(id, e) |> ignore
        | None ->
            match viaInline e with
            | [] -> unmapped.Add e
            | ids ->
                for id in ids do
                    causes.TryAdd(id, e) |> ignore

    {
        Sites = List.ofSeq causes.Keys
        Causes = causes |> Seq.map (|KeyValue|) |> Map.ofSeq
        Unmapped = List.ofSeq unmapped
    }
