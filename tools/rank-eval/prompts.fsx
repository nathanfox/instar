// M4 T1: builds the judge's prompt for every survivor of the three sets by M4's D4 rules, with no model calls, and
// measures the prompts' sizes and how often F# test excerpts are found.
//
//   dotnet fsi tools/rank-eval/prompts.fsx [--clones <folder>] [--reference]
//
//   --clones     where the four trial repositories are cloned, as <folder>/<owner>/<name> (default ~/checkout); they
//                are only read (`git archive` at the pinned commit), never changed
//   --reference  also measure every survivor of the four M6 reference runs (1,723), from the reports the M6 audits
//                name, for the sizes only: no prompt files
//
// D4's prompt: the survivor's whole source file with line numbers, from the report's `source` (beyond 64 KB, the
// mutant's lines with 200 lines either side: the report names the enclosing binding but not its range); the mutant
// as its changed lines before and after; the mutator and how it ran (`statusReason`); the covering tests' names (the
// first 50); excerpts of those tests up to 16 KB, in test order. C#: each covering test's source at its location, from
// the Stryker.NET report's `testFiles`. F#: found in the covering test projects' source files (their <Compile> items)
// by each test's name and by the mutant's binding name, 4 lines either side, merged (PoC 4's search). The acceptance
// repositories' test sources are rebuilt under out/sources/ from the pinned commit and local.patch, as the runs had
// them. Only the two benchmark sets have their comments stripped and pass PoC 4's leak check (D4).
//
// Writes out/prompts/<set>/<entry>.txt (the system prompt, a separator and the prompt, as PoC 4 saved them),
// results/prompts.tsv (one line per prompt) and results/sizes.md (the summary).

#load "Common.fsx"

open System
open System.Collections.Generic
open System.Diagnostics
open System.IO
open System.Text
open System.Text.RegularExpressions
open System.Text.Json.Nodes
open RankEval

let args = fsi.CommandLineArgs |> Array.skip 1

let arg name =
    args |> Array.tryFindIndex ((=) name) |> Option.map (fun i -> args[i + 1])

let clones =
    arg "--clones"
    |> Option.defaultValue (Path.Combine(Environment.GetFolderPath Environment.SpecialFolder.UserProfile, "checkout"))

let withReference = args |> Array.contains "--reference"

/// Prints where each test of one entry was found, to check the search by eye.
let trace = arg "--trace"

// ---------------------------------------------------------------- D4's limits and the prompt's fixed parts

let promptVersion = "m4-t1"
let fileLimit = 64 * 1024
let windowLines = 200
let excerptLimit = 16 * 1024
let excerptContext = 4
let maxTestNames = 50

/// No tokenizer without a call: about 3.5 bytes a token for code, to be checked against the pilot's counts.
let bytesPerToken = 3.5

let systemPrompt (language: string) =
    let article = if language = "F#" then "an" else "a"

    $"You review mutation-testing results for {article} {language} code base. A mutant is a small change to the code. The mutant "
    + "you are shown was run against the test suite and no test failed. Decide which of two cases it is:\n"
    + "- equivalent: the mutated code behaves exactly like the original for every possible input and call sequence "
    + "(same return values, same exceptions, same side effects), so no test could ever fail on it.\n"
    + "- not_equivalent: some input or call sequence makes the behaviour differ, so a test could be written that fails "
    + "on the mutant. Give such an input.\n"
    + "Reason about the code itself, not only about the tests shown. Answer only through the structured output."

/// PoC 4's schema, passed with --json-schema (so it counts as input).
let schema =
    """{"type":"object","properties":{"verdict":{"type":"string","enum":["equivalent","not_equivalent"]},"""
    + """"confidence":{"type":"number","minimum":0,"maximum":1},"distinguishing_input":{"type":"string"},"""
    + """"reason":{"type":"string"}},"required":["verdict","confidence","distinguishing_input","reason"],"additionalProperties":false}"""

let utf8 (s: string) = Encoding.UTF8.GetByteCount s

// ---------------------------------------------------------------- test sources

type TestFile = { Path: string; Lines: string[] }

/// Where a word, a quoted string or a backticked name occurs: (file index, line index).
type Index =
    {
        /// The test project: its root and `testFiles`' key.
        Key: string
        Files: TestFile[]
        Quoted: Dictionary<string, ResizeArray<int * int>>
        Backticked: Dictionary<string, ResizeArray<int * int>>
        /// Words on lines that define something (let, member, and, override, abstract, static).
        Defined: Dictionary<string, ResizeArray<int * int>>
        Words: Dictionary<string, ResizeArray<int * int>>
    }

