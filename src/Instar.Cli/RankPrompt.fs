/// The survivors `instar rank` asks about, and the prompt for each (M4 decision D4): the survivor's source file whole
/// with line numbers (beyond 64 KB, the mutant's lines with 200 lines either side), the mutant as its changed lines
/// before and after, how it ran (`statusReason`), the covering tests' names (the first 50) and excerpts of those tests
/// (up to 16 KB, in test order). C# excerpts come from the Stryker.NET report's `testFiles`, each covering test's
/// source at its location. F# excerpts come from the covering test projects' source files, found by each test's name
/// and then by the mutant's binding name, 4 lines either side, merged (PoC 4's search, as M4 T1's
/// `tools/rank-eval/prompts.fsx` measured it). Users' comments are kept.
module Instar.Cli.RankPrompt

open System
open System.Collections.Generic
open System.IO
open System.Text
open System.Text.RegularExpressions
open Instar.Ai
open Instar.Report
open Instar.Report.Model
open Instar.Report.Read
open Instar.Report.Combine

/// Recorded with every verdict beside the system prompt's version: changes whenever the prompt's layout or limits do.
let version = 1

/// The file whole up to this size; beyond it, a window around the mutant (D4).
let fileLimit = 64 * 1024

/// The window's lines either side of the mutant's, for a file over the limit.
let windowLines = 200

/// The test excerpts' limit (D4).
let excerptLimit = 16 * 1024

/// Lines either side of each place an F# test is found.
let excerptContext = 4

/// The covering tests named, and searched for (D4).
let maxTestNames = 50

let private utf8 = UTF8Encoding(false)
let private size (s: string) = utf8.GetByteCount s

// ---------------------------------------------------------------- the survivors

/// A test that reaches a survivor, as a report lists it.
type CoveringTest =
    {
        Name: string
        /// Its `testFiles` key: a test file (Stryker.NET) or a test project (Instar), as the report gives it.
        Group: string
        /// The report that lists it.
        Report: InputReport
        Test: InputTest
        /// The test file's source (Stryker.NET), if the report has it.
        Source: string option
    }

/// A survivor of the combined reports.
type Survivor =
    {
        File: CombinedFile
        Mutant: CombinedMutant
        /// The first report where it survived.
        Report: InputReport
        /// Its id in that report.
        Id: string
        /// The file's full path: as the report gives it when absolute (Stryker.NET), else under the report's project
        /// root (Instar), else under the working folder.
        FullPath: string
        /// Its `statusReason` in that report.
        StatusReason: string option
        /// Instar's `instar.binding`: the function, value or member it's in, from the first report that names it.
        Binding: string option
        /// Its covering tests, from every report where it survived, in the order they list them, each once.
        Tests: CoveringTest list
    }

/// A path as messages show it: relative to the working folder when under it (D5), with `/`.
let shown (workingDirectory: string) (path: string) =
    let relative = Path.GetRelativePath(workingDirectory, path)

    if
        relative = ".."
        || relative.StartsWith("../")
        || relative.StartsWith("..\\")
        || Path.IsPathRooted relative
    then
        path.Replace('\\', '/')
    else
        relative.Replace('\\', '/')

let private fullPath (workingDirectory: string) (report: InputReport) (path: string) =
    if Path.IsPathRooted path then
        Path.GetFullPath path
    else
        Path.GetFullPath(Path.Combine(report.ProjectRoot |> Option.defaultValue workingDirectory, path))

/// The tests a report's mutant is covered by, by its `coveredBy` ids, in that order.
let private coveringTests (report: InputReport) (mutant: InputMutant) =
    let byId =
        report.TestFiles
        |> Map.toSeq
        |> Seq.collect (fun (group, f) -> f.Tests |> Seq.map (fun t -> t.Id, (group, f, t)))
        |> Seq.distinctBy fst
        |> dict

    mutant.CoveredBy
    |> Option.defaultValue []
    |> List.choose (fun id ->
        match byId.TryGetValue id with
        | true, (group, f, t) ->
            Some
                {
                    Name = t.Name
                    Group = group
                    Report = report
                    Test = t
                    Source = f.Source
                }
        | _ -> None)

