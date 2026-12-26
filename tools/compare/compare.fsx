// Scores a mutation tool's results against the //@ markers in the suite's source files (F# or C#).
// Copied from fsharp-mutate-research/tools/compare (a private repository) and extended for C# (.cs files, C#
// operators, Stryker.NET's C# mutator names).
//
// Usage:
//   dotnet fsi tools/compare/compare.fsx --source samples/EdgeCases --stryker report.json [--out scorecard.md]
//   dotnet fsi tools/compare/compare.fsx --source samples/EdgeCases --sabota console.txt [--out scorecard.md]
//
// Marker syntax, at the end of a source line:  //@ kind=status|status; *=status
//   kinds:    boundary negate arith logic cond string numlit empty list format stringmethod modulefn option result other *
//   statuses: killed survived equiv equiv-given nocover dropped none any
//     equiv   = an equivalent mutant (correct verdict is "survived"; it can never be killed)
//     equiv-given = equivalent only under a precondition the tests respect (stated in a comment): scored as equiv
//     dropped = the mutant failed to compile, or was filtered out before running
//     none    = no mutant should be generated at this site
//     any     = not scored
// A mutant matches its line's spec for its kind, falling back to `*`. A key `kind(text)` is narrower, and checked first:
// it applies only to mutants of that kind that introduce `text` (the first replacement token that differs from the
// original, or the target after `->`/` to ` in a mutator name), matched as a whole token or dotted segment.
//   //@ modulefn(FirstOrDefault)=survived; *=killed   -> First->FirstOrDefault should survive, First->Last be killed

open System
open System.IO
open System.Text.Json
open System.Text.RegularExpressions

// ---------- arguments ----------

let args = fsi.CommandLineArgs |> Array.skip 1

let argValue name =
    args
    |> Array.tryFindIndex ((=) name)
    |> Option.bind (fun i -> if i + 1 < args.Length then Some args.[i + 1] else None)

/// All values for a flag that may be repeated (one report per test project, for example).
let argValues name =
    [ for i in 0 .. args.Length - 2 do
          if args.[i] = name then
              yield args.[i + 1] ]

let sourceRoot =
    match argValue "--source" with
    | Some s -> Path.GetFullPath s
    | None -> failwith "--source <dir> is required"

// ---------- markers ----------

type Spec = Map<string, Set<string>>

type Site =
    { File: string // path relative to sourceRoot, forward slashes
      Line: int
      Text: string
      Spec: Spec }

let markerRx = Regex(@"//@\s*(.+?)\s*$")

let knownKinds =
    set [ "boundary"; "negate"; "arith"; "logic"; "cond"; "string"; "numlit"; "empty"; "list"; "format"; "modulefn"; "option"; "result"; "other"
          "statement"; "block"; "checked"; "update"; "assign"; "init"; "nullcoal"; "regex"; "stringmethod" ]

let knownStatuses = set [ "killed"; "survived"; "equiv"; "equiv-given"; "nocover"; "dropped"; "none"; "any" ]