let quotedRx = Regex("\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.Compiled)
let backtickRx = Regex("``(.+?)``", RegexOptions.Compiled)
let wordRx = Regex(@"[A-Za-z_][\w']*", RegexOptions.Compiled)

/// A line that defines something: after any attributes, it starts with one of these keywords. Its words up to the
/// first `=` or quote are what it may define.
let definitionRx =
    Regex(@"^\s*(\[<.*?>\]\s*)*(let|member|and|override|abstract|static|default)\b([^=""]*)", RegexOptions.Compiled)

/// A line that looks like a test's definition: a definition, an Expecto-style `test...` call, or a test attribute.
/// Only used to check where the name search lands.
let testDefinitionRx =
    Regex(
        @"^\s*(\[<.*?>\]\s*)*(let|member|override|abstract|default|static|and)\b|\b[pfe]?test[A-Za-z]*\b|\[<\s*(Test|TestCase|Fact|Theory|Property)",
        RegexOptions.Compiled
    )

let index (key: string) (files: TestFile[]) =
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
    }

let lookup (d: Dictionary<string, ResizeArray<int * int>>) (k: string) =
    match d.TryGetValue k with
    | true, l -> List.ofSeq l
    | _ -> []

let identifierRx = Regex(@"^[A-Za-z_][\w']*$")

/// Where a candidate (part of a test's name) is written as a test's name: a string, a backticked name, or a defined
/// identifier.
let occurrences (ix: Index) (candidate: string) =
    lookup ix.Quoted candidate
    @ lookup ix.Backticked candidate
    @ (if identifierRx.IsMatch candidate then
           lookup ix.Defined candidate
       else
           [])
    |> List.distinct

let separators = [| '.'; '+'; '/' |]

/// A test's name as the framework reports it joins its containers' names (namespace, module, class, Expecto's
/// testList) with dots, `+` or `/`, and a theory's arguments in parentheses. The candidates are its suffixes after
/// each separator, shortest first, then the same without a trailing argument list.
let candidates (name: string) =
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

type NameHit =
    {
        Found: (int * int) option
        /// Several places equally likely.
        Ambiguous: bool
    }

/// Finds a test by its name: the first candidate written somewhere; among its places, the one with most of the name's
/// other parts (containers) written above it in the same file.
let findTest (ix: Index) (name: string) =
    let rec tryCandidates =
        function
        | [] -> { Found = None; Ambiguous = false }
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

                // Then the place whose nearest container (the name's last part before it) is written closest above.
                let distance (fi, li) =
                    match Array.tryLast parts with
                    | None -> 0
                    | Some part ->
                        written part
                        |> List.filter (fun (f, l) -> f = fi && l <= li)
                        |> List.map (fun (_, l) -> li - l)
                        |> function
                            | [] -> Int32.MaxValue
                            | ds -> List.min ds

                let scored =
                    places
                    |> List.map (fun p -> p, (-(parts |> Array.filter (above p) |> Array.length), distance p))

                let best = scored |> List.map snd |> List.min
                let tops = scored |> List.filter (snd >> (=) best) |> List.map fst

                {
                    Found = Some tops.Head
                    Ambiguous = tops.Length > 1
                }

    tryCandidates (candidates name)

/// The words of a binding's name worth searching for: `(|DivisibleBy|_|)` is searched as DivisibleBy.
let bindingWords (binding: string) =
    [ for m in wordRx.Matches binding -> m.Value ]
    |> List.filter (fun w -> w.Length >= 3 && w <> "op_Implicit")

/// One excerpt window: a test file (its key, path and lines) and the first and last lines shown, 0-based.
type Window =
    {
        File: string
        Path: string
        Lines: string[]
        From: int
        To: int
    }

/// Overlapping or adjacent windows of one file, merged.
let merge (ranges: (int * int) list) =
    ranges
    |> List.sort
    |> List.fold
        (fun acc (a, b) ->
            match acc with
            | (pa, pb) :: rest when a <= pb + 1 -> (pa, max pb b) :: rest
            | _ -> (a, b) :: acc)
        []
    |> List.rev

/// PoC 4's rendering: each file once, "--- path (excerpt)", in the order of its first window; its windows merged, in
/// line order, each after "...".
let render (windows: Window list) =
    windows
    |> List.groupBy (fun w -> w.File)
    |> List.map (fun (_, ws) ->
        let w = ws.Head

        let body =
            merge (ws |> List.map (fun w -> w.From, w.To))
            |> List.map (fun (a, b) -> "        ...\n" + String.concat "\n" w.Lines[a..b])
            |> String.concat "\n"

        $"--- {w.Path} (excerpt)\n{body}")
    |> String.concat "\n\n"

/// The excerpts within the limit: windows are taken in the order given (most important first), as many as fit, then
/// rendered. Returns (text, full size without the limit, cut).
let excerpts (windows: Window list) =
    let full = render windows

    if utf8 full <= excerptLimit then
        full, utf8 full, false
    else
        // A prefix of the windows that fits, by bisection: the rendered size grows with the prefix, except that a
        // window joining two others saves a "..." line, so the prefix found fits but may not be the longest.
        let all = Array.ofList windows

        let fits n =
            utf8 (render (List.ofArray all[.. n - 1])) <= excerptLimit

        let mutable lo, hi = 0, all.Length

        while hi - lo > 1 do
            let mid = (lo + hi) / 2
            if fits mid then lo <- mid else hi <- mid

        render (List.ofArray all[.. lo - 1]), utf8 full, true

