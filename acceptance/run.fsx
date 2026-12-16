// Runs Instar on an acceptance repository and compares its verdicts with expected-verdicts.tsv, the trial's, as amended
// by changes.tsv if present (verdicts that changed since for a recorded cause, such as a compiler update), and with
// additions.tsv if present, mutants gained since on purpose (M1 exit criterion 3; README "How M1 and M2 will run the
// suite").
//
//   dotnet fsi acceptance/run.fsx <name> --instar <installed instar> [--from <clone or URL>] [--work <folder>]
//                                        [--sdk <version>] [--sample-per-class <n> [--seed <seed>] [--sample-class <c,...>]]
//                                        [--fresh-tests auto|selected|all|both] [--stalls stop|ignore|check]
//                                        [--change repo|<file>:<line>]
//                                        [--parallel <n>] [--estimate first|only] [--budget <time>]
//   dotnet fsi acceptance/run.fsx <name> --report <mutation-report.json>
//
// The first form clones the repository from `--from` (default: its URL in repo.json) into a new folder under
// `--work` (default: the system's temporary folder, outside this repository, whose build settings would otherwise
// reach the clone), checks out the pinned commit, applies local.patch, runs the prepare commands, writes `--sdk`
// into global.json if given, and runs `instar run` with repo.json's test projects, projects to mutate and target
// framework, and with the Instar settings in repo.json's "config", if any (written to instar.json beside the clone and
// passed with --config). The second form only compares an existing report (to check the comparison itself).
//
// `--sample-per-class` runs at most that many mutants of each cost class in each test project, for M2's cost profile
// (`--seed`, default 1, repeats the choice; `--sample-class` keeps only the classes listed, comma-separated). Such a
// run isn't compared: it writes run.md instead of comparison.md, and works for repositories without expected verdicts.
// `--fresh-tests` passes Instar's hidden option of that name through (M2 exit criterion 2: `both` checks fresh runs with
// selected tests against the whole suite).
//
// `--change` checks a changed-code run (M2 exit criterion 3): the prepared clone is committed as branch `instar-base`,
// a comment is appended to one line (`repo`: repo.json's "change", or `<file>:<line>`), committed on branch
// `instar-change`, and Instar runs with `--since instar-base` instead of `--full`. Appending keeps every mutant's
// position, so the reported mutants compare with the complete run's: each must be in the reference, in the changed
// file, and in the same class; the reference's others aren't missing. Without a reference, the run is recorded only.
//
// `--parallel` passes Instar's option of that name through (M2 decision D8: `--parallel 1` gives the serial run that
// tools/compare-reports checks a parallel one against).
//
// `--estimate first` runs `instar estimate` before the run, in the same clone, and records how far off it was (M2 exit
// criterion 4); `only` ends there, and works without expected verdicts.
//
// `--budget` checks a run with a time budget (M2 exit criterion 5), such as 10m: it must end within the budget plus 30 s,
// mark its report partial if it left mutants, and call none of those a survivor. It isn't compared, and works without
// expected verdicts.
//
// The comparison passes only if the same mutants exist (keyed by file, start, end, mutator and replacement) and each
// is in the same class: detected (Killed, Timeout, RuntimeError), undetected (Survived) or not covered (NoCoverage).
// Status changes inside the detected class are listed, not failed. Exit code 0 when it passes, 1 when it doesn't, 2
// for a usage error or a step that failed.
//
// Never push the clones, and never open issues or pull requests from them: the patches are local test fixtures.

open System
open System.Diagnostics
open System.IO
open System.Text
open System.Text.Json
open System.Text.Json.Nodes

let here = __SOURCE_DIRECTORY__

let usage () =
    eprintfn "usage: dotnet fsi acceptance/run.fsx <name> --instar <path> [--from <clone or URL>] [--work <folder>] [--sdk <version>]"
    eprintfn "                                       [--sample-per-class <n> [--seed <seed>] [--sample-class <c,...>]]"
    eprintfn "                                       [--fresh-tests auto|selected|all|both] [--stalls stop|ignore|check] [--change repo|<file>:<line>]"
    eprintfn "                                       [--parallel <n>] [--estimate first|only] [--budget <time>]"
    eprintfn "       dotnet fsi acceptance/run.fsx <name> --report <mutation-report.json>"
    exit 2