/// The survivors, in report order (D7): by the path as messages show it, then line and column.
let survivors (workingDirectory: string) (combined: Combined) =
    Combine.survivors combined
    |> List.map (fun (file, m) ->
        let survivedIn =
            match m.From |> List.filter (fun (_, i) -> i.Status = Survived) with
            | [] -> m.From
            | some -> some

        let report, mutant = List.head survivedIn
        let full = fullPath workingDirectory report file.Path

        {
            File = file
            Mutant = m
            Report = report
            Id = mutant.Id
            FullPath = full
            StatusReason = mutant.StatusReason
            Binding = survivedIn |> List.tryPick (fun (_, i) -> i.Binding)
            Tests =
                survivedIn
                |> List.collect (fun (r, i) -> coveringTests r i)
                |> List.distinctBy (fun t -> t.Group, t.Name, t.Test.Start)
        })
    |> List.sortBy (fun s ->
        shown workingDirectory s.FullPath, s.Mutant.Key.Start.Line, s.Mutant.Key.Start.Column, s.Mutant.Key.Mutator)

// ---------------------------------------------------------------- text

let languageOf (language: string) =
    match language.ToLowerInvariant() with
    | "fsharp"
    | "fs"
    | "f#" -> Some SystemPrompt.FSharp
    | "csharp"
    | "cs"
    | "c#" -> Some SystemPrompt.CSharp
    | _ -> None

/// A file's lines, without the empty one after its final line end.
let lines (text: string) =
    let all = text.Replace("\r\n", "\n").Split('\n')

    if all.Length > 1 && Array.last all = "" then
        all[.. all.Length - 2]
    else
        all

let private numbered (from: int) (ls: string array) =
    ls
    |> Array.mapi (fun i l -> sprintf "%4d  %s" (from + i) l)
    |> String.concat "\n"

/// Lines without their common indentation.
let private dedent (ls: string array) =
    let indent =
        match ls |> Array.filter (fun l -> l.Trim() <> "") with
        | [||] -> 0
        | some -> some |> Array.map (fun l -> l.Length - l.TrimStart().Length) |> Array.min

    ls
    |> Array.map (fun l ->
        if l.Length >= indent then
            l.Substring indent
        else
            l.TrimStart())

/// Whether a mutant's location lies within its file's lines.
let private within (source: string array) (key: Key) =
    let start, finish = key.Start, key.End

    start.Line >= 1
    && finish.Line <= source.Length
    && finish.Line >= start.Line
    && start.Column >= 1
    && start.Column - 1 <= source[start.Line - 1].Length

/// The mutant's lines before and after the change; None when its location is outside the file.
let changedLines (source: string array) (key: Key) (replacement: string) =
    if not (within source key) then
        None
    else
        let start, finish = key.Start, key.End
        let before = source[start.Line - 1 .. finish.Line - 1]
        let prefix = source[start.Line - 1].Substring(0, start.Column - 1)
        let last = source[finish.Line - 1]
        let suffix = last.Substring(min last.Length (max 0 (finish.Column - 1)))
        Some(before, lines (prefix + replacement + suffix))

/// The text the mutant replaces; None when its location is outside the file.
let original (source: string array) (key: Key) =
    if not (within source key) then
        None
    else
        let s, e = key.Start.Line - 1, key.End.Line - 1
        let from = key.Start.Column - 1
        let clip (line: string) (column: int) = min line.Length (max 0 column)

        if s = e then
            let line = source[s]
            let a = clip line from
            Some(line.Substring(a, max 0 (clip line (key.End.Column - 1) - a)))
        else
            Some(
                [
                    source[s].Substring(clip source[s] from)
                    yield! source[s + 1 .. e - 1]
                    source[e].Substring(0, clip source[e] (key.End.Column - 1))
                ]
                |> String.concat "\n"
            )

