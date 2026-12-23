/// `instar rank` and `instar run --rank` (M4 decisions D1 and D2): the reports' survivors, the prompts, what would be
/// sent and to which command, and consent, which every path that sends goes through. No process of the provider is
/// started before consent is given, not even its `--version`: until then the command is only looked up on PATH.
///
/// After consent (D5 and D7): cached verdicts first, then the rest in report order up to the caps, 4 calls at a time,
/// each call's ceiling the smaller of $0.50 and what is left of the cost cap; then `ranking.json`, the console's order
/// and the HTML copies (RankOutput). The prompts are D4's (RankPrompt).
module Instar.Cli.Rank

open System
open System.Globalization
open System.IO
open System.Text
open System.Threading
open System.Threading.Tasks
open Instar.Ai
open Instar.Ai.Provider
open Instar.Config
open Instar.Config.Settings
open Instar.Report
open Instar.Report.Model
open Instar.Report.Read
open Instar.Report.Combine
open Instar.Cli.RankPrompt
open Instar.Cli.RankOutput

/// How ranking was asked for: `--dry-run`, `--consent`, `--no-cache`.
type Options =
    {
        DryRun: bool
        Consent: bool
        /// Ask again regardless of the cache (D6); the answers are kept in place of those before.
        NoCache: bool
    }

let noOptions =
    {
        DryRun = false
        Consent = false
        NoCache = false
    }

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
        /// D4's internal option, for M4's evaluation of the benchmark only (`INSTAR_RANK_BENCHMARK=1`): the
        /// benchmark's comments stripped from what is sent, and PoC 4's leak check run. Not for users' code: only
        /// `instar rank` takes it, never `run --rank`, and the plan printed before any call says when it's on.
        Benchmark: bool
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
        Benchmark = Environment.GetEnvironmentVariable "INSTAR_RANK_BENCHMARK" = "1"
    }

/// Each call's own ceiling (D7): the smaller of this and what is left of the ranking's cap.
let perCallCeilingUsd = 0.50m

/// Survivors failing in a row that stop the ranking (D3: a login that expired, a plan limit).
let failuresInARow = 3

/// Calls at once (D7).
let callsAtOnce = 4

// ---------------------------------------------------------------- ai.exclude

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
/// `/elsewhere/repo/src/Secret/Keys.cs`. A pattern without wildcards names a file or a folder: `src/Secret` (or
/// `src/Secret/`) excludes everything under it. Matching more is the safe side: a file either way is never sent.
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

        let patterns =
            match p.Pattern.TrimEnd('/', '\\') with
            // The configuration's own folder (`.`, `./`, or its full path): everything in it.
            | ""
            | "." -> [ "**" ]
            | plain when plain.IndexOfAny [| '*'; '?' |] < 0 -> [ plain; plain + "/**" ]
            | _ -> [ p.Pattern ]

        candidates
        |> List.exists (fun c -> patterns |> List.exists (fun q -> Glob.isMatch Run.ignoreCase q c)))

// ---------------------------------------------------------------- the plan

/// One call to make, or a verdict the cache has.
type Call =
    {
        /// From 1: cached verdicts first, then the calls in the order they start.
        Number: int
        Survivor: Survivor
        Prompt: Prompt
        /// Where its prompt is saved: the exact bytes sent on stdin.
        PromptFile: string
        /// The verdict the cache has for this prompt: no call is made (D6, D7).
        Cached: RankCache.Cached option
    }

/// A survivor not asked about, and why.
type NotSent = { Survivor: Survivor; Reason: string }

type Plan =
    {
        Reports: InputReport list
        /// How many combined mutants have each status (Combine.counts).
        Statuses: (MutantStatus * int) list
        Calls: Call list
        NotSent: NotSent list
        /// NoCoverage mutants: untested, not sent (D1).
        Untested: (CombinedFile * CombinedMutant) list
        /// `.instar/rank/<time>/`.
        Folder: string
        /// The prompts were built for the benchmark's evaluation (World.Benchmark).
        Benchmark: bool
    }

module Plan =
    /// The calls that go to the provider: those without a cached verdict.
    let toSend (plan: Plan) =
        plan.Calls |> List.filter (fun c -> c.Cached.IsNone)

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