let args = fsi.CommandLineArgs |> Array.skip 1 |> List.ofArray

let name, options =
    match args with
    | name :: rest when not (name.StartsWith "--") ->
        let rec pairs acc =
            function
            | (key: string) :: value :: rest when key.StartsWith "--" -> pairs (Map.add key value acc) rest
            | [] -> acc
            | _ -> usage ()

        name, pairs Map.empty rest
    | _ -> usage ()

for key in options.Keys do
    if
        not (
            List.contains
                key
                [
                    "--instar"
                    "--from"
                    "--work"
                    "--sdk"
                    "--report"
                    "--sample-per-class"
                    "--seed"
                    "--sample-class"
                    "--fresh-tests"
                    "--stalls"
                    "--change"
                    "--parallel"
                    "--estimate"
                    "--budget"
                ]
        )
    then
        usage ()

let folder = Path.Combine(here, name)

if not (File.Exists(Path.Combine(folder, "repo.json"))) then
    eprintfn "error: no acceptance/%s/repo.json" name
    exit 2

let repo = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "repo.json")))
let text (n: JsonNode) = n.GetValue<string>()
let strings (n: JsonNode) = n.AsArray() |> Seq.map text |> List.ofSeq

let fail (message: string) =
    eprintfn "error: %s" message
    exit 2

// Checked before anything runs: a run can take hours.
let perClass =
    options.TryFind "--sample-per-class"
    |> Option.map (fun v ->
        match Int32.TryParse v with
        | true, n when n >= 1 -> n
        | _ -> usage ())

let seed =
    match options.TryFind "--seed", perClass with
    | Some _, None -> usage ()
    | Some v, Some _ ->
        match Int32.TryParse v with
        | true, n -> n
        | _ -> usage ()
    | None, _ -> 1

let sampleClasses =
    match options.TryFind "--sample-class", perClass with
    | Some _, None -> usage ()
    | Some v, Some _ ->
        let classes = v.Split(',') |> List.ofArray

        if classes |> List.exists (fun c -> not (List.contains c [ "warm"; "warmWide"; "fresh" ])) then
            usage ()

        classes
    | None, _ -> []

let freshTests =
    options.TryFind "--fresh-tests"
    |> Option.map (fun v -> if List.contains v [ "auto"; "selected"; "all"; "both" ] then v else usage ())

/// Instar's hidden `--stalls`: `check` records each stalled run and lets it go on to its time limit (M2 T4).
let stalls =
    options.TryFind "--stalls"
    |> Option.map (fun v -> if List.contains v [ "stop"; "ignore"; "check" ] then v else usage ())

/// The line `--change` appends a comment to: the file (relative to the clone, `/`-separated) and its 1-based number.
let change =
    options.TryFind "--change"
    |> Option.map (fun v ->
        let spec =
            match v, repo["change"] with
            | "repo", null -> fail $"{name}'s repo.json has no \"change\""
            | "repo", c -> text c
            | other, _ -> other

        match spec.LastIndexOf ':' with
        | -1 -> usage ()
        | cut ->
            match Int32.TryParse(spec.Substring(cut + 1)) with
            | true, line when line >= 1 -> spec.Substring(0, cut), line
            | _ -> usage ())

if change.IsSome && perClass.IsSome then
    usage ()

let processes =
    options.TryFind "--parallel"
    |> Option.map (fun v ->
        match Int32.TryParse v with
        | true, n when n >= 1 -> n
        | _ -> usage ())

let estimate = options.TryFind "--estimate"

// An estimate is of a full run.
match estimate with
| None -> ()
| Some("first" | "only") when perClass.IsNone && change.IsNone && freshTests.IsNone && stalls.IsNone -> ()
| Some _ -> usage ()