// ---------------------------------------------------------------- how files are named

/// Names files in prompts, never by a full path, which would carry the machine's folders and the user's name:
/// relative to the repository's root when under it; else as an Instar report names it (relative to its project root);
/// else relative to the folder all the reports' absolute paths share (Stryker.NET's are absolute, and its project
/// root is the mutated project's folder, which its test files aren't under); else by the file's name alone.
type Naming =
    {
        Repository: string
        /// The folder the reports' absolute paths share, unless it is the file system's root or holds the user's home.
        Shared: string option
    }

let private under (root: string) (full: string) =
    let relative = Path.GetRelativePath(root, full)

    if
        relative = "."
        || relative = ".."
        || relative.StartsWith "../"
        || relative.StartsWith "..\\"
        || Path.IsPathRooted relative
    then
        None
    else
        Some(relative.Replace('\\', '/'))

/// The folder every path is in, or None.
let private sharedFolder (paths: string list) =
    let parts (p: string) =
        (Path.GetDirectoryName(p: string) |> Option.ofObj |> Option.defaultValue "").Replace('\\', '/').Split('/')

    match paths |> List.map parts with
    | [] -> None
    | first :: rest ->
        let common =
            rest
            |> List.fold
                (fun (acc: string array) p ->
                    let n = Seq.zip acc p |> Seq.takeWhile (fun (a, b) -> a = b) |> Seq.length

                    acc[.. n - 1])
                first

        let folder = String.Join("/", common)
        let home = Environment.GetFolderPath Environment.SpecialFolder.UserProfile

        let holdsHome =
            not (String.IsNullOrEmpty home)
            && (Path.GetFullPath home).Replace('\\', '/').TrimEnd('/') + "/"
               |> fun h -> h.StartsWith(folder.TrimEnd('/') + "/")

        // Two parts at least ("/work"), so a root such as "/" or "C:" never counts.
        if common |> Array.filter (fun p -> p <> "") |> Array.length < 2 || holdsHome then
            None
        else
            Some folder

/// The naming for a ranking's reports.
let naming (repository: string) (combined: Combined) =
    let absolute =
        combined.Reports
        |> List.collect (fun r -> (r.Files |> Map.keys |> List.ofSeq) @ (r.TestFiles |> Map.keys |> List.ofSeq))
        |> List.filter Path.IsPathRooted

    {
        Repository = repository
        Shared = sharedFolder absolute
    }

/// The name a prompt gives a file: its full path, and the path its report gives it when relative.
let nameOf (n: Naming) (full: string) (asGiven: string option) =
    under n.Repository full
    |> Option.orElse (
        match asGiven with
        | Some g when not (Path.IsPathRooted g) -> Some(g.Replace('\\', '/'))
        | _ -> None
    )
    |> Option.orElse (n.Shared |> Option.bind (fun s -> under s full))
    |> Option.defaultValue (Path.GetFileName full)

// ---------------------------------------------------------------- F#: finding tests in their sources

type private TestFile =
    {
        /// Its full path, for `maySend` and `Prompt.Files`.
        Full: string
        /// Its name in prompts.
        Name: string
        Lines: string array
    }

/// A test project's F# sources, indexed: where each word, quoted string or backticked name occurs, as (file, line).
type private Index =
    {
        Key: string
        Files: TestFile array
        Quoted: Dictionary<string, ResizeArray<int * int>>
        Backticked: Dictionary<string, ResizeArray<int * int>>
        /// Words on lines that define something (let, member, and, override, abstract, static, default).
        Defined: Dictionary<string, ResizeArray<int * int>>
        Words: Dictionary<string, ResizeArray<int * int>>
        /// Some of its files are in ai.exclude, so they aren't searched.
        Excluded: bool
    }

