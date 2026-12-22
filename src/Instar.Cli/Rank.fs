/// `instar rank` and `instar run --rank` (M4 decisions D1 and D2): the reports' survivors, the prompts, what would be
/// sent and to which command, and consent, which every path that sends goes through. No process of the provider is
/// started before consent is given, not even its `--version`: until then the command is only looked up on PATH.
///
/// Two parts are seams that M4's T5 fills in: the prompt (`minimalPrompt`: the file and the change; T5 adds D4's test
/// excerpts, `statusReason` and limits) and what follows consent (`judgeAll`: one call per survivor in report order;
/// T5 adds D5's output, D7's order and 4 calls at a time).
module Instar.Cli.Rank

open System
open System.Globalization
open System.IO
open System.Text
open System.Threading
open Instar.Ai
open Instar.Ai.Provider
open Instar.Config
open Instar.Config.Settings
open Instar.Report
open Instar.Report.Model
open Instar.Report.Read
open Instar.Report.Combine

/// How ranking was asked for: `--dry-run`, `--consent`.
type Options = { DryRun: bool; Consent: bool }

let noOptions = { DryRun = false; Consent = false }

/// The terminal Instar runs on, if it does: where the question is asked and answered.
type Terminal =
    {
        /// Standard input and output are both a terminal.
        IsInteractive: bool
        /// One line of the answer; None at the end of input.
        ReadLine: unit -> string option
    }

/// What ranking needs from outside Instar: tests replace each part.
type World =
    {
        Terminal: Terminal
        /// The folder the consent store is in, or why there is none.
        ConsentFolder: unit -> Result<string, string>
        /// Runs and finds the provider's command.
        Machine: Claude.Machine
        Now: unit -> DateTime
    }

/// This machine: the console, the user's configuration folder, real processes.
let world =
    {
        Terminal =
            {
                IsInteractive = not Console.IsInputRedirected && not Console.IsOutputRedirected
                ReadLine = fun () -> Console.ReadLine() |> Option.ofObj
            }
        ConsentFolder = Consent.folder
        Machine = Claude.machine
        Now = fun () -> DateTime.Now
    }

/// Each call's own ceiling (D7): the smaller of this and what is left of the ranking's cap.
let perCallCeilingUsd = 0.50m

/// Survivors failing in a row that stop the ranking (D3: a login that expired, a plan limit).
let failuresInARow = 3

// ---------------------------------------------------------------- the survivors

/// A survivor of the combined reports.
type Survivor =
    {
        File: CombinedFile
        Mutant: CombinedMutant
        /// The first report that has it.
        Report: InputReport
        /// Its id in that report.
        Id: string
        /// The file's full path: as the report gives it when absolute (Stryker.NET), else under the report's project
        /// root (Instar), else under the working folder.
        FullPath: string
    }

let private fullPath (workingDirectory: string) (report: InputReport) (path: string) =
    if Path.IsPathRooted path then
        Path.GetFullPath path
    else
        Path.GetFullPath(Path.Combine(report.ProjectRoot |> Option.defaultValue workingDirectory, path))

let survivors (workingDirectory: string) (combined: Combined) =
    Combine.survivors combined
    |> List.map (fun (file, m) ->
        let report, mutant = List.head m.From

        {
            File = file
            Mutant = m
            Report = report
            Id = mutant.Id
            FullPath = fullPath workingDirectory report file.Path
        })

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

/// A file's path with the links in its folders resolved; as it is when its folder doesn't exist here.
let private physicalFile (full: string) =
    match Path.GetDirectoryName full with
    | null
    | "" -> full
    | folder ->
        try
            Path.Combine(Paths.physical folder, Path.GetFileName full)
        with :? ArgumentException ->
            full