/// The budget, as Instar takes it, and in seconds.
let budget =
    options.TryFind "--budget"
    |> Option.map (fun text ->
        let m = RegularExpressions.Regex.Match(text, @"^(?:(\d{1,4})h)?(?:(\d{1,5})m)?(?:(\d{1,6})s)?$")
        let part (i: int) = if m.Groups[i].Success then float m.Groups[i].Value else 0.0
        let seconds = 3600.0 * part 1 + 60.0 * part 2 + part 3

        if seconds = 0.0 || perClass.IsSome || change.IsSome || estimate.IsSome then
            usage ()

        text, seconds)

if
    isNull repo["expected"]
    && perClass.IsNone
    && change.IsNone
    && budget.IsNone
    && estimate <> Some "only"
then
    fail $"{name} has no expected verdicts yet (M2 records its first complete run as the reference)"

if not (isNull repo["trialHostArguments"]) && not (strings repo["trialHostArguments"]).IsEmpty then
    fail $"{name}'s repo.json sets trialHostArguments, which this script doesn't translate into Instar options yet"

if
    options.ContainsKey "--report"
    && [ "--instar"; "--from"; "--work"; "--sdk"; "--sample-per-class"; "--seed"; "--sample-class"; "--fresh-tests"; "--stalls"; "--change"; "--parallel"; "--estimate"; "--budget" ]
       |> List.exists options.ContainsKey
then
    usage ()

// The installed tool's launcher finds .NET in its default location unless DOTNET_ROOT says otherwise: point it at the
// .NET running this script (<root>/shared/Microsoft.NETCore.App/<version>/), for installs elsewhere (~/.dotnet).
if String.IsNullOrEmpty(Environment.GetEnvironmentVariable "DOTNET_ROOT") then
    let runtime = Path.GetDirectoryName(typeof<obj>.Assembly.Location)
    Environment.SetEnvironmentVariable("DOTNET_ROOT", Path.GetFullPath(Path.Combine(runtime, "..", "..", "..")))

/// Runs a command in a folder, echoing its output, and fails the script if it fails.
let run (dir: string) (file: string) (arguments: string list) (log: string option) =
    let info = ProcessStartInfo(file, arguments)
    info.WorkingDirectory <- dir
    info.RedirectStandardOutput <- true
    info.RedirectStandardError <- true
    use p = new Process(StartInfo = info)
    let lines = Collections.Concurrent.ConcurrentQueue<string>()

    let receive (e: DataReceivedEventArgs) =
        if not (isNull e.Data) then
            printfn "%s" e.Data
            lines.Enqueue e.Data

    p.OutputDataReceived.Add receive
    p.ErrorDataReceived.Add receive
    p.Start() |> ignore
    p.BeginOutputReadLine()
    p.BeginErrorReadLine()
    p.WaitForExit()
    log |> Option.iter (fun path -> File.WriteAllLines(path, lines))
    p.ExitCode

let mustRun dir file arguments =
    let code = run dir file arguments None

    if code <> 0 then
        fail $"""{file} {String.concat " " arguments} exited with {code}"""

/// The SDK `dotnet` resolves in a folder (its global.json applied): the one Instar's builds use there.
let sdkIn (dir: string) =
    let info = ProcessStartInfo("dotnet", [ "--version" ])
    info.WorkingDirectory <- dir
    info.RedirectStandardOutput <- true
    use p = Process.Start info
    let version = p.StandardOutput.ReadToEnd().Trim()
    p.WaitForExit()

    if p.ExitCode <> 0 || version = "" then
        fail $"dotnet --version failed in {dir}"

    version

// ---------- the run ----------