/// A window of `context` lines either side of a line.
let around (file: string) (path: string) (ls: string[]) (context: int) (line: int) =
    {
        File = file
        Path = path
        Lines = ls
        From = max 0 (line - context)
        To = min (ls.Length - 1) (line + context)
    }

// ---------------------------------------------------------------- where each set's test sources are

let compileItems (project: string) =
    Regex.Matches(File.ReadAllText project, "<Compile Include=\"([^\"]+)\"")
    |> Seq.map (fun m ->
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName project, m.Groups[1].Value.Replace('\\', '/'))))
    |> Seq.filter File.Exists
    |> Seq.toList

let run (dir: string) (file: string) (arguments: string list) =
    let psi =
        ProcessStartInfo(file, WorkingDirectory = dir, RedirectStandardOutput = true, RedirectStandardError = true)

    arguments |> List.iter psi.ArgumentList.Add
    use p = Process.Start psi
    let err = p.StandardError.ReadToEndAsync()
    p.StandardOutput.ReadToEnd() |> ignore
    p.WaitForExit()

    if p.ExitCode <> 0 then
        failwithf "%s %s in %s: exit %d, %s" file (String.Join(" ", arguments)) dir p.ExitCode err.Result

/// An acceptance repository's tree at its pinned commit with its local.patch applied, built once under out/sources/.
let repositoryTree =
    let built = Dictionary<string, string>()

    fun (repo: string) ->
        match built.TryGetValue repo with
        | true, dir -> dir
        | _ ->
            let json = JsonNode.Parse(File.ReadAllText(fromRoot $"acceptance/{repo}/repo.json"))
            let url = json["repository"].GetValue<string>()
            let commit = json["commit"].GetValue<string>()
            let owner, name = let p = Uri(url).AbsolutePath.Trim('/').Split('/') in p[0], p[1]
            let clone = Path.Combine(clones, owner, name)
            let dir = Path.Combine(outDir, "sources", repo)
            let stamp = Path.Combine(dir, ".instar-rank-eval")

            let patch =
                match json["patch"] with
                | null -> None
                | p -> Some(fromRoot $"acceptance/{repo}/{p.GetValue<string>()}")

            let want = commit + " " + (patch |> Option.map sha256 |> Option.defaultValue "")

            if not (File.Exists stamp && File.ReadAllText stamp = want) then
                if Directory.Exists dir then
                    Directory.Delete(dir, true)

                Directory.CreateDirectory dir |> ignore
                let tar = Path.Combine(outDir, "sources", repo + ".tar")
                run clone "git" [ "archive"; "--format=tar"; "-o"; tar; commit ]
                run dir "tar" [ "-xf"; tar ]
                File.Delete tar

                patch
                |> Option.iter (fun p -> run dir "git" [ "apply"; "--whitespace=nowarn"; p ])

                File.WriteAllText(stamp, want)

            built[repo] <- dir
            dir

/// The F# test files of a test project (`testFiles`' key, relative to `rootDir`), as an index; comments stripped for
/// the benchmark.
let projectIndex =
    let cache = Dictionary<string, Index>()

    fun (rootDir: string) (project: string) (strip: bool) ->
        let key = rootDir + "|" + project

        match cache.TryGetValue key with
        | true, ix -> ix
        | _ ->
            let fsproj = Path.Combine(rootDir, project)

            let files =
                compileItems fsproj
                |> List.filter (fun f -> f.EndsWith ".fs" || f.EndsWith ".fsx")
                |> List.map (fun f ->
                    let ls = lines (File.ReadAllText f)

                    {
                        Path = Path.GetRelativePath(rootDir, f).Replace('\\', '/')
                        Lines = if strip then stripComments ls else ls
                    })
                |> List.toArray

            let ix = index key files
            cache[key] <- ix
            ix

// ---------------------------------------------------------------- one prompt

type Survivor =
    {
        Set: string
        Id: string
        /// The suite or repository, for the summary.
        Group: string
        Language: string
        /// Strip comments and check for leaks: the benchmark sets only.
        Benchmark: bool
        File: string
        Source: string[]
        Mutant: Mutant
        TestNames: string list
        /// F#: the covering test projects' indexes and the tests' names; C#: each test's file and location.
        FsharpTests: (Index * string) list
        CsharpTests: (string * string[] * Position * Position) list
    }

type Measure =
    {
        Set: string
        Id: string
        Group: string
        Language: string
        SourceBytes: int
        Windowed: bool
        PromptBytes: int
        TotalBytes: int
        Tests: int
        NamesSearched: int
        NamesFound: int
        NamesAmbiguous: int
        /// Found on a line that looks like a test's definition (a check on the search, not part of the prompt).
        NamesAtDefinition: int
        BindingSearched: bool
        BindingFound: bool
        BindingLines: int
        ExcerptFullBytes: int
        /// F#: the excerpts' full size from the name search alone, without the binding's mentions.
        ExcerptByNameBytes: int
        ExcerptBytes: int
        ExcerptCut: bool
    }