/// Whether `ai.exclude` names a file, from its full path and, for a report's file, the path as the report gives it. A
/// pattern is matched against every spelling of the path that can be put relative to its folder: the full path, the
/// same with links resolved, and the report's path when relative. A file outside the pattern's folder (a report from
/// another machine or checkout) is matched on each tail of its path too, so `src/Secret/**` excludes
/// `/elsewhere/repo/src/Secret/Keys.cs`. Matching more is the safe side: a file either way is never sent.
let isExcluded (settings: Settings) (full: string) (asGiven: string option) =
    let spellings = [ full; physicalFile full ] |> List.distinct

    let outside (relative: string) =
        relative = ".."
        || relative.StartsWith "../"
        || relative.StartsWith "..\\"
        || Path.IsPathRooted relative

    let tails (path: string) =
        let parts =
            path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries)

        [ for i in 0 .. parts.Length - 1 -> String.Join("/", parts[i..]) ]

    settings.Ai.Exclude
    |> List.exists (fun p ->
        let relatives = spellings |> List.map (fun f -> Path.GetRelativePath(p.Base, f))
        let inside = relatives |> List.filter (outside >> not)

        let candidates =
            [
                // Outside the folder too: a pattern may be an absolute path, matched as `../..`.
                yield! relatives
                match asGiven with
                | Some g when not (Path.IsPathRooted g) -> g
                | _ -> ()
                if inside.IsEmpty then
                    yield! tails full
            ]

        candidates |> List.exists (Glob.isMatch Run.ignoreCase p.Pattern))

// ---------------------------------------------------------------- the prompt (T5's seam)

/// What one call sends.
type Prompt =
    {
        SystemPrompt: string
        /// Sent on stdin, as it stands.
        Text: string
        /// The full paths of the files whose code is in the prompt.
        Files: string list
    }

/// Builds a survivor's prompt; `maySend` says whether a file's code may go into it (`ai.exclude`). Error: why the
/// survivor can't be asked about.
type Builder = (string -> bool) -> Survivor -> Result<Prompt, string>

let private languageOf (language: string) =
    match language.ToLowerInvariant() with
    | "fsharp"
    | "fs"
    | "f#" -> Some SystemPrompt.FSharp
    | "csharp"
    | "cs"
    | "c#" -> Some SystemPrompt.CSharp
    | _ -> None

/// A file's lines, without the empty one after its final line end.
let private lines (text: string) =
    let all = text.Replace("\r\n", "\n").Split('\n')

    if all.Length > 1 && Array.last all = "" then
        all[.. all.Length - 2]
    else
        all

let private numbered (ls: string array) =
    ls |> Array.mapi (fun i l -> sprintf "%4d  %s" (i + 1) l) |> String.concat "\n"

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

/// The path the prompt names a file by: relative to the report's project root, else to the repository's, else the
/// file's name. Never a full path, which would carry the machine's folders and the user's name.
let private promptPath (repository: string) (s: Survivor) =
    let under (root: string) =
        let relative = Path.GetRelativePath(root, s.FullPath)

        if relative.StartsWith ".." || Path.IsPathRooted relative then
            None
        else
            Some(relative.Replace('\\', '/'))

    s.Report.ProjectRoot
    |> Option.bind under
    |> Option.orElse (under repository)
    |> Option.defaultValue (Path.GetFileName s.FullPath)

/// T4's prompt, the part of D4's that the dry run and consent need: the system prompt for the file's language, the
/// file whole with line numbers, and the mutant's lines before and after. T5 makes it D4's (statusReason, the tests'
/// names and excerpts, the 64 KB limit).
let minimalPrompt (repository: string) : Builder =
    fun maySend s ->
        let m = s.Mutant
        let start, finish = m.Key.Start, m.Key.End
        let source = lines s.File.Source

        match languageOf s.File.Language, m.Key.Replacement with
        | None, _ -> Error $"its file is {s.File.Language}: Instar ranks F# and C#"
        | _, None -> Error "the report gives no replacement for it"
        | _ when not (maySend s.FullPath) -> Error "its file is in ai.exclude"
        | _ when
            start.Line < 1
            || finish.Line > source.Length
            || finish.Line < start.Line
            || start.Column < 1
            || start.Column - 1 > source[start.Line - 1].Length
            ->
            Error "its location is outside its file's source"
        | Some language, Some replacement ->
            let before = source[start.Line - 1 .. finish.Line - 1]
            let prefix = source[start.Line - 1].Substring(0, start.Column - 1)
            let last = source[finish.Line - 1]
            let suffix = last.Substring(min last.Length (max 0 (finish.Column - 1)))
            let after = lines (prefix + replacement + suffix)

            let fence =
                match language with
                | SystemPrompt.FSharp -> "fsharp"
                | SystemPrompt.CSharp -> "csharp"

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

            Ok
                {
                    SystemPrompt = SystemPrompt.forLanguage language
                    Text =
                        $"Source file `{promptPath repository s}` (with line numbers):\n\n```{fence}\n{numbered source}\n```"
                        + $"\n\nThe mutant ({m.Key.Mutator}) changes {where}:\n\n```diff\n{diff}\n```"
                    Files = [ s.FullPath ]
                }