let reportPath, workFolder, minutes, sdk =
    match options.TryFind "--report" with
    | Some report -> Path.GetFullPath report, None, None, None
    | None ->
        let instar =
            match options.TryFind "--instar" with
            | Some p -> Path.GetFullPath p
            | None -> usage ()

        let work =
            options.TryFind "--work"
            |> Option.defaultWith (fun () -> Path.Combine(Path.GetTempPath(), "instar-acceptance"))

        let stamp = DateTime.Now.ToString "yyyyMMdd-HHmmss"
        let root = Path.Combine(Path.GetFullPath work, $"{name}-{stamp}")
        let clone = Path.Combine(root, "repo")
        Directory.CreateDirectory root |> ignore
        let source = options.TryFind "--from" |> Option.defaultValue (text repo["repository"])
        printfn "== %s: cloning %s at %s into %s" name source (text repo["commit"]) clone
        mustRun root "git" [ "clone"; "--quiet"; "--no-checkout"; source; clone ]
        mustRun clone "git" [ "-c"; "advice.detachedHead=false"; "checkout"; "--quiet"; "--detach"; text repo["commit"] ]

        match repo["patch"] with
        | null -> ()
        | patch ->
            printfn "== applying %s" (text patch)
            mustRun clone "git" [ "apply"; Path.Combine(folder, text patch) ]

        for command in strings repo["prepare"] do
            printfn "== prepare: %s" command
            mustRun clone "bash" [ "-c"; command ]

        options.TryFind "--sdk"
        |> Option.iter (fun sdk ->
            let path = Path.Combine(clone, "global.json")

            let json =
                if File.Exists path then
                    JsonNode.Parse(File.ReadAllText path).AsObject()
                else
                    JsonObject()

            json["sdk"] <- JsonObject(dict [ "version", JsonValue.Create sdk :> JsonNode; "rollForward", JsonValue.Create "latestFeature" ])
            File.WriteAllText(path, json.ToJsonString(JsonSerializerOptions(WriteIndented = true))))

        // Recorded with the results: verdicts in inline and resumable code can change with the compiler (README).
        let sdk = sdkIn clone
        printfn "== SDK: %s" sdk

        // Instar settings the repository needs (FSharpx's baseline takes longer than the default limit), beside the
        // clone so the clone stays as pinned.
        let config =
            match repo["config"] with
            | null -> None
            | c ->
                let path = Path.Combine(root, "instar.json")
                File.WriteAllText(path, c.ToJsonString(JsonSerializerOptions(WriteIndented = true)))
                Some path

        // A changed-code run: the prepared clone as the base branch (the patch and preparation aren't the change), then
        // one function changed on a branch of its own.
        change
        |> Option.iter (fun (file, line) ->
            let git arguments =
                mustRun
                    clone
                    "git"
                    ([ "-c"; "user.name=instar"; "-c"; "user.email=instar@localhost"; "-c"; "commit.gpgsign=false" ]
                     @ arguments)

            git [ "checkout"; "--quiet"; "-b"; "instar-base" ]
            git [ "add"; "--all" ]
            git [ "commit"; "--quiet"; "--allow-empty"; "-m"; "acceptance: the pinned commit, patched and prepared" ]
            git [ "checkout"; "--quiet"; "-b"; "instar-change" ]
            // Edited in place: only that line changes, whatever the file's line endings and final newline.
            let path = Path.Combine(clone, file)
            let text = File.ReadAllText path

            let starts =
                [|
                    0
                    for i in 0 .. text.Length - 1 do
                        if text[i] = '\n' then
                            i + 1
                |]

            if line > starts.Length || starts[line - 1] >= text.Length then
                fail $"--change: {file} has fewer than {line} lines"

            let lineStart = starts[line - 1]

            let lineEnd =
                match text.IndexOf('\n', lineStart) with
                | -1 -> text.Length
                | i when i > lineStart && text[i - 1] = '\r' -> i - 1
                | i -> i

            printfn "== change: %s:%d gains a comment: %s" file line (text.Substring(lineStart, lineEnd - lineStart).Trim())
            File.WriteAllText(path, text.Insert(lineEnd, " // instar acceptance: a change to this function"))
            git [ "commit"; "--quiet"; "-am"; "acceptance: a change to one function" ])

        let arguments =
            [
                "run"
                match change with
                | Some _ ->
                    "--since"
                    "instar-base"
                // Every mutant: the verdicts are compared with a complete reference (M2 decision D5).
                | None -> "--full"
                match config with
                | Some path ->
                    "--config"
                    path
                    // Instar's folder is otherwise beside the configuration file, outside the clone, where the
                    // report is looked for below.
                    "--output"
                    Path.Combine(clone, ".instar")
                | None -> ()
                match perClass with
                | Some n ->
                    "--sample-per-class"
                    string n
                    "--seed"
                    string seed
                | None -> ()
                for c in sampleClasses do
                    "--sample-class"
                    c
                match freshTests with
                | Some mode ->
                    "--fresh-tests"
                    mode
                | None -> ()
                match stalls with
                | Some mode ->
                    "--stalls"
                    mode
                | None -> ()
                match processes with
                | Some n ->
                    "--parallel"
                    string n
                | None -> ()
                match budget with
                | Some(text, _) ->
                    "--budget"
                    text
                | None -> ()
                for t in strings repo["build"] do
                    "--tests"
                    t
                for m in strings repo["mutate"] do
                    "--project"
                    m
                match repo["analysisTargetFramework"] with
                | null -> ()
                | f ->
                    "--target-framework"
                    text f
            ]

        // What `estimate` takes of the options above.
        let estimated =
            estimate
            |> Option.map (fun _ ->
                let arguments = "estimate" :: (arguments |> List.filter (fun a -> a <> "run" && a <> "--full"))
                printfn "== instar %s" (String.concat " " arguments)

                if run clone instar arguments (Some(Path.Combine(root, "estimate.txt"))) <> 0 then
                    fail $"instar estimate failed; see {root}/estimate.txt"

                let written =
                    Directory.GetFiles(Path.Combine(clone, ".instar", "runs"), "estimate.json", SearchOption.AllDirectories)
                    |> Array.exactlyOne

                use doc = JsonDocument.Parse(File.ReadAllText written)
                let minutes (name: string) = doc.RootElement.GetProperty(name).GetDouble() / 60.0
                minutes "seconds", minutes "low", minutes "high", minutes "took")

        if estimate = Some "only" then
            let commit = text repo["commit"]
            let point, low, high, took = estimated.Value

            let lines =
                [
                    $"# Estimate: {name}"
                    ""
                    $"- **Commit:** `{commit}`"
                    $"- **SDK:** {sdk}"
                    $"- **Estimate of a full run:** {point:F1} min ({low:F1} to {high:F1})"
                    $"- **Time the estimate took:** {took:F1} min"
                ]

            let summary = String.concat "\n" lines + "\n"
            printfn "\n%s" summary
            File.WriteAllText(Path.Combine(root, "run.md"), summary)
            exit 0

        printfn "== instar %s" (String.concat " " arguments)
        let watch = Stopwatch.StartNew()
        let code = run clone instar arguments (Some(Path.Combine(root, "console.txt")))
        let elapsed = watch.Elapsed.TotalMinutes

        if code <> 0 && code <> 1 then
            fail $"instar run exited with {code}; see {root}/console.txt and the log under {clone}/.instar/runs"

        let runs = Path.Combine(clone, ".instar", "runs")

        if not (Directory.Exists runs) then
            fail $"no run folder in {runs}; see {root}/console.txt"

        let latest =
            Directory.GetDirectories runs |> Array.maxBy Directory.GetCreationTimeUtc

        let report = Path.Combine(latest, "mutation-report.json")

        estimated
        |> Option.iter (fun (point, low, high, took) ->
            let off = 100.0 * (point / elapsed - 1.0)
            let verdict = if abs off <= 30.0 then "within 30%" else "NOT within 30%"

            let lines =
                [
                    $"# Estimate against the run: {name}"
                    ""
                    $"- **Estimate:** {point:F1} min ({low:F1} to {high:F1}), which took {took:F1} min"
                    $"- **The run:** {elapsed:F1} min"
                    $"- **Off by:** {off:F0}%% ({verdict})"
                ]

            let summary = String.concat "\n" lines + "\n"
            printfn "\n%s" summary
            File.WriteAllText(Path.Combine(root, "estimate.md"), summary))

        // A run with a budget: whether it kept to it, and is honest about what it left.
        budget
        |> Option.iter (fun (text, seconds) ->
            use doc = JsonDocument.Parse(File.ReadAllText report)
            let own = doc.RootElement.GetProperty "instar"
            let partial = own.TryGetProperty "partial" |> fst

            let mutants =
                [
                    for f in doc.RootElement.GetProperty("files").EnumerateObject() do
                        for m in f.Value.GetProperty("mutants").EnumerateArray() ->
                            m.GetProperty("status").GetString(),
                            [
                                match m.TryGetProperty "instar" with
                                | true, own ->
                                    for c in own.GetProperty("costs").EnumerateArray() -> c.TryGetProperty "run" |> fst
                                | _ -> ()
                            ]
                ]

            let left = mutants |> List.filter (fun (status, _) -> status = "Pending") |> List.length
            // Each test project that reaches a survivor has run it.
            let early = mutants |> List.filter (fun (status, ran) -> status = "Survived" && List.contains false ran) |> List.length
            let over = elapsed * 60.0 - seconds
            let console = File.ReadAllText(Path.Combine(root, "console.txt"))

            let problems =
                [
                    if over > 30.0 then $"it took {over:F0} s more than its budget"
                    if early > 0 then $"{early} survivors weren't run by every test project that reaches them"
                    if partial <> (left > 0) then $"{left} mutants weren't run, and the report's partial mark is {partial}"
                    if left > 0 && not (console.Contains "; partial, as ") then "the console doesn't say that the score is partial"
                ]

            let counts =
                mutants |> List.countBy fst |> List.sort |> List.map (fun (s, n) -> $"{n} {s}") |> String.concat ", "

            let result = if problems.IsEmpty then "PASS" else "FAIL: " + String.concat "; " problems

            let lines =
                [
                    $"# Run with a budget: {name}"
                    ""
                    $"- **Budget:** {text}"
                    $"- **The run:** {elapsed:F1} min ({over:F0} s against the budget)"
                    $"- **SDK:** {sdk}"
                    $"- **Mutants:** {counts}"
                    $"- **Result:** {result}"
                ]

            let summary = String.concat "\n" lines + "\n"
            printfn "\n%s" summary
            File.WriteAllText(Path.Combine(root, "run.md"), summary)
            exit (if problems.IsEmpty then 0 else 1))

        // A per-class sample is for the cost profile: its verdicts cover a few mutants per class, so it isn't compared.
        perClass
        |> Option.iter (fun n ->
            let commit = text repo["commit"]

            let lines =
                [
                    $"# Profile run: {name}"
                    ""
                    $"- **Commit:** `{commit}`"
                    $"- **Report:** `{report}`"
                    $"- **Run time:** {elapsed:F1} min"
                    $"- **SDK:** {sdk}"
                    $"- **Sample:** at most {n} mutants per cost class and test project, seed {seed}; not compared"
                    if not sampleClasses.IsEmpty then
                        $"""- **Classes sampled:** {String.concat ", " sampleClasses}"""
                    match freshTests with
                    | Some mode -> $"- **Fresh tests:** {mode}"
                    | None -> ()
                    match stalls with
                    | Some mode -> $"- **Stalls:** {mode}"
                    | None -> ()
                ]

            let summary = String.concat "\n" lines + "\n"
            printfn "\n%s" summary
            File.WriteAllText(Path.Combine(root, "run.md"), summary)
            exit 0)

        // A changed-code run without a reference: recorded, not compared.
        if change.IsSome && isNull repo["expected"] then
            let commit = text repo["commit"]
            let file, line = change.Value

            let mutants =
                use doc = JsonDocument.Parse(File.ReadAllText report)

                [
                    for f in doc.RootElement.GetProperty("files").EnumerateObject() do
                        for m in f.Value.GetProperty("mutants").EnumerateArray() -> m.GetProperty("status").GetString()
                ]

            let lines =
                [
                    $"# Changed-code run: {name}"
                    ""
                    $"- **Commit:** `{commit}`"
                    $"- **Change:** `{file}:{line}`"
                    $"- **Report:** `{report}`"
                    $"- **Run time:** {elapsed:F1} min"
                    $"- **SDK:** {sdk}"
                    $"- **Mutants:** {mutants.Length}; not compared (no reference yet)"
                ]

            let summary = String.concat "\n" lines + "\n"
            printfn "\n%s" summary
            File.WriteAllText(Path.Combine(root, "run.md"), summary)
            exit 0

        report, Some root, Some elapsed, Some sdk