let numbered (from: int) (ls: string[]) =
    ls
    |> Array.mapi (fun i l -> sprintf "%4d  %s" (from + i) l)
    |> String.concat "\n"

/// Lines without their common indentation.
let dedent (ls: string[]) =
    let indent =
        ls
        |> Array.filter (fun l -> l.Trim() <> "")
        |> Array.map (fun l -> l.Length - l.TrimStart().Length)
        |> fun a -> if a.Length = 0 then 0 else Array.min a

    ls
    |> Array.map (fun l ->
        if l.Length >= indent then
            l.Substring indent
        else
            l.TrimStart())

let build (s: Survivor) =
    let fence = if s.Language = "fsharp" then "fsharp" else "csharp"
    let languageName = if s.Language = "fsharp" then "F#" else "C#"
    // A file's final line end gives no line of its own.
    let raw =
        if s.Source.Length > 1 && Array.last s.Source = "" then
            s.Source[.. s.Source.Length - 2]
        else
            s.Source

    let shown = if s.Benchmark then stripComments raw else raw
    let m = s.Mutant
    let before, after = changedLines raw m

    let before, after =
        if s.Benchmark then
            stripComments before, stripComments after
        else
            before, after

    let sourceBytes = utf8 (String.concat "\n" raw)
    let windowed = sourceBytes > fileLimit

    let sourcePart =
        if windowed then
            let a = max 1 (m.Start.Line - windowLines)
            let b = min shown.Length (m.End.Line + windowLines)

            $"Lines {a} to {b} of source file `{s.File}` ({sourceBytes / 1024} KB in all), around the mutant, with line numbers:\n\n"
            + $"```{fence}\n{numbered a shown[a - 1 .. b - 1]}\n```"
        else
            let note =
                if s.Benchmark then
                    "comments removed, line numbers kept"
                else
                    "with line numbers"

            $"Source file `{s.File}` ({note}):\n\n```{fence}\n{numbered 1 shown}\n```"

    let lineWord =
        if m.Start.Line = m.End.Line then
            $"line {m.Start.Line}"
        else
            $"lines {m.Start.Line} to {m.End.Line}"

    let diff =
        Array.append (dedent before |> Array.map (fun l -> "- " + l)) (dedent after |> Array.map (fun l -> "+ " + l))
        |> String.concat "\n"

    let ran = if m.Reason = "" then "" else $"\n\nHow it ran: {m.Reason}."

    let names = s.TestNames |> List.truncate maxTestNames

    let namesPart =
        if s.TestNames.IsEmpty then
            "No test is recorded as reaching this code."
        else
            let count =
                if s.TestNames.Length > maxTestNames then
                    $"{s.TestNames.Length}, the first {maxTestNames} shown"
                else
                    string s.TestNames.Length

            $"Tests that reach this code ({count}):\n\n"
            + (names |> List.map (fun n -> "- " + n) |> String.concat "\n")

    // Excerpts: the windows in order of importance, then cut to the limit.
    let excerpt, full, byName, cut, nameStats, bindingStats =
        if s.Language = "csharp" then
            // Each covering test's source at its location, in test order.
            let windows =
                s.CsharpTests
                |> List.truncate maxTestNames
                |> List.map (fun (path, ls, a, b) ->
                    let ls = if s.Benchmark then stripComments ls else ls

                    {
                        File = path
                        Path = path
                        Lines = ls
                        From = a.Line - 1
                        To = min (ls.Length - 1) (b.Line - 1)
                    })

            let text, full, cut = excerpts windows
            text, full, full, cut, (0, 0, 0, 0), (false, false, 0)
        else
            // The tests found by name, in test order; then the binding's mentions, files already shown first.
            let searched = s.FsharpTests |> List.truncate maxTestNames

            let found =
                searched
                |> List.choose (fun (ix, name) ->
                    let h = findTest ix name

                    if trace = Some s.Id then
                        match h.Found with
                        | Some(fi, li) ->
                            printfn
                                "  %s\n    -> %s:%d%s  %s"
                                name
                                ix.Files[fi].Path
                                (li + 1)
                                (if h.Ambiguous then " (ambiguous)" else "")
                                (ix.Files[fi].Lines[li].Trim())
                        | None -> printfn "  %s\n    -> not found" name

                    h.Found |> Option.map (fun (fi, li) -> ix, fi, li, h.Ambiguous))

            let fileKey (ix: Index) (fi: int) = $"{ix.Key}|{fi}"

            let nameWindows =
                found
                |> List.map (fun (ix, fi, li, _) ->
                    let f = ix.Files[fi]
                    around (fileKey ix fi) f.Path f.Lines excerptContext li)

            // The line found, or one of the two before it: Expecto's `testPropertyWithConfig config "name"` is often
            // written over three lines.
            let atDefinition =
                found
                |> List.filter (fun (ix, fi, li, _) ->
                    let ls = ix.Files[fi].Lines

                    [ max 0 (li - 2) .. li ]
                    |> List.exists (fun i -> testDefinitionRx.IsMatch ls[i]))
                |> List.length

            let words = bindingWords m.Binding

            let mentions =
                [
                    for ix in s.FsharpTests |> List.map fst |> List.distinctBy (fun ix -> ix.Key) do
                        for w in words do
                            for fi, li in lookup ix.Words w -> ix, fi, li
                ]
                |> List.distinct

            let shownFirst =
                nameWindows
                |> List.map (fun w -> w.File)
                |> List.distinct
                |> List.indexed
                |> List.map (fun (i, f) -> f, i)
                |> Map.ofList

            let bindingWindows =
                mentions
                |> List.sortBy (fun (ix, fi, li) ->
                    let k = fileKey ix fi
                    (shownFirst |> Map.tryFind k |> Option.defaultValue Int32.MaxValue), k, li)
                |> List.map (fun (ix, fi, li) ->
                    let f = ix.Files[fi]
                    around (fileKey ix fi) f.Path f.Lines excerptContext li)

            let text, full, cut = excerpts (nameWindows @ bindingWindows)

            text,
            full,
            utf8 (render nameWindows),
            cut,
            (searched.Length, found.Length, found |> List.filter (fun (_, _, _, a) -> a) |> List.length, atDefinition),
            (not words.IsEmpty, not mentions.IsEmpty, mentions.Length)

    let excerptPart =
        if excerpt = "" then
            "No excerpt of these tests was found in the test sources."
        else
            let note =
                [
                    if s.Benchmark then
                        "comments removed"
                    if cut then
                        $"cut at {excerptLimit / 1024} KB"
                ]

            let note =
                if note.IsEmpty then
                    ""
                else
                    " (" + String.Join(", ", note) + ")"

            $"Excerpts of those tests{note}:\n\n```{fence}\n{excerpt}\n```"

    let prompt =
        sourcePart
        + $"\n\nThe mutant ({m.Mutator}) changes {lineWord}:\n\n```diff\n{diff}\n```"
        + ran
        + "\n\n"
        + namesPart
        + "\n\n"
        + excerptPart
        + "\n\nNo test failed on this mutant. Is it equivalent to the original, or not_equivalent?"

    if s.Benchmark then
        let material =
            String.concat
                "\n"
                [
                    numbered 1 shown
                    String.concat "\n" before
                    String.concat "\n" after
                    String.concat "\n" names
                    excerpt
                ]

        match leak material with
        | Some(w, context) -> failwithf "%s: the benchmark's text contains '%s': ...%s..." s.Id w context
        | None -> ()

    let system = systemPrompt languageName
    let searched, found, ambiguous, atDefinition = nameStats
    let bindingSearched, bindingFound, bindingLines = bindingStats

    system,
    prompt,
    {
        Set = s.Set
        Id = s.Id
        Group = s.Group
        Language = s.Language
        SourceBytes = sourceBytes
        Windowed = windowed
        PromptBytes = utf8 prompt
        TotalBytes = utf8 system + utf8 prompt + utf8 schema
        Tests = s.TestNames.Length
        NamesSearched = searched
        NamesFound = found
        NamesAmbiguous = ambiguous
        NamesAtDefinition = atDefinition
        BindingSearched = bindingSearched
        BindingFound = bindingFound
        BindingLines = bindingLines
        ExcerptFullBytes = full
        ExcerptByNameBytes = byName
        ExcerptBytes = utf8 excerpt
        ExcerptCut = cut
    }