// ---------------------------------------------------------------- the plan

/// One call to make.
type Call =
    {
        /// From 1, in the order the calls are made.
        Number: int
        Survivor: Survivor
        Prompt: Prompt
        /// Where its prompt is saved: the exact bytes sent on stdin.
        PromptFile: string
    }

/// A survivor not asked about, and why.
type NotSent = { Survivor: Survivor; Reason: string }

type Plan =
    {
        Reports: InputReport list
        Calls: Call list
        NotSent: NotSent list
        /// NoCoverage mutants: untested, not sent (D1).
        NoCoverage: int
        /// `.instar/rank/<time>/`.
        Folder: string
    }

/// Claims `<output>/rank/<local time>/`: a second ranking in the same second gets the next suffix.
let private claimFolder (output: string) (now: DateTime) =
    Instar.Build.InstrumentedBuild.prepareOutput output
    let stamp = now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)

    Seq.initInfinite (fun i -> Path.Combine(output, "rank", (if i = 0 then stamp else $"{stamp}-{i + 1}")))
    |> Seq.pick (fun folder ->
        Directory.CreateDirectory(Path.Combine(folder, "prompts")) |> ignore

        try
            File.Open(Path.Combine(folder, "summary.txt"), FileMode.CreateNew).Dispose()
            Some folder
        with :? IOException when File.Exists(Path.Combine(folder, "summary.txt")) ->
            None)

let private utf8 = UTF8Encoding(false)

/// Plans the ranking and writes every prompt it would send to `<folder>/prompts/`: survivors whose files
/// `ai.exclude` names, or that a prompt can't be made for, aren't sent; nor are those over `ai.maxCalls`.
let plan (settings: Settings) (now: DateTime) (build: Builder) (combined: Combined) : Plan =
    let all = survivors settings.WorkingDirectory combined
    let maySend (file: string) = not (isExcluded settings file None)

    let built =
        all
        |> List.map (fun s ->
            if isExcluded settings s.FullPath (Some s.File.Path) then
                s, Error "its file is in ai.exclude"
            else
                match build maySend s with
                | Ok p when p.Files |> List.exists (maySend >> not) ->
                    s, Error "its prompt would carry a file in ai.exclude"
                | result -> s, result)

    let sendable =
        built
        |> List.choose (fun (s, r) -> r |> Result.toOption |> Option.map (fun p -> s, p))

    let unsendable =
        built
        |> List.choose (fun (s, r) ->
            match r with
            | Error reason -> Some { Survivor = s; Reason = reason }
            | Ok _ -> None)

    let within, over =
        sendable |> List.splitAt (min settings.Ai.MaxCalls sendable.Length)

    let folder = claimFolder settings.Output now
    let prompts = Path.Combine(folder, "prompts")

    let calls =
        within
        |> List.mapi (fun i (s, p) ->
            let file = Path.Combine(prompts, $"{i + 1:D4}.txt")
            File.WriteAllText(file, p.Text, utf8)

            {
                Number = i + 1
                Survivor = s
                Prompt = p
                PromptFile = file
            })

    {
        Reports = combined.Reports
        Calls = calls
        NotSent =
            unsendable
            @ (over
               |> List.map (fun (s, _) ->
                   {
                       Survivor = s
                       Reason = $"over the cap of {settings.Ai.MaxCalls} calls (ai.maxCalls)"
                   }))
        NoCoverage =
            Combine.mutants combined
            |> List.filter (fun (_, m) -> m.Status = NoCoverage)
            |> List.length
        Folder = folder
    }

// ---------------------------------------------------------------- what is sent