// ---------- the comparison ----------

let escape (s: string) =
    s.Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\n", "\\n").Replace("\r", "\\r")

/// Each mutant by key (file, start, end, mutator, replacement), with its status. As extract-expected.fsx keys them.
let actual =
    use doc = JsonDocument.Parse(File.ReadAllText reportPath)

    [
        for file in doc.RootElement.GetProperty("files").EnumerateObject() do
            for m in file.Value.GetProperty("mutants").EnumerateArray() do
                let location = m.GetProperty "location"

                let position (p: JsonElement) =
                    $"""{p.GetProperty("line").GetInt32()}:{p.GetProperty("column").GetInt32()}"""

                let replacement =
                    match m.TryGetProperty "replacement" with
                    | true, r when r.ValueKind = JsonValueKind.String -> r.GetString()
                    | _ -> ""

                let key =
                    String.concat
                        "\t"
                        [
                            file.Name
                            position (location.GetProperty "start")
                            position (location.GetProperty "end")
                            m.GetProperty("mutatorName").GetString()
                            escape replacement
                        ]

                key, m.GetProperty("status").GetString()
    ]

/// A verdict file's rows, (key, status), after its header.
let readVerdicts (file: string) =
    File.ReadAllLines(Path.Combine(folder, file))
    |> Array.skip 1
    |> Array.filter (fun l -> l <> "")
    |> Array.map (fun l ->
        match l.LastIndexOf '\t' with
        | -1 -> fail $"a line of {file} has no tab: {l}"
        | cut -> l.Substring(0, cut), l.Substring(cut + 1))
    |> List.ofArray