// ---------------------------------------------------------------- the survivors of each set

let reports = reportCache ()

/// An Instar report's survivor: its covering tests' names, and the indexes of their test projects.
let instarSurvivor
    (set: string)
    (id: string)
    (group: string)
    (benchmark: bool)
    (rootDir: string)
    (r: Report)
    (m: Mutant)
    =
    let tests = m.CoveredBy |> List.choose r.Tests.TryFind

    {
        Set = set
        Id = id
        Group = group
        Language = "fsharp"
        Benchmark = benchmark
        File = m.File
        Source = lines r.Sources[m.File]
        Mutant = m
        TestNames = tests |> List.map (fun t -> t.Name)
        FsharpTests = tests |> List.map (fun t -> projectIndex rootDir t.Group benchmark, t.Name)
        CsharpTests = []
    }

let fromSet (name: string) =
    readSet (setFiles |> List.find (fst >> (=) name) |> snd)
    |> List.map (fun e ->
        let refs = reportsOf e

        match str e "language" with
        | "fsharp" ->
            let path, hash, mutant, _ = refs.Head
            let r = reports (path, hash)
            let m = r.Mutants |> List.find (fun m -> m.Id = mutant)
            let benchmark = name <> "acceptance"

            let rootDir, group =
                if benchmark then
                    fromRoot (str e "root"), str e "suite"
                else
                    repositoryTree (str e "repository"), str e "repository"

            instarSurvivor name (str e "id") group benchmark rootDir r m
        | _ ->
            // Stryker.NET: the reports where it survived give its covering tests, with their sources.
            let survived =
                refs
                |> List.filter (fun (_, _, _, status) -> status = "Survived")
                |> List.map (fun (path, hash, mutant, _) ->
                    let r = reports (path, hash)
                    r, r.Mutants |> List.find (fun m -> m.Id = mutant))

            let r, m = survived.Head

            let tests =
                survived
                |> List.collect (fun (r, m) -> m.CoveredBy |> List.choose r.Tests.TryFind)

            let relativeTest (key: string) =
                let k = key.Replace('\\', '/')
                let i = k.IndexOf "/EdgeCasesCSharp/"

                if i >= 0 then
                    k.Substring(i + "/EdgeCasesCSharp/".Length)
                else
                    Path.GetFileName k

            let testSources =
                survived |> List.collect (fun (r, _) -> Map.toList r.TestSources) |> Map.ofList

            {
                Set = name
                Id = str e "id"
                Group = str e "suite"
                Language = "csharp"
                Benchmark = true
                File = str e "file"
                Source = lines r.Sources[m.File]
                Mutant = m
                TestNames = tests |> List.map (fun t -> t.Name)
                FsharpTests = []
                CsharpTests =
                    tests
                    |> List.choose (fun t ->
                        match t.Location, testSources.TryFind t.Group with
                        | Some(a, b), Some src -> Some(relativeTest t.Group, lines src, a, b)
                        | _ -> None)
            })