let private usd (amount: decimal) =
    "$" + amount.ToString("0.00####", CultureInfo.InvariantCulture)

let private count (n: int) =
    n.ToString("N0", CultureInfo.InvariantCulture)

let private plural (n: int) (noun: string) =
    if n = 1 then $"1 {noun}" else $"{count n} {noun}s"

/// An argument as a shell would need it, so the line can be read and copied.
let private quoted (argument: string) =
    if argument = "" then
        "\"\""
    elif
        argument
        |> Seq.forall (fun c -> Char.IsLetterOrDigit c || "-_./:=@+,".Contains c)
    then
        argument
    else
        "'" + argument.Replace("'", "'\\''") + "'"

/// The system prompts' files, by text: one per language among the calls.
let private systemPromptFiles (plan: Plan) =
    plan.Calls
    |> List.map (fun c ->
        c.Prompt.SystemPrompt,
        (match languageOf c.Survivor.File.Language with
         | Some SystemPrompt.CSharp -> "csharp"
         | _ -> "fsharp"))
    |> List.distinctBy fst
    |> List.map (fun (text, language) -> text, Path.Combine(plan.Folder, "prompts", $"system-{language}.txt"))

/// The command line a call runs, with the system prompt and the schema shown by the files holding them.
let private commandLine (plan: Plan) (provider: Provider) (call: Call) =
    let request =
        {
            SystemPrompt = call.Prompt.SystemPrompt
            Prompt = call.Prompt.Text
            MaxCostUsd = perCallCeilingUsd
        }

    let files = systemPromptFiles plan |> Map.ofList

    let relative (file: string) =
        Path.GetRelativePath(plan.Folder, file).Replace('\\', '/')

    provider.CommandLine request
    |> List.map (fun argument ->
        match Map.tryFind argument files with
        | Some file -> $"<{relative file}>"
        | None when argument = Verdict.schema -> "<schema.json>"
        | None -> quoted argument)
    |> String.concat " "

/// What would be sent and to which command, as printed before anything is (D2), and kept in `summary.txt`.
let summary (settings: Settings) (provider: Provider) (located: Result<string, string>) (plan: Plan) =
    let here = shown settings.WorkingDirectory
    let calls = plan.Calls

    let files =
        calls
        |> List.collect (fun c -> c.Prompt.Files)
        |> List.countBy id
        |> List.sortBy fst

    let promptBytes = calls |> List.sumBy (fun c -> utf8.GetByteCount c.Prompt.Text)

    let withEach =
        calls
        |> List.sumBy (fun c -> utf8.GetByteCount c.Prompt.SystemPrompt + utf8.GetByteCount Verdict.schema)

    let shownFiles = 20

    let notSent =
        plan.NotSent
        |> List.countBy (fun n -> n.Reason)
        |> List.map (fun (reason, n) -> $"{count n} {reason}")

    [
        $"""Survivors: {count (calls.Length + plan.NotSent.Length)} in {plural plan.Reports.Length "report"}{(if plan.NoCoverage > 0 then
                                                                                                                  $"; {count plan.NoCoverage} without coverage, untested, aren't sent"
                                                                                                              else
                                                                                                                  "")}:"""
        // The reports' paths are as messages show them already.
        for r in plan.Reports do
            $"             {r.Path}"
        match located, calls with
        | Ok _, first :: _ -> $"Command:   {commandLine plan provider first}"
        | Ok program, [] -> $"Command:   {program}"
        | Error e, _ -> $"Command:   none found: {e}"
        $"           {provider.Description}"
        $"Model:     {settings.Ai.Model} at {settings.Ai.Effort} effort. The CLI may also use its provider's other models for its own work, with what it sends them not shown, so code may reach them too."
        $"Calls:     {count calls.Length}, one per survivor (caps: {count settings.Ai.MaxCalls} calls and {usd settings.Ai.MaxCostUsd}, ai.maxCalls and ai.maxCostUsd; each call at most {usd perCallCeilingUsd})"
        if not notSent.IsEmpty then
            $"""Not sent:  {String.Join("; ", notSent)}"""
        $"""Files:     {plural files.Length "file"} whose code goes out:"""
        for file, n in List.truncate shownFiles files do
            $"""             {here file} ({plural n "survivor"})"""
        if files.Length > shownFiles then
            $"""             and {count (files.Length - shownFiles)} more, all in {here (Path.Combine(plan.Folder, "summary.txt"))}"""
        $"Bytes:     {count (promptBytes + withEach)} in all: {count promptBytes} of prompts, and {count withEach} of the system prompt and schema sent with each call"
        $"""Prompts:   {here (Path.Combine(plan.Folder, "prompts"))}/, each the exact bytes a call sends on stdin"""
    ],
    // The whole list, for the file.
    [
        if files.Length > shownFiles then
            ""
            "Every file whose code goes out:"

            for file, n in files do
                $"""  {here file} ({plural n "survivor"})"""
    ]