/// The trial's verdicts.
let trial = readVerdicts (text repo["expected"])

/// Trial verdicts that changed since for a recorded cause (changes.tsv, same format, the cause in the README and
/// repo.json's notes): each replaces the trial's verdict for its key, and is listed apart.
let changes =
    if File.Exists(Path.Combine(folder, "changes.tsv")) then
        readVerdicts "changes.tsv"
    else
        []

let trialKeys = trial |> List.map fst |> Set.ofList

match changes |> List.tryFind (fun (k, _) -> not (trialKeys.Contains k)) with
| Some(k, _) -> fail $"changes.tsv changes a mutant the trial doesn't have: {k}"
| None -> ()

let changed = changes |> List.map fst |> Set.ofList
let changedMap = Map.ofList changes

/// Mutants the generator gained since the trial, on purpose, with the verdicts of the first run that had them
/// (additions.tsv, same format): compared like the trial's, and listed apart from them.
let additions =
    if File.Exists(Path.Combine(folder, "additions.tsv")) then
        readVerdicts "additions.tsv"
    else
        []

let expected =
    (trial |> List.map (fun (k, s) -> k, changedMap |> Map.tryFind k |> Option.defaultValue s))
    @ additions

let duplicates (rows: (string * string) list) =
    rows |> List.countBy fst |> List.filter (fun (_, n) -> n > 1) |> List.map fst