/// Plans the ranking and writes every prompt it would send to `<folder>/prompts/` (D7): survivors whose files
/// `ai.exclude` names, or that a prompt can't be made for, aren't sent. Cached verdicts come first and are free; the
/// rest go in report order, up to `ai.maxCalls`.
let plan (settings: Settings) (now: DateTime) (cache: RankCache.Cache) (benchmark: bool) (combined: Combined) : Plan =
    let build =
        (if benchmark then benchmarkBuilder else builder) (
            naming (Consent.repositoryRoot settings.WorkingDirectory) combined
        )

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
        |> List.choose (fun (s, r) ->
            r
            |> Result.toOption
            |> Option.map (fun p -> s, p, cache.Find p.SystemPrompt p.Text))

    let unsendable =
        built
        |> List.choose (fun (s, r) ->
            match r with
            | Error reason -> Some { Survivor = s; Reason = reason }
            | Ok _ -> None)

    let cached = sendable |> List.filter (fun (_, _, c) -> c.IsSome)
    let uncached = sendable |> List.filter (fun (_, _, c) -> c.IsNone)

    let within, over =
        uncached |> List.splitAt (min settings.Ai.MaxCalls uncached.Length)

    let folder = claimFolder settings.Output now
    let prompts = Path.Combine(folder, "prompts")

    let calls =
        cached @ within
        |> List.mapi (fun i (s, p, c) ->
            let file = Path.Combine(prompts, $"{i + 1:D4}.txt")
            File.WriteAllText(file, p.Text, utf8)

            {
                Number = i + 1
                Survivor = s
                Prompt = p
                PromptFile = file
                Cached = c
            })

    {
        Reports = combined.Reports
        Statuses = Combine.counts combined
        Calls = calls
        NotSent =
            unsendable
            @ (over
               |> List.map (fun (s, _, _) ->
                   {
                       Survivor = s
                       Reason = $"over the cap of {settings.Ai.MaxCalls} calls (ai.maxCalls or --max-calls)"
                   }))
        Untested = Combine.mutants combined |> List.filter (fun (_, m) -> m.Status = NoCoverage)
        Folder = folder
        Benchmark = benchmark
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
let summary
    (settings: Settings)
    (provider: Provider)
    (located: Result<string, string>)
    (cache: RankCache.Cache)
    (plan: Plan)
    =
    let here = shown settings.WorkingDirectory
    // Only what goes to the provider: a cached verdict sends nothing.
    let calls = Plan.toSend plan
    let cached = plan.Calls.Length - calls.Length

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

    let untested =
        if plan.Untested.IsEmpty then
            ""
        else
            $"; {count plan.Untested.Length} without coverage, untested, aren't sent"

    let expected =
        let bytes =
            calls
            |> List.map (fun c ->
                utf8.GetByteCount c.Prompt.Text
                + utf8.GetByteCount c.Prompt.SystemPrompt
                + utf8.GetByteCount Verdict.schema)

        match Rates.forModel settings.Ai.Model with
        | _ when calls.IsEmpty -> "nothing to pay for: no call is made"
        | Some rate ->
            let total = bytes |> List.sumBy (Rates.expectedCostUsd rate)

            let capped =
                if total > settings.Ai.MaxCostUsd then
                    $", more than the cost cap, which stops the calls at {usd settings.Ai.MaxCostUsd}"
                else
                    ""

            let perMillion (d: decimal) =
                d.ToString("0.00##", CultureInfo.InvariantCulture)

            // An estimate, to the cent.
            let about =
                if total < 0.005m then
                    "less than $0.01"
                else
                    $"about {usd (Math.Round(total, 2))}"

            $"{about} expected at {settings.Ai.Model}'s API rates (${perMillion rate.InputPerMillion} and ${perMillion rate.OutputPerMillion} per million tokens in and out), an estimate{capped}"
        | None -> $"no rates known for {settings.Ai.Model}, so no estimate: the cost cap bounds it"

    [
        $"""Survivors: {count (plan.Calls.Length + plan.NotSent.Length)} in {plural plan.Reports.Length "report"}{untested}:"""
        // The reports' paths are as messages show them already.
        for r in plan.Reports do
            $"             {r.Path}"
        match located, calls with
        | Ok _, first :: _ -> $"Command:   {commandLine plan provider first}"
        | Ok program, [] -> $"Command:   {program}"
        | Error e, _ -> $"Command:   none found: {e}"
        $"           {provider.Description}"
        $"Model:     {settings.Ai.Model} at {settings.Ai.Effort} effort. The CLI may also use its provider's other models for its own work, with what it sends them not shown, so code may reach them too."
        if plan.Benchmark then
            "Benchmark: comments stripped and PoC 4's leak check run (INSTAR_RANK_BENCHMARK=1, for M4's evaluation only)"

        $"Calls:     {count calls.Length}, one per survivor (caps: {count settings.Ai.MaxCalls} calls and {usd settings.Ai.MaxCostUsd}, ai.maxCalls and ai.maxCostUsd or --max-calls and --max-cost-usd; each call at most {usd perCallCeilingUsd}; {callsAtOnce} at a time)"
        if cached > 0 then
            $"""Cached:    {plural cached "verdict"} from {here cache.File}, which send nothing"""
        if not cache.Read then
            "Cache:     not read (--no-cache): every survivor is asked, and the answers are kept in place of those before"
        for problem in cache.Problems do
            $"Cache:     {here cache.File}: {problem}"
        $"Cost:      {expected}"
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

// ---------------------------------------------------------------- after consent

/// No call starts with less than this left of the cost cap: it would stop at its ceiling having spent it for nothing.
let minimumCeilingUsd = 0.01m

/// What the calls gave.
type Judged =
    {
        /// Each call's outcome, by its number.
        Outcomes: Map<int, Outcome>
        /// For a call that gave no verdict, the file keeping what the provider's last attempt wrote, by its number.
        Outputs: Map<int, string>
        /// Calls made to the provider: cached verdicts aren't.
        Made: int
        /// What the calls cost, as the provider reported it.
        CostUsd: decimal
        /// What calls killed while they ran may have spent besides: their ceilings (D3).
        UnreportedUpToUsd: decimal
        /// Calls that gave no verdict.
        Failed: int
        /// Why calls stopped before every one was made, if they did.
        Stopped: string option
        Interrupted: bool
    }

type private Running =
    {
        Call: Call
        /// Its ceiling, held back from what is left until it ends.
        Ceiling: decimal
        Task: Task<Result<Answer, JudgeError>>
    }

type private State =
    {
        Waiting: Call list
        Running: Running list
        Spent: decimal
        Unreported: decimal
        InARow: int
        Completed: int
        Judged: Judged
        /// A verdict couldn't be kept in the cache: said once, and no more are kept.
        KeepFailed: bool
    }

/// Asks the provider about each call without a cached verdict (D7): in their order, 4 at a time. Each call's ceiling
/// is the smaller of $0.50 and what is left of the cost cap after what is spent, what killed calls may have spent, and
/// the ceilings of the calls still running, so the calls together can't pass the cap. Three failures in a row (in the
/// order calls end) stop new calls; those running end as they will. Ctrl+C cancels the calls running. The calls not
/// made are listed with the reason. `keep` keeps each verdict given in the cache (D6); failed calls aren't kept.
let judgeAll
    (settings: Settings)
    (provider: Provider)
    (keep: string -> string -> Answer -> Result<unit, string>)
    (plan: Plan)
    (interrupt: CancellationToken)
    (out: TextWriter)
    : Judged =
    let here = shown settings.WorkingDirectory
    let cap = settings.Ai.MaxCostUsd
    let total = plan.Calls.Length

    let place (s: Survivor) =
        $"{here s.FullPath}:{s.Mutant.Key.Start.Line} {s.Mutant.Key.Mutator}"

    let progress (completed: int) (call: Call) (text: string) =
        out.WriteLine $"[{completed}/{total}] {place call.Survivor}: {text}"

    let verdictText (a: Answer) =
        let j = a.Judgement
        $"{Verdict.name j.Verdict} {f2 j.Confidence}: {j.DistinguishingInput}"

    let start (call: Call) (ceiling: decimal) =
        let request =
            {
                SystemPrompt = call.Prompt.SystemPrompt
                Prompt = call.Prompt.Text
                MaxCostUsd = ceiling
            }

        {
            Call = call
            Ceiling = ceiling
            // A thread of its own: the call blocks while the CLI runs.
            Task =
                Task.Factory.StartNew(
                    (fun () -> provider.Judge request interrupt),
                    CancellationToken.None,
                    TaskCreationOptions.LongRunning,
                    TaskScheduler.Default
                )
        }

    let outcome (st: State) (number: int) (o: Outcome) =
        { st.Judged with
            Outcomes = st.Judged.Outcomes.Add(number, o)
        }

    let finish (st: State) (r: Running) =
        let st =
            { st with
                Running = st.Running |> List.filter (fun x -> not (obj.ReferenceEquals(x.Task, r.Task)))
                Completed = st.Completed + 1
            }

        let failed (st: State) (reason: string) (cost: decimal) (unreported: decimal) (output: string option) =
            progress st.Completed r.Call $"not ranked: {reason}"

            // What the provider wrote is kept, so a refused answer can be read: a file that can't be written loses
            // only that, not the ranking.
            let kept =
                output
                |> Option.bind (fun text ->
                    try
                        let folder =
                            Directory.CreateDirectory(Path.Combine(plan.Folder, "outputs")).FullName

                        let file = Path.Combine(folder, $"{r.Call.Number:D4}.jsonl")
                        File.WriteAllText(file, text + "\n", utf8)
                        Some file
                    with
                    | :? IOException
                    | :? UnauthorizedAccessException -> None)

            { st with
                Spent = st.Spent + cost
                Unreported = st.Unreported + unreported
                InARow = st.InARow + 1
                Judged =
                    { outcome st r.Call.Number (NotRanked $"the call failed: {reason}") with
                        Failed = st.Judged.Failed + 1
                        Outputs =
                            match kept with
                            | Some file -> st.Judged.Outputs.Add(r.Call.Number, file)
                            | None -> st.Judged.Outputs
                    }
            }

        match r.Task.Status with
        | TaskStatus.RanToCompletion ->
            match r.Task.Result with
            | Ok answer ->
                progress st.Completed r.Call (verdictText answer)

                // A verdict not kept is asked again next time: the ranking goes on, keeping no more, so a cache that
                // can't be written doesn't wait for its lock on every call.
                let keepFailed =
                    st.KeepFailed
                    || match keep r.Call.Prompt.SystemPrompt r.Call.Prompt.Text answer with
                       | Ok() -> false
                       | Error e ->
                           out.WriteLine
                               $"WARNING: {e}. The ranking goes on without keeping its verdicts: the next asks about them again."

                           true

                { st with
                    Spent = st.Spent + answer.CostUsd
                    InARow = 0
                    Judged = outcome st r.Call.Number (Ranked(answer, None))
                    KeepFailed = keepFailed
                }
            | Error e -> failed st (JudgeError.message e) e.CostUsd e.UnreportedUpToUsd e.Output
        | _ ->
            // Cancelled while it ran: what it spent is unknown, so its ceiling counts as spent (D3).
            let interrupted () =
                { st with
                    Unreported = st.Unreported + r.Ceiling
                    Judged =
                        { outcome st r.Call.Number (NotRanked "interrupted") with
                            Interrupted = true
                        }
                }

            match r.Task.Exception with
            | null -> interrupted ()
            | e when e.InnerExceptions |> Seq.forall (fun x -> x :? OperationCanceledException) -> interrupted ()
            // Not foreseen: the call may have run, so its ceiling counts as spent.
            | e -> failed st $"it failed unexpectedly: {e.InnerException.Message}" 0m r.Ceiling None

    let rec loop (st: State) =
        let left =
            cap - st.Spent - st.Unreported - (st.Running |> List.sumBy (fun r -> r.Ceiling))

        let stopping =
            st.Judged.Stopped.IsSome
            || st.Judged.Interrupted
            || interrupt.IsCancellationRequested

        match st.Waiting with
        | _ :: _ when not stopping && st.InARow >= failuresInARow ->
            loop
                { st with
                    Judged =
                        { st.Judged with
                            Stopped = Some $"the ranking stopped after {failuresInARow} calls failed in a row"
                        }
                }
        | call :: rest when not stopping && st.Running.Length < callsAtOnce && left >= minimumCeilingUsd ->
            loop
                { st with
                    Waiting = rest
                    Running = st.Running @ [ start call (min perCallCeilingUsd left) ]
                    Judged =
                        { st.Judged with
                            Made = st.Judged.Made + 1
                        }
                }
        | _ :: _ when not stopping && st.Running.IsEmpty ->
            loop
                { st with
                    Judged =
                        { st.Judged with
                            Stopped = Some $"over the cost cap of {usd cap} (ai.maxCostUsd or --max-cost-usd)"
                        }
                }
        | _ when not st.Running.IsEmpty ->
            let ended =
                Task.WaitAny(st.Running |> List.map (fun r -> r.Task :> Task) |> Array.ofList)

            loop (finish st st.Running[ended])
        | waiting ->
            let interrupted = st.Judged.Interrupted || interrupt.IsCancellationRequested

            let reason =
                match st.Judged.Stopped with
                | _ when interrupted -> "not asked: the ranking was interrupted"
                | Some stopped when stopped.StartsWith "over" -> stopped
                | Some stopped -> $"not asked: {stopped}"
                | None -> "not asked"

            { st.Judged with
                Outcomes =
                    waiting
                    |> List.fold (fun (o: Map<int, Outcome>) c -> o.Add(c.Number, NotRanked reason)) st.Judged.Outcomes
                CostUsd = st.Spent
                UnreportedUpToUsd = st.Unreported
                Interrupted = interrupted
            }

    // Cached verdicts first: free, and no call (D7).
    let fromCache =
        plan.Calls
        |> List.choose (fun c -> c.Cached |> Option.map (fun a -> c.Number, Ranked(a.Answer, Some a.Kept)))
        |> Map.ofList

    loop
        {
            Waiting = Plan.toSend plan
            Running = []
            Spent = 0m
            Unreported = 0m
            InARow = 0
            Completed = fromCache.Count
            Judged =
                {
                    Outcomes = fromCache
                    Outputs = Map.empty
                    Made = 0
                    CostUsd = 0m
                    UnreportedUpToUsd = 0m
                    Failed = 0
                    Stopped = None
                    Interrupted = false
                }
            KeepFailed = false
        }

/// The ranking's record, for its output: every survivor of the plan, in report order, with its outcome.
let record
    (settings: Settings)
    (provider: Provider)
    (command: string option)
    (cliVersion: string option)
    (started: DateTime)
    (texts: Map<string, string>)
    (cache: RankCache.Cache)
    (plan: Plan)
    (judged: Judged)
    : Record =
    let relative (file: string) =
        Path.GetRelativePath(plan.Folder, file).Replace('\\', '/')

    let entries =
        [
            for c in plan.Calls ->
                {
                    Survivor = c.Survivor
                    PromptFile = Some(relative c.PromptFile)
                    OutputFile = judged.Outputs.TryFind c.Number |> Option.map relative
                    Outcome = judged.Outcomes.TryFind c.Number |> Option.defaultValue (NotRanked "not asked")
                }
            for n in plan.NotSent ->
                {
                    Survivor = n.Survivor
                    PromptFile = None
                    OutputFile = None
                    Outcome = NotRanked n.Reason
                }
        ]
        |> List.sortBy (fun e ->
            let k = e.Survivor.Mutant.Key
            shown settings.WorkingDirectory e.Survivor.FullPath, k.Start.Line, k.Start.Column, k.Mutator)

    {
        Folder = plan.Folder
        Benchmark = plan.Benchmark
        Started = started
        WorkingDirectory = settings.WorkingDirectory
        Provider = provider.Name
        Command = command
        CliVersion = cliVersion
        Model = settings.Ai.Model
        Effort = settings.Ai.Effort
        MaxCalls = settings.Ai.MaxCalls
        MaxCostUsd = settings.Ai.MaxCostUsd
        PerCallUsd = perCallCeilingUsd
        Reports = plan.Reports |> List.map (fun r -> r, texts[r.Path])
        Statuses = plan.Statuses
        Entries = entries
        Untested = plan.Untested
        Cache = cache.File, cache.Read
        Calls = judged.Made
        CostUsd = judged.CostUsd
        UnreportedUpToUsd = judged.UnreportedUpToUsd
        Stopped = judged.Stopped
    }

/// Writes the ranking's output and prints the order and the totals.
let report (settings: Settings) (record: Record) (out: TextWriter) =
    RankOutput.write record
    let here = shown settings.WorkingDirectory
    out.WriteLine ""

    for line in consoleLines record do
        out.WriteLine line

    let ranked, fromCache =
        record.Entries
        |> List.fold
            (fun (ranked, fromCache) e ->
                match e.Outcome with
                | Ranked(_, Some _) -> ranked + 1, fromCache + 1
                | Ranked(_, None) -> ranked + 1, fromCache
                | NotRanked _ -> ranked, fromCache)
            (0, 0)

    let cached =
        if fromCache > 0 then
            $" ({count fromCache} from the cache)"
        else
            ""

    let unreported =
        if record.UnreportedUpToUsd > 0m then
            $", and up to {usdShown record.UnreportedUpToUsd} more that calls killed while they ran may have spent"
        else
            ""

    let calls = plural record.Calls "call"
    out.WriteLine ""

    out.WriteLine
        $"Ranked {count ranked} of {count record.Entries.Length}{cached}; {count (record.Entries.Length - ranked)} not ranked; {usdShown record.CostUsd} spent in {calls}, as the provider reported{unreported}."

    out.WriteLine
        $"""Advice only: no report was changed. The order is in {here (Path.Combine(record.Folder, "ranking.json"))}, and the reports with each survivor's verdict in {here (Path.Combine(record.Folder, "html"))}/."""

// ---------------------------------------------------------------- the commands

/// How a ranking ended.
type Ended =
    /// Ranked, or a dry run.
    | Done
    /// Ranked, but some calls gave no verdict: listed as not ranked, with the reason.
    | Partial
    /// Nothing was sent, for want of consent: the reason, printed already.
    | Refused
    /// It couldn't start: the problems.
    | Failed of string list
    | Interrupted

/// Whether `file` is in `folder` or below it, with the links in both resolved: one folder reached by two spellings
/// (`/tmp` and `/private/tmp` on macOS) is one folder.
let private within (folder: string) (file: string) =
    let relative = Path.GetRelativePath(Paths.physical folder, physicalFile file)

    not (Path.IsPathRooted relative)
    && relative <> ".."
    && not (relative.StartsWith(".." + string Path.DirectorySeparatorChar))

/// A file a ranking wrote: one in a ranking's folder (`<output>/rank/<time>/`, which holds its `summary.txt`), or the
/// cache (`<output>/cache/rank.jsonl`). Others there, such as a user's own reports when `--output` is a shared folder,
/// aren't.
let private rankingsOwn (output: string) (file: string) =
    let rank = Path.Combine(output, "rank")

    if within rank file then
        let relative = Path.GetRelativePath(Paths.physical rank, physicalFile file)

        let folder =
            relative.Split([| Path.DirectorySeparatorChar; Path.AltDirectorySeparatorChar |])[0]

        File.Exists(Path.Combine(rank, folder, "summary.txt"))
    else
        physicalFile file = physicalFile (Path.Combine(output, "cache", "rank.jsonl"))

/// Every report a name or glob names, as full paths: a glob (`*`, `**`, `?`) is matched below the folders before its
/// first wildcard. A glob never takes the files a ranking wrote, which are never reports; Instar's runs' reports, under
/// `<output>/runs/`, it takes like any other.
let private expand (workingDirectory: string) (output: string) (name: string) : Result<string list, string> =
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
                |> Seq.filter (rankingsOwn output >> not)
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
        let results =
            names
            |> List.map (expand settings.WorkingDirectory (Path.GetFullPath settings.Output))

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

    // Each report's text is kept for its HTML copy, so the copy is of the report as it was read.
    let read =
        reports
        |> List.map (fun path ->
            (try
                Ok(File.ReadAllText path)
             with
             | :? IOException as e -> Error(CannotRead(path, e.Message))
             | :? UnauthorizedAccessException as e -> Error(CannotRead(path, e.Message)))
            |> Result.bind (fun text -> Read.parse path text |> Result.map (fun r -> r, text))
            |> Result.map (fun (r: InputReport, text) -> { r with Path = here r.Path }, text)
            |> Result.mapError ReadError.message)

    match
        read
        |> List.choose (fun r ->
            match r with
            | Error e -> Some e
            | Ok _ -> None)
    with
    | [] ->
        let read = read |> List.choose Result.toOption

        Combine.combine (read |> List.map fst)
        |> Result.map (fun c -> c, read |> List.map (fun (r, text) -> r.Path, text) |> Map.ofList)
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

/// The cache's key besides what is sent (D6): the provider, its command as configured (a path under the repository
/// relative to its root, so a checkout elsewhere shares the cache), the model, the effort and the prompts' versions.
let private cacheContext (repository: string) (settings: Settings) (provider: Provider) : RankCache.Context =
    let command =
        let c = settings.Ai.Command

        if Path.IsPathRooted c then
            let relative = Path.GetRelativePath(repository, c)

            if
                relative = ".."
                || relative.StartsWith "../"
                || relative.StartsWith "..\\"
                || Path.IsPathRooted relative
            then
                c
            else
                relative.Replace('\\', '/')
        else
            c

    {
        Provider = provider.Name
        Command = command
        Model = settings.Ai.Model
        Effort = settings.Ai.Effort
        Schema = Verdict.schema
        SystemPromptVersion = SystemPrompt.version
        PromptVersion = RankPrompt.version
    }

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
        | Ok(combined, texts) ->
            let repository = Consent.repositoryRoot settings.WorkingDirectory
            let started = world.Now()
            // Read now, before anything is sent; nothing is written to it before a verdict is given (D6).
            let cache =
                RankCache.at settings.Output (cacheContext repository settings claude) (not options.NoCache) world.Now

            let plan = plan settings started cache world.Benchmark combined
            // A PATH lookup only: nothing is started yet.
            let located = claude.Locate()
            let lines, more = summary settings claude located cache plan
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
            elif (Plan.toSend plan).IsEmpty then
                out.WriteLine "Nothing to send."

                // Every survivor is still listed: cached, or not ranked with the reason. Nothing is sent, so
                // consent isn't asked for, and nothing of the provider is started.
                if not (plan.Calls.IsEmpty && plan.NotSent.IsEmpty) then
                    let judged = judgeAll settings claude (fun _ _ _ -> Ok()) plan interrupt out

                    report
                        settings
                        (record settings claude (Result.toOption located) None started texts cache plan judged)
                        out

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

                            let judged =
                                judgeAll settings claude (cache.Keep available.Version) plan interrupt out

                            report
                                settings
                                (record
                                    settings
                                    claude
                                    (Some command)
                                    (Some available.Version)
                                    started
                                    texts
                                    cache
                                    plan
                                    judged)
                                out

                            if judged.Interrupted then Interrupted
                            elif judged.Failed > 0 then Partial
                            else Done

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

/// `instar rank [<report>...]`: its exit code. Without consent nothing is sent and it exits 4 (cannot run); so it does
/// when a call gives no verdict, after listing its survivor as not ranked. Survivors over a cap aren't failures.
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
        | Partial ->
            err.WriteLine
                "ERROR: some calls gave no verdict: their survivors are listed as not ranked, with the reason."

            ExitCode.CannotRun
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

        // Whatever goes wrong, the run's exit code stands. A run ranks the user's own code: never the benchmark's
        // option, whatever the environment says.
        match
            (try
                execute { world with Benchmark = false } settings options prior [ report ] interrupt out
             with e ->
                 Failed [ $"ranking failed unexpectedly: {e.Message}" ])
        with
        | Done
        | Partial
        | Refused
        | Interrupted -> ()
        | Failed problems ->
            for p in problems do
                err.WriteLine $"WARNING: --rank: {p}"