/// Writes the summary, the system prompts, the schema, the command line and the prompts' index into the plan's folder.
let private writeRecord
    (settings: Settings)
    (provider: Provider)
    (plan: Plan)
    (lines: string list)
    (more: string list)
    =
    let file name = Path.Combine(plan.Folder, name)
    File.WriteAllText(file "summary.txt", String.concat "\n" (lines @ more) + "\n", utf8)
    File.WriteAllText(file "schema.json", Verdict.schema + "\n", utf8)

    for text, path in systemPromptFiles plan do
        File.WriteAllText(path, text, utf8)

    match plan.Calls with
    | first :: _ -> File.WriteAllText(file "command-line.txt", commandLine plan provider first + "\n", utf8)
    | [] -> ()

    let here = shown settings.WorkingDirectory

    let index =
        [
            "call\treport\tmutant\tfile\tline\tmutator"
            for c in plan.Calls do
                let s = c.Survivor
                $"{c.Number}\t{s.Report.Path}\t{s.Id}\t{here s.FullPath}\t{s.Mutant.Key.Start.Line}\t{s.Mutant.Key.Mutator}"
        ]

    File.WriteAllText(Path.Combine(plan.Folder, "prompts", "index.tsv"), String.concat "\n" index + "\n", utf8)

// ---------------------------------------------------------------- after consent (T5's seam)

/// Asks the provider about each call in order (T4's step; T5 makes it D5's and D7's): each call's ceiling is the
/// smaller of $0.50 and what is left of `ai.maxCostUsd`, what a killed call may have spent counts as spent, and three
/// failures in a row stop it.
let judgeAll (settings: Settings) (provider: Provider) (plan: Plan) (interrupt: CancellationToken) (out: TextWriter) =
    let here = shown settings.WorkingDirectory
    let total = plan.Calls.Length

    let place (s: Survivor) =
        $"{here s.FullPath}:{s.Mutant.Key.Start.Line} {s.Mutant.Key.Mutator}"

    let rec go (calls: Call list) (spent: decimal) (inARow: int) (ranked: int) (failed: int) =
        let left = settings.Ai.MaxCostUsd - spent

        match calls with
        | [] -> ranked, failed, 0, spent
        | _ when inARow >= failuresInARow ->
            out.WriteLine $"Stopped after {failuresInARow} failures in a row: the rest aren't ranked."
            ranked, failed, calls.Length, spent
        | _ when left <= 0m ->
            out.WriteLine
                $"The cost cap, {usd settings.Ai.MaxCostUsd} (ai.maxCostUsd), is spent: the rest aren't ranked."

            ranked, failed, calls.Length, spent
        | call :: rest ->
            interrupt.ThrowIfCancellationRequested()

            let request =
                {
                    SystemPrompt = call.Prompt.SystemPrompt
                    Prompt = call.Prompt.Text
                    MaxCostUsd = min perCallCeilingUsd left
                }

            match provider.Judge request interrupt with
            | Ok answer ->
                let j = answer.Judgement

                out.WriteLine
                    $"[{call.Number}/{total}] {place call.Survivor}: {Verdict.name j.Verdict} {j.Confidence:F2}: {j.DistinguishingInput}"

                go rest (spent + answer.CostUsd) 0 (ranked + 1) failed
            | Error e ->
                out.WriteLine $"[{call.Number}/{total}] {place call.Survivor}: not ranked: {JudgeError.message e}"
                go rest (spent + e.CostUsd + e.UnreportedUpToUsd) (inARow + 1) ranked (failed + 1)

    let ranked, failed, stopped, spent = go plan.Calls 0m 0 0 0

    out.WriteLine
        $"Ranked {count ranked} of {count total}; {count (failed + stopped)} not ranked; {usd (Math.Round(spent, 4))} spent, as the provider reported."