if not (duplicates actual).IsEmpty then
    fail $"the report has two mutants with one key: {(duplicates actual).Head}"

if not (duplicates changes).IsEmpty then
    fail $"changes.tsv lists one key twice: {(duplicates changes).Head}"

if not (duplicates expected).IsEmpty then
    fail $"the expected verdicts list one key twice: {(duplicates expected).Head}"

let actualMap = Map.ofList actual
let expectedMap = Map.ofList expected

let classOf =
    function
    | "Killed"
    | "Timeout"
    | "RuntimeError" -> "detected"
    | "Survived" -> "undetected"
    | "NoCoverage" -> "not covered"
    | other -> other // CompileError, Ignored, Pending: a class of their own, so always a difference

let notReported =
    expected |> List.filter (fun (k, _) -> not (actualMap.ContainsKey k))

let extra =
    actual |> List.filter (fun (k, _) -> not (expectedMap.ContainsKey k))

let both =
    expected
    |> List.choose (fun (k, e) -> actualMap |> Map.tryFind k |> Option.map (fun a -> k, e, a))

let classChanges = both |> List.filter (fun (_, e, a) -> classOf e <> classOf a)

let detectedMoves =
    both |> List.filter (fun (_, e, a) -> e <> a && classOf e = classOf a)

let counts (rows: (string * string) list) =
    rows
    |> List.countBy snd
    |> List.sortBy fst
    |> List.map (fun (s, n) -> $"{s} {n}")
    |> String.concat ", "