let private quotedRx = Regex("\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.Compiled)
let private backtickRx = Regex("``(.+?)``", RegexOptions.Compiled)
let private wordRx = Regex(@"[A-Za-z_][\w']*", RegexOptions.Compiled)

/// A line that defines something: after any attributes, it starts with one of these keywords. Its words up to the
/// first `=` or quote are what it may define.
let private definitionRx =
    Regex(@"^\s*(\[<.*?>\]\s*)*(let|member|and|override|abstract|static|default)\b([^=""]*)", RegexOptions.Compiled)

let private compileRx =
    Regex("<Compile Include=\"([^\"]+)\"", RegexOptions.Compiled)

let private index (key: string) (excluded: bool) (files: TestFile array) =
    let make () =
        Dictionary<string, ResizeArray<int * int>>()

    let quoted, backticked, defined, words = make (), make (), make (), make ()

    let add (d: Dictionary<string, ResizeArray<int * int>>) (k: string) at =
        match d.TryGetValue k with
        | true, l -> l.Add at
        | _ -> d[k] <- ResizeArray [ at ]

    files
    |> Array.iteri (fun fi f ->
        f.Lines
        |> Array.iteri (fun li l ->
            for m in quotedRx.Matches l do
                add quoted m.Groups[1].Value (fi, li)

            for m in backtickRx.Matches l do
                add backticked m.Groups[1].Value (fi, li)

            for m in wordRx.Matches l do
                add words m.Value (fi, li)

            let d = definitionRx.Match l

            if d.Success then
                for m in wordRx.Matches(d.Groups[3].Value) do
                    add defined m.Value (fi, li)))

    {
        Key = key
        Files = files
        Quoted = quoted
        Backticked = backticked
        Defined = defined
        Words = words
        Excluded = excluded
    }

let private lookup (d: Dictionary<string, ResizeArray<int * int>>) (k: string) =
    match d.TryGetValue k with
    | true, l -> List.ofSeq l
    | _ -> []

let private identifierRx = Regex(@"^[A-Za-z_][\w']*$")

/// Where a candidate (part of a test's name) is written as a test's name: a string, a backticked name, or a defined
/// identifier.
let private occurrences (ix: Index) (candidate: string) =
    lookup ix.Quoted candidate
    @ lookup ix.Backticked candidate
    @ (if identifierRx.IsMatch candidate then
           lookup ix.Defined candidate
       else
           [])
    |> List.distinct

let private separators = [| '.'; '+'; '/' |]

/// A test's name as the framework reports it joins its containers' names (namespace, module, class, Expecto's
/// testList) with dots, `+` or `/`, and a theory's arguments in parentheses. The candidates are its suffixes after
/// each separator, shortest first, then the same without a trailing argument list.
let private candidates (name: string) =
    let name = name.Trim()

    let suffixes =
        name
        :: [
            for i in 0 .. name.Length - 1 do
                if Array.contains name[i] separators then
                    yield name.Substring(i + 1)
        ]
        |> List.filter (fun c -> c.Length >= 3 && Seq.exists Char.IsLetter c)
        |> List.distinct
        |> List.sortBy String.length

    let withoutArguments =
        suffixes
        |> List.choose (fun c ->
            let i = c.IndexOf '('

            if i > 0 && c.EndsWith ")" then
                Some(c.Substring(0, i).TrimEnd())
            else
                None)
        |> List.filter (fun c -> c.Length >= 3)

    List.distinct (suffixes @ withoutArguments)

/// Finds a test by its name: the first candidate written somewhere; among its places, the one with most of the name's
/// other parts (containers) written above it in the same file, then the one whose nearest container is closest above.
let private findTest (ix: Index) (name: string) =
    let rec tryCandidates =
        function
        | [] -> None
        | (c: string) :: rest ->
            match occurrences ix c with
            | [] -> tryCandidates rest
            | places ->
                let prefix = name.Substring(0, max 0 (name.LastIndexOf c))

                let parts =
                    prefix.Split(separators, StringSplitOptions.RemoveEmptyEntries)
                    |> Array.map (fun p -> p.Trim())
                    |> Array.filter (fun p -> p.Length >= 3)

                let written (part: string) =
                    lookup ix.Quoted part @ lookup ix.Backticked part @ lookup ix.Words part

                let above (fi, li) (part: string) =
                    written part |> List.exists (fun (f, l) -> f = fi && l <= li)

                let distance (fi, li) =
                    match Array.tryLast parts with
                    | None -> 0
                    | Some part ->
                        match
                            written part
                            |> List.filter (fun (f, l) -> f = fi && l <= li)
                            |> List.map (fun (_, l) -> li - l)
                        with
                        | [] -> Int32.MaxValue
                        | ds -> List.min ds

                places
                |> List.minBy (fun p -> -(parts |> Array.filter (above p) |> Array.length), distance p)
                |> Some

    tryCandidates (candidates name)

/// The words of a binding's name worth searching for: `(|DivisibleBy|_|)` is searched as DivisibleBy.
let private bindingWords (binding: string) =
    [ for m in wordRx.Matches binding -> m.Value ]
    |> List.filter (fun w -> w.Length >= 3 && w <> "op_Implicit")

// ---------------------------------------------------------------- excerpts

/// One excerpt window: a test file and the first and last lines shown, 0-based.
type private Window =
    {
        /// The file's identity, for merging windows.
        File: string
        /// Its full path.
        Full: string
        /// Its name in the prompt.
        Name: string
        Lines: string array
        From: int
        To: int
    }

/// Overlapping or adjacent ranges of one file, merged.
let private merge (ranges: (int * int) list) =
    ranges
    |> List.sort
    |> List.fold
        (fun acc (a, b) ->
            match acc with
            | (pa, pb) :: rest when a <= pb + 1 -> (pa, max pb b) :: rest
            | _ -> (a, b) :: acc)
        []
    |> List.rev

/// PoC 4's rendering: each file once, "--- name (excerpt)", in the order of its first window; its windows merged, in
/// line order, each after "...".
let private render (windows: Window list) =
    windows
    |> List.groupBy (fun w -> w.File)
    |> List.map (fun (_, ws) ->
        let w = ws.Head

        let body =
            merge (ws |> List.map (fun w -> w.From, w.To))
            |> List.map (fun (a, b) -> "        ...\n" + String.concat "\n" w.Lines[a..b])
            |> String.concat "\n"

        $"--- {w.Name} (excerpt)\n{body}")
    |> String.concat "\n\n"

/// The excerpts within the limit: the windows in the order given (most important first), as many as fit. Returns the
/// text, the windows in it, and whether any were cut.
let private excerpts (windows: Window list) =
    let full = render windows

    if size full <= excerptLimit then
        full, windows, false
    else
        // A prefix of the windows that fits, by bisection: the rendered size grows with the prefix, except that a
        // window joining two others saves a "..." line, so the prefix found fits but may not be the longest.
        let all = Array.ofList windows

        let fits n =
            size (render (List.ofArray all[.. n - 1])) <= excerptLimit

        let rec search lo hi =
            if hi - lo > 1 then
                let mid = (lo + hi) / 2
                if fits mid then search mid hi else search lo mid
            else
                lo

        match search 0 all.Length with
        | 0 ->
            // Not even the first window fits: its first lines that do. A line over the limit leaves nothing.
            let first = all[0]

            let rec clip (last: int) =
                let w = { first with To = last }

                if size (render [ w ]) <= excerptLimit then [ w ]
                elif last > first.From then clip (last - 1)
                else []

            let taken = clip first.To
            render taken, taken, true
        | n ->
            let taken = List.ofArray all[.. n - 1]
            render taken, taken, true

let private around (file: string) (full: string) (name: string) (ls: string array) (line: int) =
    {
        File = file
        Full = full
        Name = name
        Lines = ls
        From = max 0 (line - excerptContext)
        To = min (ls.Length - 1) (line + excerptContext)
    }

// ---------------------------------------------------------------- the builder

/// What one call sends.
type Prompt =
    {
        SystemPrompt: string
        /// Sent on stdin, as it stands.
        Text: string
        /// The full paths of the files whose code is in the prompt: the survivor's and the test files excerpted.
        Files: string list
    }

/// Builds a survivor's prompt; `maySend` says whether a file's code may go into it (`ai.exclude`). Error: why the
/// survivor can't be asked about.
type Builder = (string -> bool) -> Survivor -> Result<Prompt, string>

/// A Stryker.NET test file's full path: as its key gives it when absolute, else under the report's project root, else
/// the repository's.
let private testFilePath (repository: string) (report: InputReport) (key: string) =
    if Path.IsPathRooted key then
        Path.GetFullPath key
    else
        Path.GetFullPath(Path.Combine(report.ProjectRoot |> Option.defaultValue repository, key))

/// The test project a `testFiles` key names, under the report's project root, else the repository's.
let private projectFile (repository: string) (report: InputReport) (key: string) =
    if Path.IsPathRooted key then
        Some(Path.GetFullPath key)
    else
        [ yield! Option.toList report.ProjectRoot; repository ]
        |> List.map (fun root -> Path.GetFullPath(Path.Combine(root, key)))
        |> List.tryFind File.Exists

// ---------------------------------------------------------------- the benchmark's evaluation (D4's internal option)

/// PoC 4's rule, for the benchmark's evaluation only: comment lines become empty lines (so line numbers stay true) and
/// `//@` markers are cut off. The benchmark's comments and markers state the answers; users' comments are kept (D4).
let stripComments (ls: string array) =
    ls
    |> Array.map (fun l ->
        if l.TrimStart().StartsWith "//" then
            ""
        else
            match l.IndexOf "//@" with
            | -1 -> l
            | i -> l.Substring(0, i).TrimEnd())

/// PoC 4's leak check: words in the benchmark's text that would give the answer away.
let leakWords = [ "equiv"; "planted"; "gap"; "never tested"; "surviv"; "//@" ]

/// The first leak word in what a prompt takes from the benchmark, if any.
let leak (material: string) =
    let lower = material.ToLowerInvariant()
    leakWords |> List.tryFind lower.Contains

/// D4's prompt for F# and C# survivors; with `benchmark`, the benchmark's comments stripped and the leak check run.
/// The builder reads each F# test project's sources once.
let private build (benchmark: bool) (naming: Naming) : Builder =
    let strip (ls: string array) =
        if benchmark then stripComments ls else ls

    let indexes = Dictionary<string, Index option>()

    /// A test project's F# sources (its <Compile> items) that `maySend` allows, indexed.
    let projectIndex (maySend: string -> bool) (report: InputReport) (key: string) =
        match projectFile naming.Repository report key with
        | None -> None
        | Some fsproj ->
            match indexes.TryGetValue fsproj with
            | true, ix -> ix
            | _ ->
                let ix =
                    try
                        let folder = Path.GetDirectoryName fsproj

                        let items =
                            compileRx.Matches(File.ReadAllText fsproj)
                            |> Seq.map (fun m ->
                                Path.GetFullPath(Path.Combine(folder, m.Groups[1].Value.Replace('\\', '/'))))
                            |> Seq.filter (fun f -> (f.EndsWith ".fs" || f.EndsWith ".fsx") && File.Exists f)
                            |> List.ofSeq

                        let allowed = items |> List.filter maySend

                        // Named as the report's project root would name it, when the repository's root doesn't.
                        let root = report.ProjectRoot |> Option.map Path.GetFullPath

                        allowed
                        |> List.map (fun f ->
                            {
                                Full = f
                                Name = nameOf naming f (root |> Option.bind (fun r -> under r f))
                                Lines = lines (File.ReadAllText f) |> strip
                            })
                        |> Array.ofList
                        |> index fsproj (allowed.Length < items.Length)
                        |> Some
                    with
                    | :? IOException
                    | :? UnauthorizedAccessException -> None

                indexes[fsproj] <- ix
                ix

    fun maySend s ->
        let m = s.Mutant
        let source = lines s.File.Source

        match languageOf s.File.Language, m.Key.Replacement with
        | None, _ -> Error $"its file is {s.File.Language}: Instar ranks F# and C#"
        | _, None -> Error "the report gives no replacement for it"
        | _ when not (maySend s.FullPath) -> Error "its file is in ai.exclude"
        | Some language, Some replacement ->
            match changedLines source m.Key replacement with
            | None -> Error "its location is outside its file's source"
            | Some(before, after) ->
                let fence =
                    match language with
                    | SystemPrompt.FSharp -> "fsharp"
                    | SystemPrompt.CSharp -> "csharp"

                // The change is taken from the source as it is, then stripped like the rest.
                let before, after = strip before, strip after
                let shownSource = strip source
                let fileName = nameOf naming s.FullPath (Some s.File.Path)
                let sourceBytes = size (String.concat "\n" source)
                let start, finish = m.Key.Start, m.Key.End

                let shownLines, sourcePart =
                    if sourceBytes > fileLimit then
                        let a = max 1 (start.Line - windowLines)
                        let b = min source.Length (finish.Line + windowLines)
                        let shown = numbered a shownSource[a - 1 .. b - 1]

                        let note =
                            if benchmark then
                                "comments removed, line numbers kept"
                            else
                                "with line numbers"

                        shown,
                        $"Lines {a} to {b} of source file `{fileName}` ({sourceBytes / 1024} KB in all), around the mutant, {note}:\n\n"
                        + $"```{fence}\n{shown}\n```"
                    else
                        let shown = numbered 1 shownSource

                        let note =
                            if benchmark then
                                "comments removed, line numbers kept"
                            else
                                "with line numbers"

                        shown, $"Source file `{fileName}` ({note}):\n\n```{fence}\n{shown}\n```"

                let where =
                    if start.Line = finish.Line then
                        $"line {start.Line}"
                    else
                        $"lines {start.Line} to {finish.Line}"

                let diff =
                    Array.append
                        (dedent before |> Array.map (fun l -> "- " + l))
                        (dedent after |> Array.map (fun l -> "+ " + l))
                    |> String.concat "\n"

                let ran =
                    match s.StatusReason with
                    | Some r when r.Trim() <> "" -> $"\n\nHow it ran: {r}."
                    | _ -> ""

                let names = s.Tests |> List.map (fun t -> t.Name)

                let namesPart =
                    if names.IsEmpty then
                        "No test is recorded as reaching this code."
                    else
                        let count =
                            if names.Length > maxTestNames then
                                $"{names.Length}, the first {maxTestNames} shown"
                            else
                                string names.Length

                        $"Tests that reach this code ({count}):\n\n"
                        + (names
                           |> List.truncate maxTestNames
                           |> List.map (fun n -> "- " + n)
                           |> String.concat "\n")

                // The windows in order of importance, and whether a test file was left out for ai.exclude.
                let windows, leftOut =
                    match language with
                    | SystemPrompt.CSharp ->
                        // Each covering test's source at its location, in test order.
                        let located =
                            s.Tests
                            |> List.choose (fun t ->
                                match t.Source, t.Test.Start with
                                | Some src, Some a ->
                                    let full = testFilePath naming.Repository t.Report t.Group
                                    Some(t, src, a, full)
                                | _ -> None)
                            |> List.truncate maxTestNames

                        let allowed = located |> List.filter (fun (_, _, _, full) -> maySend full)

                        allowed
                        |> List.map (fun (t, src, a, full) ->
                            let ls = lines src |> strip
                            let b = t.Test.End |> Option.defaultValue a

                            {
                                File = full
                                Full = full
                                Name = nameOf naming full (Some t.Group)
                                Lines = ls
                                From = min (ls.Length - 1) (max 0 (a.Line - 1))
                                To = min (ls.Length - 1) (max (a.Line - 1) (b.Line - 1))
                            }),
                        allowed.Length < located.Length
                    | SystemPrompt.FSharp ->
                        // The tests found by name, in test order; then the binding's mentions, files already shown
                        // first.
                        let searched =
                            s.Tests
                            |> List.truncate maxTestNames
                            |> List.choose (fun t ->
                                projectIndex maySend t.Report t.Group |> Option.map (fun ix -> ix, t.Name))

                        let window (ix: Index) (fi: int) (li: int) =
                            let f = ix.Files[fi]
                            around $"{ix.Key}|{fi}" f.Full f.Name f.Lines li

                        let byName =
                            searched
                            |> List.choose (fun (ix, name) ->
                                findTest ix name |> Option.map (fun (fi, li) -> window ix fi li))

                        let projects = searched |> List.map fst |> List.distinctBy (fun ix -> ix.Key)

                        let mentions =
                            [
                                for ix in projects do
                                    for w in s.Binding |> Option.map bindingWords |> Option.defaultValue [] do
                                        for fi, li in lookup ix.Words w -> ix, fi, li
                            ]
                            |> List.distinct

                        let shownFirst =
                            byName
                            |> List.map (fun w -> w.File)
                            |> List.distinct
                            |> List.indexed
                            |> List.map (fun (i, f) -> f, i)
                            |> Map.ofList

                        let byBinding =
                            mentions
                            |> List.sortBy (fun (ix, fi, li) ->
                                let k = $"{ix.Key}|{fi}"
                                (shownFirst |> Map.tryFind k |> Option.defaultValue Int32.MaxValue), k, li)
                            |> List.map (fun (ix, fi, li) -> window ix fi li)

                        byName @ byBinding, projects |> List.exists (fun ix -> ix.Excluded)

                let excerpt, used, cut = excerpts windows

                let excerptPart =
                    let notes =
                        [
                            if benchmark then
                                "comments removed"
                            if cut then
                                $"cut at {excerptLimit / 1024} KB"
                            if leftOut then
                                "test files in ai.exclude left out"
                        ]

                    if excerpt = "" && cut then
                        $"Excerpts of those tests were found, but none fits in {excerptLimit / 1024} KB, so none is shown."
                    elif excerpt = "" then
                        let why =
                            if leftOut then
                                " (test files in ai.exclude left out)"
                            else
                                ""

                        $"No excerpt of these tests was found in the test sources{why}."
                    else
                        let note =
                            if notes.IsEmpty then
                                ""
                            else
                                " (" + String.Join(", ", notes) + ")"

                        $"Excerpts of those tests{note}:\n\n```{fence}\n{excerpt}\n```"

                let text =
                    sourcePart
                    + $"\n\nThe mutant ({m.Key.Mutator}) changes {where}:\n\n```diff\n{diff}\n```"
                    + ran
                    + "\n\n"
                    + namesPart
                    + "\n\n"
                    + excerptPart
                    + "\n\nNo test failed on this mutant. Is it equivalent to the original, or not_equivalent?"

                // Over what the prompt takes from the benchmark, not its own words ("equivalent").
                let leaked =
                    if benchmark then
                        leak (
                            String.concat
                                "\n"
                                [
                                    shownLines
                                    String.concat "\n" before
                                    String.concat "\n" after
                                    String.concat "\n" names
                                    excerpt
                                ]
                        )
                    else
                        None

                match leaked with
                | Some word -> Error $"the benchmark's text contains '{word}' (PoC 4's leak check)"
                | None ->
                    Ok
                        {
                            SystemPrompt = SystemPrompt.forLanguage language
                            Text = text
                            Files = s.FullPath :: (used |> List.map (fun w -> w.Full) |> List.distinct)
                        }

/// D4's prompt for F# and C# survivors, comments kept, as users' are.
let builder (naming: Naming) : Builder = build false naming

/// For the benchmark's evaluation only (`INSTAR_RANK_BENCHMARK=1`): the benchmark's comments and markers stripped,
/// and a prompt that still holds a leak word not sent.
let benchmarkBuilder (naming: Naming) : Builder = build true naming