// ---------------------------------------------------------------- the commands

/// How a ranking ended.
type Ended =
    /// Ranked, or a dry run.
    | Done
    /// Nothing was sent, for want of consent: the reason, printed already.
    | Refused
    /// It couldn't start: the problems.
    | Failed of string list
    | Interrupted

/// Every report a name or glob names, as full paths: a glob (`*`, `**`, `?`) is matched below the folders before its
/// first wildcard.
let private expand (workingDirectory: string) (name: string) : Result<string list, string> =
    if name.IndexOfAny [| '*'; '?' |] < 0 then
        Ok [ Path.GetFullPath(Path.Combine(workingDirectory, name)) ]
    else
        let parts = name.Replace('\\', '/').Split '/'
        let fixedParts = parts |> Array.takeWhile (fun p -> p.IndexOfAny [| '*'; '?' |] < 0)
        let start = String.Join("/", fixedParts)

        let folder =
            Path.GetFullPath(Path.Combine(workingDirectory, (if start = "" then "." else start)))

        let rest = String.Join("/", parts |> Array.skip fixedParts.Length)

        let found =
            if Directory.Exists folder then
                Directory.EnumerateFiles(
                    folder,
                    "*",
                    EnumerationOptions(
                        RecurseSubdirectories = true,
                        IgnoreInaccessible = true,
                        // Dot folders too, `.instar` among them: on Unix they count as hidden.
                        AttributesToSkip = FileAttributes.None
                    )
                )
                |> Seq.filter (fun f -> Glob.isMatch Run.ignoreCase rest (Path.GetRelativePath(folder, f)))
                |> Seq.sort
                |> List.ofSeq
            else
                []

        if found.IsEmpty then
            Error $"{name} matches no report"
        else
            Ok found

/// The last run's JSON report in Instar's folder: the newest `runs/*/mutation-report.json`.
let lastReport (output: string) =
    let runs = Path.Combine(output, "runs")

    if Directory.Exists runs then
        Directory.GetDirectories runs
        |> Array.map (fun d -> Path.Combine(d, "mutation-report.json"))
        |> Array.filter File.Exists
        |> Array.sortBy File.GetLastWriteTimeUtc
        |> Array.tryLast
    else
        None

/// The reports a command line names, or the last run's when it names none.
let reportsFor (settings: Settings) (names: string list) : Result<string list, string list> =
    match names with
    | [] ->
        match lastReport settings.Output with
        | Some report -> Ok [ report ]
        | None ->
            Error
                [
                    $"no report named, and no run's report in {shown settings.WorkingDirectory settings.Output}: name the reports to rank, or run `instar run` first"
                ]
    | names ->
        let results = names |> List.map (expand settings.WorkingDirectory)

        match
            results
            |> List.choose (fun r ->
                match r with
                | Error e -> Some e
                | Ok _ -> None)
        with
        | [] -> Ok(results |> List.collect (Result.defaultValue []) |> List.distinct)
        | problems -> Error problems

/// Reads and combines the reports (D8): Error names the report at fault.
let private combined (settings: Settings) (reports: string list) =
    let here = shown settings.WorkingDirectory

    let read =
        reports
        |> List.map (fun path ->
            Read.readFile path
            |> Result.map (fun (r: InputReport) -> { r with Path = here r.Path })
            |> Result.mapError ReadError.message)

    match
        read
        |> List.choose (fun r ->
            match r with
            | Error e -> Some e
            | Ok _ -> None)
    with
    | [] ->
        Combine.combine (read |> List.choose Result.toOption)
        |> Result.mapError (fun e -> [ CombineError.message e ])
    | problems -> Error problems