/// Parses `kind=status|status; kind(text)=status; *=status`. A narrow key's text may contain `=` (`negate(>=)`), so
/// the key ends at its closing parenthesis; it may not contain `;`. Unknown kinds and statuses are errors.
let parseSpec (s: string) : Spec =
    s.Split(';', StringSplitOptions.RemoveEmptyEntries ||| StringSplitOptions.TrimEntries)
    |> Array.map (fun entry ->
        let open' = entry.IndexOf '('
        let eq = entry.IndexOf '='
        let keyEnd =
            if open' >= 0 && (eq < 0 || open' < eq) then
                let close = entry.IndexOf(')', open')
                if close < 0 then failwithf "bad marker entry (no closing parenthesis): %s" entry
                close + 1
            else eq
        if keyEnd < 0 || keyEnd >= entry.Length || entry.[keyEnd] <> '=' then failwithf "bad marker entry: %s" entry
        let key = entry.Substring(0, keyEnd)
        let kind = if open' >= 0 && open' < keyEnd then key.Substring(0, open') else key
        if kind <> "*" && not (knownKinds.Contains kind) || (kind = "*" && key <> "*") then
            failwithf "bad marker kind '%s' in: %s" key entry
        let set = entry.Substring(keyEnd + 1).Split('|') |> Array.map (fun x -> x.Trim()) |> Set.ofArray
        for st in set do
            if not (knownStatuses.Contains st) then failwithf "bad marker status '%s' in: %s" st entry
        // equiv-given scores as equiv: the tests respect the precondition, so the mutant can't be killed by them.
        key, (if set.Contains "equiv-given" then set.Add "equiv" else set))
    |> Map.ofArray

let relPath (full: string) =
    Path.GetRelativePath(sourceRoot, full).Replace('\\', '/')

/// Files to leave out of scoring entirely (e.g. files only tested by a suite the tool couldn't run).
let excluded = argValues "--exclude"

/// Matches a path relative to sourceRoot by whole segments: `--exclude src/A/Types.fs`, `--exclude Types.fs` or
/// `--exclude src/A` match `src/A/Types.fs`; `--exclude A` doesn't match `src/AB/x.fs`, and nothing in the
/// directories above sourceRoot can match.
let isExcluded (rel: string) =
    let p = "/" + rel.Replace('\\', '/')
    excluded
    |> List.exists (fun e ->
        let e = e.Replace('\\', '/').Trim('/')
        p.EndsWith("/" + e) || p.Contains("/" + e + "/"))

/// Every source file under sourceRoot, before exclusion (reports are resolved against this list).
let allSourceFiles =
    Directory.EnumerateFiles(sourceRoot, "*.*", SearchOption.AllDirectories)
    |> Seq.filter (fun f ->
        let p = "/" + relPath f
        (p.EndsWith ".fs" || p.EndsWith ".fsi" || p.EndsWith ".cs")
        && not (p.Contains "/bin/" || p.Contains "/obj/" || p.Contains "/tests/"))
    |> Seq.toList

let sourceFiles = allSourceFiles |> List.filter (relPath >> isExcluded >> not)

let sites =
    [ for f in sourceFiles do
          let lines = File.ReadAllLines f
          for i in 0 .. lines.Length - 1 do
              let m = markerRx.Match lines.[i]
              if m.Success then
                  let spec =
                      try parseSpec m.Groups.[1].Value
                      with e -> failwithf "%s:%d: %s" (relPath f) (i + 1) e.Message

                  { File = relPath f
                    Line = i + 1
                    Text = lines.[i].Substring(0, m.Index).Trim()
                    Spec = spec } ]

let siteIndex = sites |> List.map (fun s -> (s.File, s.Line), s) |> dict

/// Map a path from a tool report onto a file under sourceRoot: the longest relative path the reported path ends
/// with. Resolution uses every file, excluded or not, so a mutant in an excluded file can't land on another
/// file of the same name; exclusion is applied afterwards. A bare file name resolves only if it is unique.
let resolveFile (reported: string) =
    let r = reported.Replace('\\', '/')
    let candidates = allSourceFiles |> List.map relPath

    match candidates |> List.filter (fun c -> r = c || r.EndsWith("/" + c)) |> List.sortByDescending String.length with
    | best :: _ -> best
    | [] ->
        match candidates |> List.filter (fun c -> Path.GetFileName c = Path.GetFileName r) with
        | [ unique ] -> unique
        | _ -> r

// ---------- mutant classification ----------

let tokenRx =
    Regex(
        "\"(?:[^\"\\\\]|\\\\.)*\"|'(?:[^'\\\\]|\\\\.)'|\\d+(?:\\.\\d+)?[a-zA-Z]*|[A-Za-z_][\\w']*(?:\\.[A-Za-z_][\\w']*)*|<<<|>>>|&&&|\\|\\|\\||\\^\\^\\^|<<=|>>=|\\?\\?=|<>|<=|>=|==|!=|\\?\\?|\\+\\+|--|\\+=|-=|\\*=|/=|%=|&=|\\|=|\\^=|<<|>>|=>|&&|\\|\\||[-+*/%<>=]|\\S"
    )

let tokens (s: string) =
    [ for m in tokenRx.Matches s -> m.Value ]

let relOps = set [ "<"; "<="; ">"; ">=" ]
let eqOps = set [ "="; "<>"; "=="; "!=" ]
let arithOps = set [ "+"; "-"; "*"; "/"; "%"; "&&&"; "|||"; "^^^"; "<<<"; ">>>"; "&"; "|"; "^"; "<<"; ">>"; "~" ]
let updateOps = set [ "++"; "--" ]
let assignOps = set [ "+="; "-="; "*="; "/="; "%="; "&="; "|="; "^="; "<<="; ">>="; "??=" ]
let logicOps = set [ "&&"; "||" ]

let classifyByText (original: string) (replacement: string) =
    let r = replacement.Trim()
    let isNot (t: string) = (" " + t + " ").Contains " is not "
    let hasIs (t: string) = (" " + t + " ").Contains " is "


    if hasIs original && isNot original <> isNot replacement then
        Some "negate"
    elif r = "true" || r = "false" || r.StartsWith "not (" || r.StartsWith "not(" || r.StartsWith "!("
         || Regex.IsMatch(r, @"^\(?\s*(true|false)\s*\?") then
        Some "cond"
    else
        let a = tokens original
        let b = tokens replacement

        let firstDiff =
            Seq.zip a b |> Seq.tryFind (fun (x, y) -> x <> y)

        match firstDiff with
        | Some(x, y) when updateOps.Contains x || updateOps.Contains y -> Some "update"
        | Some(x, y) when assignOps.Contains x || assignOps.Contains y -> Some "assign"
        | Some(x, y) when x = "!" || y = "!" || x = "true" || x = "false" || y = "true" || y = "false" -> Some "cond"
        | Some(x, y) when relOps.Contains x && relOps.Contains y ->
            let dir (op: string) = op.[0]
            Some(if dir x = dir y then "boundary" else "negate")
        | Some(x, y) when (eqOps.Contains x || relOps.Contains x) && (eqOps.Contains y || relOps.Contains y) -> Some "negate"
        | Some(x, y) when arithOps.Contains x && arithOps.Contains y -> Some "arith"
        | Some(x, y) when logicOps.Contains x && logicOps.Contains y -> Some "logic"
        | Some(x, _) when x.StartsWith "\"" -> Some "string"
        | Some(x, _) when x.Length > 0 && Char.IsDigit x.[0] -> Some "numlit"
        | Some(x, y) when (x = "Some" || x = "None" || y = "Some" || y = "None") -> Some "option"
        | Some(x, y) when (x = "Ok" || x = "Error" || y = "Ok" || y = "Error") -> Some "result"
        | Some(x, y) when x.Contains '.' || y.Contains '.' -> Some "modulefn"
        | Some(x, _) when x = "not" -> Some "cond"
        | _ -> None

/// See Mutant.Introduced.
let introduced (name: string) (original: string) (replacement: string) =
    if not (String.IsNullOrWhiteSpace replacement) then
        let a, b = tokens original, tokens replacement
        match Seq.zip a b |> Seq.tryFind (fun (x, y) -> x <> y) with
        | Some(_, y) -> y
        | None when b.Length > a.Length -> b.[a.Length]
        | None -> ""
    else
        let cut =
            [ name.LastIndexOf "->", 2; name.LastIndexOf " to ", 4 ] |> List.filter (fun (i, _) -> i >= 0) |> List.sortByDescending fst
        match cut with
        | (i, len) :: _ -> name.Substring(i + len).Trim().TrimEnd(')').Split([| ' '; '(' |]).[0]
        | [] -> ""

/// A narrow key's text matches the introduced token as a whole: the token itself or one of its dotted segments.
let introduces (text: string) (introducedToken: string) =
    introducedToken = text || introducedToken.Split('.') |> Array.contains text

let classifyByName (name: string) =
    let n = name.ToLowerInvariant()

    // Stryker.NET C# mutator names first: they are more specific than the shared keywords below.
    if n.Contains "statement" then "statement"
    elif n.Contains "block" then "block"
    elif n.Contains "checked" then "checked"
    elif n.Contains "regex" then "regex"
    elif n.Contains "coalesc" then "nullcoal"
    elif n.Contains "string method" || n.Contains "stringmethod" then "stringmethod"
    elif n.Contains "math" then "modulefn"
    elif n.Contains "initiali" || n.Contains "collection expression" then "init"
    elif n.Contains "update" then "update"
    elif n.Contains "assignment" then "assign"
    elif n.Contains "unary" then "arith"
    elif n.Contains "bitwise" then "arith"
    elif n.Contains "negate" then "cond"
    elif n.Contains "logical mutation" then "logic"
    elif n.StartsWith "someto" || n.StartsWith "noneto" || n.EndsWith "tosome" || n.EndsWith "tonone" then "option"
    elif n.StartsWith "okto" || n.StartsWith "errorto" || n.EndsWith "took" || n.EndsWith "toerror" then "result"
    elif n = "truetofalse" || n = "falsetotrue" then "cond"
    elif n.Contains "orequal" && (n.StartsWith "lesstoless" || n.StartsWith "greatertogreater" || n.StartsWith "lessorequaltoless" || n.StartsWith "greaterorequaltogreater") then "boundary"
    elif n.Contains "equality" || (n.Contains "less" && n.Contains "greater") then "negate"
    elif n = "numeric" then "numlit" // Instar's Numeric (M6)
    elif n = "empty" then "empty" // Instar's Empty (M6)
    elif n = "list" then "list" // Instar's List (M6)
    elif n = "format" then "format" // Instar's Format (M6)
    elif n.Contains "arith" || n.Contains "plus" || n.Contains "minus" || n.Contains "times" || n.Contains "divide" || n.Contains "modulo" then "arith"
    elif n.Contains "ortoand" || n.Contains "andtoor" || n = "logical" then "logic"
    elif n.Contains "condition" || n.Contains "guard" || n.Contains "boolean" || n.Contains "logicaloperand" then "cond"
    elif n.Contains "string" then "string"
    elif n.Contains "modulefn" || n.Contains "method" || n.Contains "linq" then "modulefn"
    elif n.Contains "option" then "option"
    elif n.Contains "result" then "result"
    elif n.Contains "comparison" || n.Contains "relational" then "negate"
    else "other"

// ---------- tool reports ----------

type Mutant =
    { File: string
      Line: int
      Kind: string
      Status: string // killed survived nocover dropped ignored
      Description: string
      /// What the mutant introduces, which a `kind(text)` marker key is matched against: the first token where the
      /// replacement differs from the original, or for a mutant without replacement text the target named after
      /// `->` or ` to ` in its mutator name. Never the unchanged source around it.
      Introduced: string }

let normalizeStatus (s: string) =
    match s.ToLowerInvariant().Replace(" ", "") with
    | "killed"
    | "timeout"
    | "runtimeerror" -> "killed"
    | "survived" -> "survived"
    | "nocoverage" -> "nocover"
    | "compileerror"
    | "buildfailed"
    | "ignored" // filtered out by the tool before running (Stryker's "Ignored")
    | "pending" -> "dropped"
    | other -> other

let readStryker (path: string) =
    use doc = JsonDocument.Parse(File.ReadAllText path)
    let files = doc.RootElement.GetProperty "files"

    [ for f in files.EnumerateObject() do
          let file = resolveFile f.Name
          let source = f.Value.GetProperty("source").GetString().Split('\n')

          for m in f.Value.GetProperty("mutants").EnumerateArray() do
              let loc = m.GetProperty "location"
              let sl = loc.GetProperty("start").GetProperty("line").GetInt32()
              let sc = loc.GetProperty("start").GetProperty("column").GetInt32()
              let el = loc.GetProperty("end").GetProperty("line").GetInt32()
              let ec = loc.GetProperty("end").GetProperty("column").GetInt32()

              // For a mutant spanning several lines (e.g. a method in a multi-line query chain), score it on
              // the line where its text first differs from the original, not on the line where the span starts.
              let replacementRaw =
                  match m.TryGetProperty "replacement" with
                  | true, r -> r.GetString() |> Option.ofObj |> Option.defaultValue ""
                  | _ -> ""

              // Columns past the end of a line (tabs, CRLF or BOM differences in the stored source) clamp to the
              // line end instead of throwing.
              let lineAt l = if l >= 1 && l <= source.Length then source.[l - 1] else ""
              let from (line: string) (col: int) = line.Substring(min (max 0 (col - 1)) line.Length)

              let changedLine =
                  if sl >= 1 && sl < el && el <= source.Length then
                      let span =
                          [ yield from (lineAt sl) sc
                            for l in sl + 1 .. el - 1 -> source.[l - 1]
                            yield (lineAt el).Substring(0, min (max 0 (ec - 1)) (lineAt el).Length) ]
                          |> String.concat "\n"

                      let n = min span.Length replacementRaw.Length
                      let i = Seq.init n id |> Seq.tryFind (fun i -> span.[i] <> replacementRaw.[i]) |> Option.defaultValue n
                      sl + (span.Substring(0, i) |> Seq.filter ((=) '\n') |> Seq.length)
                  else
                      sl

              let original =
                  let rest = from (lineAt sl) sc
                  if sl = el then rest.Substring(0, min (max 0 (ec - sc)) rest.Length) else rest

              let replacement = replacementRaw

              let name = m.GetProperty("mutatorName").GetString()

              // An empty replacement (an IL-level mutant has no source text of its own) is classified by name alone.
              // Instar's Empty, List, Format and StringMethod by their names: the text rules would read Empty's
              // replacement as a module function (`Seq.empty`) or a string literal (`""`), List's (an operand) as
              // anything, Format's as a string, and StringMethod's (`this.Value`, `StringComparison.Ordinal`) as a
              // module function.
              let kind =
                  if name = "Empty" then
                      "empty"
                  elif name = "List" then
                      "list"
                  elif name = "Format" then
                      "format"
                  elif name = "StringMethod" then
                      "stringmethod"
                  else
                      (if String.IsNullOrWhiteSpace replacement then None else classifyByText original replacement)
                      |> Option.defaultWith (fun () -> classifyByName name)

              { File = file
                Line = changedLine
                Kind = kind
                Status = normalizeStatus (m.GetProperty("status").GetString())
                Description = sprintf "%s: `%s` -> `%s`" name (original.Trim()) (replacement.Trim())
                Introduced = introduced name original replacement } ]

let sabotaFileRx = Regex(@"mutating (\S+): \d+ candidates")
// Any upper-case status after the arrow (KILLED, SURVIVED, BUILD FAILED, TIMEOUT...); normalizeStatus maps it.
let sabotaMutantRx = Regex(@"\[\d+/\d+\]\s+ln\.\s+(\d+)\s+testing\s+(\S+)\s+->\s+([A-Z][A-Z ]*[A-Z])")

let readSabota (path: string) =
    // Each line with the file being mutated when it was printed: a "mutating <file>" line starts the next file.
    File.ReadAllLines path
    |> Array.toList
    |> List.mapFold
        (fun current line ->
            let fm = sabotaFileRx.Match line
            if fm.Success then None, resolveFile fm.Groups.[1].Value else Some(current, line), current)
        ""
    |> fst
    |> List.choose id
    |> List.choose (fun (current, line) ->
        let mm = sabotaMutantRx.Match line

        if not mm.Success && Regex.IsMatch(line, @"\bln\.\s+\d+\s+testing\b") then
            eprintfn "warning: unparsed Sabota mutant line: %s" line

        if mm.Success then
            let name = mm.Groups.[2].Value

            Some
                { File = current
                  Line = int mm.Groups.[1].Value
                  Kind = classifyByName name
                  Status = normalizeStatus mm.Groups.[3].Value
                  Description = name
                  Introduced = introduced name "" "" }
        else
            None)

/// Merge reports from several runs over the same code (e.g. one run per test project).
/// The same mutant is identified by file, line, description and its order on that line;
/// it counts as killed if any run killed it.
let mergeRuns (runs: Mutant list list) =
    let rank =
        function
        | "killed" -> 0
        | "survived" -> 1
        | "nocover" -> 2
        | "dropped" -> 3
        | _ -> 4

    let keyed (run: Mutant list) =
        run
        |> List.groupBy (fun m -> m.File, m.Line, m.Description)
        |> List.collect (fun (k, ms) -> ms |> List.mapi (fun i m -> (k, i), m))

    runs
    |> List.collect keyed
    |> List.groupBy fst
    |> List.map (fun (_, ms) -> ms |> List.map snd |> List.minBy (fun m -> rank m.Status))

let mutants =
    let runs =
        (argValues "--stryker" |> List.map readStryker) @ (argValues "--sabota" |> List.map readSabota)

    if not (argValues "--stryker").IsEmpty && not (argValues "--sabota").IsEmpty then
        failwith "score one tool per scorecard: don't mix --stryker and --sabota"

    let merged =
        match runs with
        | [] -> failwith "at least one --stryker <report.json> or --sabota <console.txt> is required"
        | [ single ] -> single
        | many -> mergeRuns many

    merged |> List.filter (fun m -> not (isExcluded m.File))

// ---------- scoring ----------

type Outcome =
    | Correct
    | Equivalent
    | FalseKill
    | FalseSurvivor
    | UnexpectedKill // killed where the marker expects no-coverage or a drop
    | OtherWrong
    | WrongNoCover
    | UnexpectedNoCover
    | UnexpectedMutant
    | DroppedExpectedRun
    | Unscored
    | Unmarked
    | InSignatureFile

/// The text of a narrow key `kind(text)`, if `key` is one for `kind`.
let narrowText (kind: string) (key: string) =
    if key.StartsWith(kind + "(") && key.EndsWith ")" then Some(key.Substring(kind.Length + 1, key.Length - kind.Length - 2))
    else None

let expectedFor (site: Site) (kind: string) (introducedToken: string) =
    // The most specific narrow key wins: the longest text the mutant introduces.
    let narrow =
        site.Spec
        |> Map.toList
        |> List.choose (fun (key, statuses) ->
            narrowText kind key |> Option.filter (fun t -> introduces t introducedToken) |> Option.map (fun t -> t, statuses))
        |> List.sortByDescending (fun (t, _) -> t.Length)
        |> List.tryHead
        |> Option.map snd

    match narrow with
    | Some s -> s
    | None ->
        match site.Spec.TryFind kind with
        | Some s -> s
        | None -> site.Spec.TryFind "*" |> Option.defaultValue (set [ "any" ])

let judge (m: Mutant) =
    if m.File.EndsWith ".fsi" then
        InSignatureFile
    else
        match siteIndex.TryGetValue((m.File, m.Line)) with
        | false, _ -> Unmarked
        | true, site ->
            let expected = expectedFor site m.Kind m.Introduced

            if expected.Contains "any" then Unscored
            elif expected.Contains m.Status then Correct
            elif m.Status = "survived" && expected.Contains "equiv" then Equivalent
            elif expected = set [ "none" ] || (expected.Contains "none" && expected.Count = 1) then UnexpectedMutant
            elif m.Status = "dropped" then DroppedExpectedRun
            elif m.Status = "killed" && (expected.Contains "survived" || expected.Contains "equiv") then FalseKill
            elif m.Status = "killed" then UnexpectedKill
            elif m.Status = "survived" && expected.Contains "killed" then FalseSurvivor
            elif m.Status = "nocover" && expected.Contains "killed" then WrongNoCover
            elif m.Status = "nocover" then UnexpectedNoCover
            elif expected.Contains "none" then UnexpectedMutant
            elif m.Status = "survived" then FalseSurvivor
            else OtherWrong

let judged = mutants |> List.map (fun m -> m, judge m)

/// A site expects at least one mutant unless its `*` spec allows none/dropped/any. A marker without `*`
/// (`statement=equiv`, `string=none`) expects one only if some entry does.
let siteNeedsMutant (s: Site) =
    let expectsRun (statuses: Set<string>) =
        not (statuses.Contains "none" || statuses.Contains "dropped" || statuses.Contains "any")

    match s.Spec.TryFind "*" with
    | Some star -> expectsRun star
    | None -> s.Spec |> Map.exists (fun _ statuses -> expectsRun statuses)

let mutatedSites = mutants |> List.map (fun m -> m.File, m.Line) |> Set.ofList

/// Narrow keys expecting a run that no reported mutant matched: the specific mutant the marker exists for never ran.
let unmatchedNarrowKeys =
    [ for site in sites do
          for KeyValue(key, statuses) in site.Spec do
              let paren = key.IndexOf '('
              if paren > 0 && not (statuses.Contains "none" || statuses.Contains "dropped" || statuses.Contains "any") then
                  let kind = key.Substring(0, paren)
                  let text = (narrowText kind key).Value
                  let hit = mutants |> List.exists (fun m -> m.File = site.File && m.Line = site.Line && m.Kind = kind && introduces text m.Introduced)
                  if not hit then yield site, key ]

let missedSites =
    sites |> List.filter (fun s -> siteNeedsMutant s && not (mutatedSites.Contains(s.File, s.Line)))

// ---------- report ----------

let out = Text.StringBuilder()
let w (s: string) = out.AppendLine s |> ignore

let count o (xs: (Mutant * Outcome) list) =
    xs |> List.filter (fun (_, x) -> x = o) |> List.length

w "# Mutation tool scorecard"
w ""
w (sprintf "- **Source:** `%s`" (Path.GetFileName sourceRoot))
w (sprintf "- **Report:** `%s`" (argValues "--stryker" @ argValues "--sabota" |> List.map Path.GetFileName |> String.concat ", "))
w (sprintf "- **Generated:** %s" (DateTime.Now.ToString "yyyy-MM-dd HH:mm"))

if not excluded.IsEmpty then
    w (sprintf "- **Excluded from scoring:** %s" (excluded |> List.map (sprintf "`%s`") |> String.concat ", "))
w ""
w "## Summary"
w ""
w "| Metric | Count |"
w "|---|---|"
w (sprintf "| Marked sites | %d |" sites.Length)
w (sprintf "| Sites that should get a mutant | %d |" (sites |> List.filter siteNeedsMutant |> List.length))
w (sprintf "| ...of which got none (missed sites) | %d |" missedSites.Length)
w (sprintf "| Mutants reported | %d |" mutants.Length)
w (sprintf "| Correct verdicts | %d |" (count Correct judged))
w (sprintf "| Equivalent mutants (survived, as expected) | %d |" (count Equivalent judged))
w (sprintf "| False kills | %d |" (count FalseKill judged))
w (sprintf "| False survivors | %d |" (count FalseSurvivor judged))
w (sprintf "| Killed where no-coverage or a drop was expected | %d |" (count UnexpectedKill judged))
w (sprintf "| Other wrong verdicts | %d |" (count OtherWrong judged))
w (sprintf "| Reported no-coverage, but tests run it | %d |" (count WrongNoCover judged))
w (sprintf "| Other unexpected no-coverage | %d |" (count UnexpectedNoCover judged))
w (sprintf "| Mutants where none were expected | %d |" (count UnexpectedMutant judged))
w (sprintf "| Dropped (compile error) where a run was expected | %d |" (count DroppedExpectedRun judged))
w (sprintf "| Mutants in .fsi files | %d |" (count InSignatureFile judged))
w (sprintf "| Mutants on unmarked lines | %d |" (count Unmarked judged))
if not unmatchedNarrowKeys.IsEmpty then
    w (sprintf "| Narrow marker keys no mutant matched | %d |" unmatchedNarrowKeys.Length)
w ""
w "## By file"
w ""
w "| File | Sites | Missed | Mutants | Correct | Equiv | False kill | False survivor | Wrong no-cover | Unexpected | Unmarked |"
w "|---|---|---|---|---|---|---|---|---|---|---|"

for file in sites |> List.map (fun s -> s.File) |> List.distinct |> List.sort do
    let fileSites = sites |> List.filter (fun s -> s.File = file)
    let fileJudged = judged |> List.filter (fun (m, _) -> m.File = file)
    let missed = missedSites |> List.filter (fun s -> s.File = file) |> List.length

    w (
        sprintf
            "| %s | %d | %d | %d | %d | %d | %d | %d | %d | %d | %d |"
            file
            fileSites.Length
            missed
            fileJudged.Length
            (count Correct fileJudged)
            (count Equivalent fileJudged)
            (count FalseKill fileJudged)
            (count FalseSurvivor fileJudged)
            (count WrongNoCover fileJudged)
            (count UnexpectedMutant fileJudged + count UnexpectedNoCover fileJudged + count DroppedExpectedRun fileJudged
             + count UnexpectedKill fileJudged + count OtherWrong fileJudged)
            (count Unmarked fileJudged)
    )

let section title (outcomes: Outcome list) =
    let rows = judged |> List.filter (fun (_, o) -> List.contains o outcomes)

    if not rows.IsEmpty then
        w ""
        w (sprintf "## %s" title)
        w ""

        for m, o in rows |> List.sortBy (fun (m, _) -> m.File, m.Line) do
            w (sprintf "- `%s:%d` (%A, kind `%s`, status `%s`): %s" m.File m.Line o m.Kind m.Status m.Description)

section "Wrong verdicts" [ FalseKill; FalseSurvivor; UnexpectedKill; OtherWrong; WrongNoCover; UnexpectedNoCover; DroppedExpectedRun ]
section "Mutants where none were expected" [ UnexpectedMutant; InSignatureFile ]

if not missedSites.IsEmpty then
    w ""
    w "## Missed sites (no mutant generated)"
    w ""

    for s in missedSites do
        w (sprintf "- `%s:%d`: `%s`" s.File s.Line s.Text)

if not unmatchedNarrowKeys.IsEmpty then
    w ""
    w "## Narrow marker keys no mutant matched"
    w ""

    for s, key in unmatchedNarrowKeys do
        w (sprintf "- `%s:%d` `%s`: `%s`" s.File s.Line key s.Text)

section "Mutants on unmarked lines (not scored)" [ Unmarked ]

let text = out.ToString()

match argValue "--out" with
| Some p ->
    File.WriteAllText(p, text)
    printfn "Scorecard written to %s" p
| None -> printf "%s" text