let safe (id: string) =
    Regex.Replace(id, "[^A-Za-z0-9.-]+", "_")

let promptsDir = Path.Combine(outDir, "prompts")

if Directory.Exists promptsDir then
    Directory.Delete(promptsDir, true)

let measures =
    [
        for name, _ in setFiles do
            let dir = Directory.CreateDirectory(Path.Combine(promptsDir, name)).FullName

            for s in fromSet name do
                let system, prompt, measure = build s
                File.WriteAllText(Path.Combine(dir, safe s.Id + ".txt"), system + "\n\n=====\n\n" + prompt + "\n")
                yield measure
    ]

printfn "%d prompts written to %s" measures.Length (relative promptsDir)

/// Every survivor of the four M6 reference runs (the reports the M6 audits name).
let referenceMeasures =
    if not withReference then
        []
    else
        [
            for repo in [ "argu"; "fstoolkit"; "fsharpx"; "fsharplint" ] do
                let audit = File.ReadAllLines(fromRoot $"acceptance/{repo}/new-mutators-audit.md")

                let run =
                    audit
                    |> Array.pick (fun l ->
                        let m = Regex.Match(l, @"^- \*\*Run:\*\* `([^`]+)`")
                        if m.Success then Some m.Groups[1].Value else None)

                let path = fromRoot run
                let r = reports (run, sha256 path)
                let rootDir = repositoryTree repo

                for m in r.Mutants do
                    if m.Status = "Survived" then
                        let _, _, measure =
                            build (instarSurvivor "reference" $"{repo}#{m.Id}" repo false rootDir r m)

                        yield measure
        ]

if withReference then
    printfn "%d reference survivors measured" referenceMeasures.Length

// ---------------------------------------------------------------- results

let resultsDir = Directory.CreateDirectory(Path.Combine(here, "results")).FullName

let tsv =
    let header =
        "set\tid\tgroup\tlanguage\tsourceBytes\twindowed\tpromptBytes\ttotalBytes\testTokens\ttests\tnamesSearched\tnamesFound\tnamesAmbiguous\tnamesAtDefinition\tbindingSearched\tbindingFound\tbindingLines\texcerptFullBytes\texcerptByNameBytes\texcerptBytes\texcerptCut"

    header
    :: [
        for m in measures ->
            String.Join(
                "\t",
                [
                    m.Set
                    m.Id
                    m.Group
                    m.Language
                    string m.SourceBytes
                    string m.Windowed
                    string m.PromptBytes
                    string m.TotalBytes
                    string (int (float m.TotalBytes / bytesPerToken))
                    string m.Tests
                    string m.NamesSearched
                    string m.NamesFound
                    string m.NamesAmbiguous
                    string m.NamesAtDefinition
                    string m.BindingSearched
                    string m.BindingFound
                    string m.BindingLines
                    string m.ExcerptFullBytes
                    string m.ExcerptByNameBytes
                    string m.ExcerptBytes
                    string m.ExcerptCut
                ]
            )
    ]

File.WriteAllLines(Path.Combine(resultsDir, "prompts.tsv"), tsv)

let percentile (p: float) (xs: float list) =
    let a = xs |> List.sort |> List.toArray

    if a.Length = 0 then
        nan
    else
        a[min (a.Length - 1) (int (ceil (p * float a.Length)) - 1)]

let kb (b: float) = sprintf "%.1f" (b / 1024.0)

let pct (n: int) (d: int) =
    if d = 0 then
        "–"
    else
        sprintf "%d of %d (%.0f%%)" n d (100.0 * float n / float d)