/// The claude CLI's settings from instar.json's `ai` object.
let private claudeSettings (settings: Settings) =
    { Claude.defaults settings.Ai.Model with
        Command = settings.Ai.Command
        Effort = settings.Ai.Effort
    }

/// The claude provider for the settings, on the world's machine.
let provider (world: World) (settings: Settings) =
    Claude.providerWith world.Machine (claudeSettings settings)

/// The consent store's entries as they are before a run, for `run --rank` (which needs them then and after).
type Prior = Consent.Key -> bool

/// Ranks the reports given: plans, writes the prompts, prints what would be sent, and sends only with consent.
/// `prior`: whether consent kept now also counts (for `run --rank`, whether it was kept before the run).
let private executeUnguarded
    (world: World)
    (settings: Settings)
    (options: Options)
    (prior: Prior)
    (reports: string list)
    (interrupt: CancellationToken)
    (out: TextWriter)
    : Ended =
    let claude = provider world settings

    match Claude.validate (claudeSettings settings) with
    | Error e -> Failed [ e ]
    | Ok _ ->
        match combined settings reports with
        | Error problems -> Failed problems
        | Ok combined ->
            let repository = Consent.repositoryRoot settings.WorkingDirectory
            let plan = plan settings (world.Now()) (minimalPrompt repository) combined
            // A PATH lookup only: nothing is started yet.
            let located = claude.Locate()
            let lines, more = summary settings claude located plan
            writeRecord settings claude plan lines more

            let header =
                if options.DryRun then
                    "What a ranking would send:"
                else
                    "What ranking sends:"

            out.WriteLine header

            for line in lines do
                out.WriteLine("  " + line)

            if options.DryRun then
                out.WriteLine "Dry run: nothing was sent."
                Done
            elif plan.Calls.IsEmpty then
                out.WriteLine "Nothing to send."
                Done
            else
                match located with
                | Error e -> Failed [ e ]
                | Ok command ->
                    let key: Consent.Key =
                        {
                            Repository = repository
                            Command = command
                        }

                    let store () =
                        world.ConsentFolder() |> Result.map Consent.store

                    let kept () =
                        store ()
                        |> Result.bind (fun s -> s.Has key)
                        |> Result.map (fun has -> has && prior key)

                    let asked: Consent.Asked =
                        {
                            DryRun = false
                            Flag = options.Consent
                            Terminal = world.Terminal.IsInteractive
                        }

                    let send () =
                        match claude.Check() with
                        | Error e -> Failed [ e ]
                        | Ok available ->
                            out.WriteLine $"Sending to {available.Command} ({available.Version})."

                            try
                                judgeAll settings claude plan interrupt out
                                Done
                            with :? OperationCanceledException ->
                                Interrupted

                    match Consent.decide asked kept with
                    | Consent.DryRun -> Done
                    | Consent.Send _ -> send ()
                    | Consent.Refuse reason ->
                        out.WriteLine $"Nothing was sent: {reason}."
                        out.WriteLine "Run it on a terminal to be asked, or pass --consent to send without being asked."
                        Refused
                    | Consent.Ask ->
                        let file =
                            store ()
                            |> Result.map (fun s -> s.File)
                            |> Result.defaultValue "the configuration folder"

                        out.WriteLine
                            $"Send this code to {command}, for {repository}? Yes is kept in {file}, and `instar rank --withdraw-consent` removes it."

                        out.Write "Send it? [y/N] "
                        out.Flush()

                        let answer = world.Terminal.ReadLine()

                        // Ctrl+C while the question waits is no, whatever was typed before Enter.
                        if Consent.isYes answer && not interrupt.IsCancellationRequested then
                            match store () |> Result.bind (fun s -> s.Give key (world.Now())) with
                            | Ok() -> out.WriteLine $"Consent kept in {file}."
                            | Error e ->
                                out.WriteLine $"WARNING: {e}: this ranking goes ahead, and the next asks again."

                            send ()
                        else
                            out.WriteLine "Nothing was sent."
                            Refused