// A changed-code run reports only the change's mutants: the reference's others aren't missing, but it must report
// some, all in the changed file.
let missing = if change.IsSome then [] else notReported

let outsideChange =
    match change with
    | Some(file, _) -> actual |> List.filter (fun (k, _) -> not (k.StartsWith(file + "\t")))
    | None -> []

let passed =
    missing.IsEmpty
    && extra.IsEmpty
    && classChanges.IsEmpty
    && outsideChange.IsEmpty
    && (change.IsNone || not actual.IsEmpty)
let added = additions |> List.map fst |> Set.ofList

/// A key as listed: additions and changes are marked, so a difference says where its expected verdict comes from.
let shown (key: string) =
    key.Replace("\t", "  ")
    + (if added.Contains key then "  [added since the trial]"
       elif changed.Contains key then "  [changed since the trial]"
       else "")

let commit = text repo["commit"]

/// The configuration and SDK the report says the code was built with (reports written before M2 D13 don't say).
let builtWith =
    use doc = JsonDocument.Parse(File.ReadAllText reportPath)

    match doc.RootElement.TryGetProperty "instar" with
    | true, own ->
        match own.TryGetProperty "build" with
        | true, build -> Some(build.GetProperty("configuration").GetString(), build.GetProperty("sdk").GetString())
        | _ -> None
    | _ -> None

let lines =
    [
        $"# Acceptance: {name}"
        ""
        $"- **Commit:** `{commit}`"
        $"- **Report:** `{reportPath}`"
        match minutes with
        | Some m -> $"- **Run time:** {m:F1} min"
        | None -> ()
        match sdk |> Option.orElse (builtWith |> Option.map snd) with
        | Some v -> $"- **SDK:** {v}"
        | None -> ()
        match builtWith with
        | Some(configuration, _) -> $"- **Configuration:** {configuration}"
        | None -> ()
        match change with
        | Some(file, line) ->
            $"- **Change:** `{file}:{line}`, committed on a branch; {actual.Length} mutants reported, {outsideChange.Length} outside the changed file"
        | None -> ()
        match freshTests with
        | Some mode -> $"- **Fresh tests:** {mode}"
        | None -> ()
        match stalls with
        | Some mode -> $"- **Stalls:** {mode}"
        | None -> ()
        let result = if passed then "PASS" else "FAIL"
        $"- **Result:** {result}"
        ""
        "| | Mutants | Statuses |"
        "|---|---|---|"
        $"| Expected: the trial's | {trial.Length} | {counts trial} |"
        if not changes.IsEmpty then
            $"| Expected: changed since (changes.tsv) | {changes.Length} | {counts changes} |"
        if not additions.IsEmpty then
            $"| Expected: added since (additions.tsv) | {additions.Length} | {counts additions} |"
        $"| Instar | {actual.Length} | {counts actual} |"
        ""
        $"- **Missing** (expected, not reported): {missing.Length}"
        $"- **Extra** (reported, not expected): {extra.Length}"
        $"- **Class changes:** {classChanges.Length}"
        $"- **Moves inside the detected class** (reported, not failed): {detectedMoves.Length}"
        let section title (rows: string list) =
            [
                if not rows.IsEmpty then
                    ""
                    $"## {title}"
                    ""
                    yield! rows |> List.map (fun r -> $"- `{r}`")
            ]
        yield! section "Missing" (missing |> List.map (fun (k, s) -> $"{shown k}  ({s})"))
        yield! section "Extra" (extra |> List.map (fun (k, s) -> $"{shown k}  ({s})"))
        yield! section "Class changes" (classChanges |> List.map (fun (k, e, a) -> $"{shown k}  {e} -> {a}"))
        yield! section "Moves inside the detected class" (detectedMoves |> List.map (fun (k, e, a) -> $"{shown k}  {e} -> {a}"))
    ]

let summary = String.concat "\n" lines + "\n"
printfn "\n%s" summary

workFolder
|> Option.iter (fun root ->
    let path = Path.Combine(root, "comparison.md")
    File.WriteAllText(path, summary)
    printfn "Written: %s" path)

exit (if passed then 0 else 1)