let sizeRow (label: string) (ms: Measure list) =
    let total = ms |> List.map (fun m -> float m.TotalBytes)
    let excerpts = ms |> List.map (fun m -> float m.ExcerptFullBytes)

    [
        label
        string ms.Length
        kb (percentile 0.5 total)
        kb (percentile 0.9 total)
        kb (List.max total)
        sprintf "%.0f" (percentile 0.5 total / bytesPerToken)
        sprintf "%.0f" (List.max total / bytesPerToken)
        string (ms |> List.filter (fun m -> m.Windowed) |> List.length)
        kb (percentile 0.5 excerpts)
        kb (List.max excerpts)
        string (ms |> List.filter (fun m -> m.ExcerptCut) |> List.length)
        string (ms |> List.filter (fun m -> m.ExcerptByNameBytes > excerptLimit) |> List.length)
    ]

let hitRow (label: string) (ms: Measure list) =
    let searched = ms |> List.sumBy (fun m -> m.NamesSearched)
    let found = ms |> List.sumBy (fun m -> m.NamesFound)
    let withBinding = ms |> List.filter (fun m -> m.BindingSearched)

    [
        label
        string ms.Length
        pct found searched
        pct (ms |> List.sumBy (fun m -> m.NamesAtDefinition)) found
        pct (ms |> List.filter (fun m -> m.NamesFound > 0) |> List.length) ms.Length
        pct (withBinding |> List.filter (fun m -> m.BindingFound) |> List.length) withBinding.Length
        pct (ms |> List.filter (fun m -> m.ExcerptBytes > 0) |> List.length) ms.Length
        pct
            (ms
             |> List.filter (fun m -> m.NamesFound = 0 && m.ExcerptBytes > 0)
             |> List.length)
            ms.Length
        string (ms |> List.sumBy (fun m -> m.NamesAmbiguous))
        (let ls = withBinding |> List.map (fun m -> float m.BindingLines)

         if ls.IsEmpty then
             "–"
         else
             sprintf "%.0f / %.0f" (percentile 0.5 ls) (List.max ls))
    ]

let grouped (ms: Measure list) =
    ms |> List.groupBy (fun m -> m.Group) |> List.map (fun (g, gs) -> $"  {g}", gs)

let rows (f: string -> Measure list -> string list) (sets: (string * Measure list) list) =
    [
        for label, ms in sets do
            yield f label ms

            if (ms |> List.map (fun m -> m.Group) |> List.distinct).Length > 1 then
                for g, gs in grouped ms do
                    yield f g gs
    ]

let bySet =
    [
        for name, _ in setFiles do
            let ms = measures |> List.filter (fun m -> m.Set = name)

            if not ms.IsEmpty then
                yield name, ms
    ]

let reference =
    if referenceMeasures.IsEmpty then
        []
    else
        [ ("reference runs", referenceMeasures) ]

// The full evaluation's cost, from PoC 4's measured cost per call (poc/ai-judge/results/20261207-180259) plus the
// extra input at each model's price. The output (and the CLI's own share) is taken to be PoC 4's, or three times it
// for the high case: real code may draw longer reasoning than the benchmark's small functions.
let models =
    [
        // name, runs in the evaluation, $ per million tokens in and out, PoC 4's mean cost per call
        "Haiku 5.5", 3, 0.10, 0.50, 0.00113
        "Sonnet 5.5", 3, 2.0, 10.0, 0.00954
        "Opus 5.5", 1, 4.0, 20.0, 0.02715
    ]

let poc4Tokens =
    let dir = fromRoot "poc/ai-judge/results/20261207-180259/prompts"
    let files = Directory.GetFiles(dir, "*.txt")
    let mean = files |> Array.averageBy (fun f -> float (File.ReadAllBytes f).Length)
    // The saved file has a separator between the system prompt and the prompt; the schema went as an argument.
    (mean - float (utf8 "\n\n=====\n\n") + float (utf8 schema)) / bytesPerToken

/// One call's cost for a prompt of `tokens`; `outputFactor` scales PoC 4's output part.
let callCost (inPrice: float) (poc4Cost: float) (outputFactor: float) (tokens: float) =
    let poc4Input = poc4Tokens * inPrice / 1e6
    let poc4Output = poc4Cost - poc4Input
    tokens * inPrice / 1e6 + outputFactor * poc4Output

let tokensOf (ms: Measure list) =
    ms |> List.map (fun m -> float m.TotalBytes / bytesPerToken)

/// (label, calls, cost per model, total) for running each model `runs` times over prompts of these sizes.
let costRow (label: string) (tokens: float list) (runsOf: int -> int) (outputFactor: float) =
    let perModel =
        models
        |> List.mapi (fun i (_, runs, inPrice, _, c4) ->
            let r = runsOf runs
            r * tokens.Length, (tokens |> List.sumBy (callCost inPrice c4 outputFactor)) * float r)

    label, perModel |> List.sumBy fst, perModel |> List.map snd, perModel |> List.sumBy snd