/// `executeUnguarded`, with a file that can't be written or read (a full disk, a folder without permission) a failure
/// to report, not a crash.
let execute
    (world: World)
    (settings: Settings)
    (options: Options)
    (prior: Prior)
    (reports: string list)
    (interrupt: CancellationToken)
    (out: TextWriter)
    : Ended =
    try
        executeUnguarded world settings options prior reports interrupt out
    with
    | :? IOException
    | :? UnauthorizedAccessException as e -> Failed [ $"the ranking's files can't be read or written: {e.Message}" ]

/// `instar rank --withdraw-consent`: removes the consent kept for the working folder's repository, whatever command.
let withdraw (world: World) (settings: Settings) (out: TextWriter) (err: TextWriter) =
    let repository = Consent.repositoryRoot settings.WorkingDirectory

    match
        world.ConsentFolder()
        |> Result.map Consent.store
        |> Result.bind (fun s -> s.Withdraw repository |> Result.map (fun r -> s, r))
    with
    | Error e ->
        err.WriteLine $"ERROR: {e}"
        ExitCode.CannotRun
    | Ok(store, []) ->
        out.WriteLine $"No consent was kept for {repository} (in {store.File})."
        ExitCode.Success
    | Ok(store, removed) ->
        for e in removed do
            out.WriteLine
                $"""Consent withdrawn for {repository} and {e.Command} (given {e.Given.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}), in {store.File}."""

        ExitCode.Success

/// `instar rank [<report>...]`: its exit code. Without consent nothing is sent and it exits 4 (cannot run).
let rank
    (world: World)
    (settings: Settings)
    (options: Options)
    (names: string list)
    (interrupt: CancellationToken)
    (out: TextWriter)
    (err: TextWriter)
    =
    let failed (problems: string list) =
        for p in problems do
            err.WriteLine $"ERROR: {p}"

        ExitCode.CannotRun

    match reportsFor settings names with
    | Error problems -> failed problems
    | Ok reports ->
        match execute world settings options (fun _ -> true) reports interrupt out with
        | Done -> ExitCode.Success
        | Refused -> ExitCode.CannotRun
        | Failed problems -> failed problems
        | Interrupted ->
            err.WriteLine "Interrupted."
            ExitCode.Interrupted

/// For `run --rank`, before the run: whether consent kept now counts after it (kept both before and after, so the
/// run's own tests can't give it), and a warning when ranking can't happen, so the user needn't wait to learn it. The
/// store is read only when it matters: on a terminal, without --consent or --dry-run.
let beforeRun (world: World) (settings: Settings) (options: Options) (err: TextWriter) : Prior =
    if not options.DryRun && not options.Consent && not world.Terminal.IsInteractive then
        err.WriteLine
            "WARNING: --rank will send nothing after the run: there is no terminal to ask on, and no --consent on the command line."

    match (provider world settings).Locate() with
    | Error e when not options.DryRun -> err.WriteLine $"WARNING: --rank can't rank after the run: {e}"
    | _ -> ()

    if options.DryRun || options.Consent || not world.Terminal.IsInteractive then
        fun _ -> true
    else
        match
            world.ConsentFolder()
            |> Result.map Consent.store
            |> Result.bind (fun s -> s.Read())
        with
        | Ok entries ->
            let keys = entries |> List.map Consent.Entry.key |> Set.ofList
            fun key -> keys.Contains key
        | Error _ -> fun _ -> false

/// `run --rank`, after the run: ranks the report it wrote. Ranking never changes the run's exit code (criterion 6), so
/// what goes wrong is a warning.
let afterRun
    (world: World)
    (settings: Settings)
    (options: Options)
    (prior: Prior)
    (outcome: Run.Outcome)
    (interrupt: CancellationToken)
    (out: TextWriter)
    (err: TextWriter)
    =
    match outcome.Report with
    | _ when interrupt.IsCancellationRequested -> ()
    | None -> err.WriteLine "WARNING: --rank: the run wrote no report, so there is nothing to rank."
    | Some report ->
        out.WriteLine ""

        // Whatever goes wrong, the run's exit code stands.
        match
            (try
                execute world settings options prior [ report ] interrupt out
             with e ->
                 Failed [ $"ranking failed unexpectedly: {e.Message}" ])
        with
        | Done
        | Refused
        | Interrupted -> ()
        | Failed problems ->
            for p in problems do
                err.WriteLine $"WARNING: --rank: {p}"