let costRows (outputFactor: float) =
    let set name =
        measures |> List.filter (fun m -> m.Set = name) |> tokensOf

    let bench = set "fsharp-bench"
    let mean (xs: float list) = List.average xs

    let evaluation =
        [
            costRow "F# benchmark" bench id outputFactor
            costRow "C# benchmark" (set "csharp-bench") id outputFactor
            costRow "100 acceptance survivors" (set "acceptance") id outputFactor
        ]

    // T3's and T5's smoke calls: about 30 Sonnet calls on benchmark sites.
    let smoke =
        let label, _, perModel, _ =
            costRow "Smoke calls (T3, T5), Sonnet" (List.replicate 30 (mean bench)) (fun _ -> 1) outputFactor

        let sonnet = perModel[1]
        label, 30, [ 0.0; sonnet; 0.0 ], sonnet

    // The pilot: 10 acceptance survivors (taken at the set's mean size) and 5 benchmark sites, once per model.
    let pilot =
        costRow
            "Pilot"
            (List.replicate 10 (mean (set "acceptance")) @ List.replicate 5 (mean bench))
            (fun _ -> 1)
            outputFactor

    let all = evaluation @ [ smoke; pilot ]
    let total = all |> List.sumBy (fun (_, _, _, t) -> t)
    let calls = all |> List.sumBy (fun (_, c, _, _) -> c)

    let rows =
        all
        |> List.map (fun (label, c, per, t) ->
            [ label; string c ]
            @ (per |> List.map (sprintf "$%.2f"))
            @ [ sprintf "$%.2f" t ])

    rows
    @ [ [ "**Total**"; $"**{calls}**"; ""; ""; ""; sprintf "**$%.2f**" total ] ]

let md =
    StringBuilder()
        .AppendLine("# Prompt sizes and test excerpts")
        .AppendLine()
        .AppendLine(
            $"Written by `prompts.fsx` (M4 T1), prompt version `{promptVersion}`, with no model calls. D4's limits: the "
            + $"file whole up to {fileLimit / 1024} KB, test excerpts up to {excerptLimit / 1024} KB, the first {maxTestNames} "
            + $"test names. Sizes are of what one call sends: the system prompt, the prompt and the schema. Tokens are "
            + $"estimated at {bytesPerToken} bytes each; the pilot measures them."
        )
        .AppendLine()
        .AppendLine("## Sizes")
        .AppendLine()
        .Append(
            table
                [
                    "Set"
                    "Survivors"
                    "Median KB"
                    "90th pct KB"
                    "Max KB"
                    "Median tokens"
                    "Max tokens"
                    "Files over 64 KB"
                    "Excerpts, median KB"
                    "Excerpts, max KB"
                    "Excerpts cut at 16 KB"
                    "...by name alone over 16 KB"
                ]
                (rows sizeRow (bySet @ reference))
        )
        .AppendLine()
        .AppendLine("## F# test excerpts")
        .AppendLine()
        .AppendLine(
            "By name: the first 50 covering tests looked up by name in their test projects' sources. \"At a test's "
            + "definition\": the line found, or one of the two before it, starts a definition, calls an Expecto-style `test...` function or has a test "
            + "attribute (a check on where the search lands). By binding: the mutant's enclosing binding's name written as "
            + "a word in those sources. \"Ambiguous\" counts tests found in more than one equally likely place (the first "
            + "is taken). Excerpts take the tests found by name first, in test order, then the binding's mentions."
        )
        .AppendLine()
        .Append(
            table
                [
                    "Set"
                    "Survivors"
                    "Test names found"
                    "...at a test's definition"
                    "Survivors with a test found by name"
                    "Bindings found"
                    "Survivors with any excerpt"
                    "...by binding only"
                    "Ambiguous"
                    "Binding mentions, median / max lines"
                ]
                (rows hitRow ((bySet @ reference) |> List.filter (fun (_, ms) -> ms.Head.Language = "fsharp")))
        )
        .AppendLine()
        .AppendLine("## The evaluation's cost (D10's option A)")
        .AppendLine()
        .AppendLine(
            sprintf
                "At API rates. Per call: the prompt's estimated tokens at the model's input price, plus the output part of PoC 4's measured mean cost per call (Haiku $%.5f, Sonnet $%.5f, Opus $%.5f in all, at about %.0f tokens in). Haiku and Sonnet 3 runs each, Opus 1."
                0.00113
                0.00954
                0.02715
                poc4Tokens
        )
        .AppendLine()
        .AppendLine("Expected, with PoC 4's output per call:")
        .AppendLine()
        .Append(table [ "Calls for"; "Calls"; "Haiku"; "Sonnet"; "Opus"; "Total" ] (costRows 1.0))
        .AppendLine()
        .AppendLine("High, with three times PoC 4's output per call:")
        .AppendLine()
        .Append(table [ "Calls for"; "Calls"; "Haiku"; "Sonnet"; "Opus"; "Total" ] (costRows 3.0))
        .ToString()

File.WriteAllText(Path.Combine(resultsDir, "sizes.md"), md)
printf "%s" md
