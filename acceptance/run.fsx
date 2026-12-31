// Runs Instar on an acceptance repository and compares its verdicts with expected-verdicts.tsv, its reference run's (the
// trial's, or for repositories the trial only sampled, Instar's first complete run), as amended by changes.tsv if present (verdicts that changed since for a recorded cause, such as a compiler update), and with
// additions.tsv if present, mutants gained since on purpose (M1 exit criterion 3; README "How M1 and M2 will run the
// suite").
//
//   dotnet fsi acceptance/run.fsx <name> --instar <installed instar> [--from <clone or URL>] [--work <folder>]
//                                        [--sdk <version>] [--sample <n> [--seed <seed>]]
//                                        [--sample-per-class <n> [--seed <seed>] [--sample-class <c,...>]]
//                                        [--fresh-tests auto|selected|all|both] [--stalls stop|ignore|check]
//                                        [--change repo|<file>:<line>]
//                                        [--parallel <n>] [--estimate first|only] [--budget <time>]
//                                        [--new-mutators <name,...>] [--doctor only]
//   dotnet fsi acceptance/run.fsx <name> --report <mutation-report.json> [--change repo|<file>:<line>]
//                                        [--new-mutators <name,...>]
//   dotnet fsi acceptance/run.fsx <name> --report <mutation-report.json> --record <folder>
//   dotnet fsi acceptance/run.fsx <name> --report <mutation-report.json> --new-mutators <name,...> --record <folder>
//
// The first form clones the repository from `--from` (default: its URL in repo.json) into a new folder under `--work`
// (default: the system's temporary folder, outside this repository, whose build settings would otherwise reach the
// clone), checks out the pinned commit, applies local.patch, writes `--sdk` into global.json if given, runs the prepare
// commands (with that SDK), and runs `instar run` with repo.json's test projects, projects to mutate and target
// framework, and with the Instar settings in repo.json's "config", if any (written to instar.json beside the clone and
// passed with --config). The second form only compares an existing report, with `--change` as that of a changed-code
// run (M2 T11 checks T8's against the references made later). The third records one as a first reference (below).
//
// A repository without expected verdicts (repo.json's "expected" is null) can have a complete run, its **first
// reference** (M2 T11). There's nothing to compare it with, so it's checked against M2 exit criterion 1 instead: a
// --full run that ended by itself, in Debug (decision D13), every mutant a test reaches with a final verdict, within
// 3 hours (D12). `reference.md` says how it went, and `instrumented/` beside it keeps the test projects' instrumented
// builds, for the survivor audit's probes (sample-survivors.fsx, run-probe.sh). After the audit, `--record
// acceptance/<name>` writes the report's verdicts to expected-verdicts.tsv there, and the mutants the trial didn't have
// (repo.json's "trialReport") to additions.tsv, and prints what to put in repo.json.
//
// Verdicts that can't be the same every time are listed in variable.tsv, if present: a verdict file whose last column
// is the statuses allowed, comma-separated. Such a mutant must exist, with one of them.
//
// `--sample` runs that many random mutants (`--seed`, default 1, repeats the choice) and compares them (M5 decision D2:
// the long repositories on Windows and macOS). Instar still generates and builds every mutant, so all the expected ones
// must be there, and no others; the verdicts compared are those of the mutants in the sample, which the report tells
// apart. A sample's report can be compared with `--report` too.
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
// `--doctor only` runs `instar doctor` instead of a run, with the same projects and options, after a restore of the test
// projects and no build (M5 exit criterion 3): it must find neither a problem nor a warning, exit 0, and change no file.
// It works without expected verdicts.
//
// `--budget` checks a run with a time budget (M2 exit criterion 5), such as 10m: it must end within the budget plus 30 s,
// mark its report partial if it left mutants, and call none of those a survivor. It isn't compared, and works without
// expected verdicts.
//
// `--new-mutators` names mutators added since the references (M6 decision D4), comma-separated: Instar's mutator names,
// and `OperatorValue` for an operator passed as a value (`(+)`, `((<) 0)`), which the existing operator mutators
// mutate since M6 and the report can't tell from an infix operator by its mutator. It's told by the file's source in
// the report: the operator alone between `(` and `)`, spaces aside. A reported mutant the expected verdicts don't have
// is then one of theirs if it's of a named mutator, or an operator value: such mutants are listed apart, by mutator,
// with their CompileErrors (M6 D5), and written to new-mutants.tsv beside comparison.md (beside the report with
// `--report`), not failed; the instrumented builds are kept in instrumented/ beside it, for the audit's probes. Each
// must have a final verdict. The expected mutants are compared as always: one that a new rule removed on purpose (since
// M6 T6, Conditional no longer negates `if (=) x 0`) is missing, and fails the comparison until it's explained (M6 exit
// criterion 3); the four references had none on 2026-12-20. With `--report`,
// `--record <folder>` then appends them to additions.tsv there, if the comparison passed: done after the audit of their
// survivors (M6 exit criterion 4).
//
// The comparison passes only if the same mutants exist (keyed by file, start, end, mutator and replacement) and each
// is in the same class: detected (Killed, Timeout, RuntimeError), undetected (Survived) or not covered (NoCoverage).
// Status changes inside the detected class are listed, not failed. Exit code 0 when it passes, 1 when it doesn't, 2
// for a usage error or a step that failed.
//
// Never push the clones, and never open issues or pull requests from them: the patches are local test fixtures.

#load "reports.fsx"

open System
open System.Diagnostics
open System.IO
open System.Text
open System.Text.Json
open System.Text.Json.Nodes

let here = __SOURCE_DIRECTORY__

let usage () =
    eprintfn "usage: dotnet fsi acceptance/run.fsx <name> --instar <path> [--from <clone or URL>] [--work <folder>] [--sdk <version>]"
    eprintfn "                                       [--sample <n> [--seed <seed>]]"
    eprintfn "                                       [--sample-per-class <n> [--seed <seed>] [--sample-class <c,...>]]"
    eprintfn "                                       [--fresh-tests auto|selected|all|both] [--stalls stop|ignore|check] [--change repo|<file>:<line>]"
    eprintfn "                                       [--parallel <n>] [--estimate first|only] [--budget <time>] [--new-mutators <name,...>]"
    eprintfn "                                       [--doctor only]"
    eprintfn "       dotnet fsi acceptance/run.fsx <name> --report <mutation-report.json> [--change repo|<file>:<line>] [--new-mutators <name,...>]"
    eprintfn "       dotnet fsi acceptance/run.fsx <name> --report <mutation-report.json> --record <folder>"
    eprintfn "       dotnet fsi acceptance/run.fsx <name> --report <mutation-report.json> --new-mutators <name,...> --record <folder>"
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
                    "--sample"
                    "--sample-per-class"
                    "--seed"
                    "--sample-class"
                    "--fresh-tests"
                    "--stalls"
                    "--change"
                    "--parallel"
                    "--estimate"
                    "--budget"
                    "--doctor"
                    "--record"
                    "--new-mutators"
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

/// `--sample`: a random sample of all the mutants, which is compared.
let sample =
    options.TryFind "--sample"
    |> Option.map (fun v ->
        match Int32.TryParse v with
        | true, n when n >= 1 && perClass.IsNone -> n
        | _ -> usage ())

let seed =
    match options.TryFind "--seed" with
    | Some _ when perClass.IsNone && sample.IsNone -> usage ()
    | Some v ->
        match Int32.TryParse v with
        | true, n -> n
        | _ -> usage ()
    | None -> 1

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

/// `--doctor only`: no run, so nothing that shapes one.
let doctorOnly =
    match options.TryFind "--doctor" with
    | None -> false
    | Some "only" when
        options.Keys
        |> Seq.forall (fun key -> List.contains key [ "--doctor"; "--instar"; "--from"; "--work"; "--sdk" ])
        ->
        true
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

// A sample is of a full run's mutants, and compared with the expected verdicts.
if sample.IsSome then
    if change.IsSome || estimate.IsSome || budget.IsSome || options.ContainsKey "--new-mutators" then
        usage ()

    if isNull repo["expected"] then
        fail $"{name} has no expected verdicts yet to compare a sample's with"

/// Mutators added since the references (M6 D4), whose mutants beyond the expected verdicts are listed apart, not failed.
let newMutators =
    options.TryFind "--new-mutators"
    |> Option.map (fun names ->
        let names = names.Split(',', StringSplitOptions.RemoveEmptyEntries ||| StringSplitOptions.TrimEntries) |> Set.ofArray

        if names.IsEmpty then
            fail "--new-mutators: no mutator named"

        names)

/// A complete run of a repository without expected verdicts: its first reference, checked but not compared.
let firstReference =
    isNull repo["expected"]
    && perClass.IsNone
    && change.IsNone
    && budget.IsNone
    && estimate <> Some "only"
    && not doctorOnly

if firstReference && (freshTests.IsSome || stalls.IsSome) then
    fail $"{name} has no expected verdicts yet, and its first reference is a run with Instar's own choices: no --fresh-tests or --stalls"

if isNull repo["expected"] && change.IsSome && options.ContainsKey "--report" then
    fail $"{name} has no expected verdicts yet to compare a changed-code run's with"

match options.TryFind "--record" with
| None -> ()
| Some _ when not (options.ContainsKey "--report") || change.IsSome -> usage ()
| Some _ when not firstReference && newMutators.IsNone ->
    fail $"{name} has expected verdicts: changing a reference is done by hand (README, \"Changing a pin or a reference\"), or with --new-mutators for the mutants of new mutators"
| Some _ when firstReference && newMutators.IsSome ->
    fail $"{name} has no expected verdicts yet: its first reference records every mutant, without --new-mutators"
| Some folder when not (Directory.Exists folder) -> fail $"--record: no folder {folder}"
| Some _ -> ()

if not (isNull repo["trialHostArguments"]) && not (strings repo["trialHostArguments"]).IsEmpty then
    fail $"{name}'s repo.json sets trialHostArguments, which this script doesn't translate into Instar options yet"

if
    options.ContainsKey "--report"
    && [ "--instar"; "--from"; "--work"; "--sdk"; "--sample"; "--sample-per-class"; "--seed"; "--sample-class"; "--fresh-tests"; "--stalls"; "--parallel"; "--estimate"; "--budget" ]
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

/// A folder's path without links (it must exist). On macOS the temp folder is under /var, a link to /private/var, and
/// SDK 11's restore then takes each project under both paths for two, which leaves the test projects' deps.json
/// without their project references (M5 T4). `pwd -P` in the folder resolves every link on the way; Windows, where
/// this doesn't arise, keeps the path as given, as a junction can resolve to a volume path git and dotnet don't take.
let physical (dir: string) =
    if OperatingSystem.IsWindows() then
        Path.GetFullPath dir
    else
        // By name, through PATH: not every system has /bin/pwd (NixOS).
        let info = ProcessStartInfo("pwd", "-P", WorkingDirectory = dir, RedirectStandardOutput = true, UseShellExecute = false)

        let path, code =
            try
                use p = Process.Start info
                let path = p.StandardOutput.ReadToEnd().Trim()
                p.WaitForExit()
                path, p.ExitCode
            with e ->
                fail $"couldn't resolve the links in {dir}: pwd -P didn't start ({e.Message})"

        if code <> 0 || path = "" then fail $"couldn't resolve the links in {dir}: pwd -P exited with {code}" else path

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

        Directory.CreateDirectory work |> ignore
        let stamp = DateTime.Now.ToString "yyyyMMdd-HHmmss"
        let root = Path.Combine(physical work, $"{name}-{stamp}")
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

        // Before the prepare commands, which then run with the run's SDK: a local tool that one SDK restored isn't
        // there for another (`dotnet tool restore` under SDK 10, then `dotnet paket` under SDK 11, fails; M2 T12).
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
        // Before the prepare commands, so that an SDK that isn't installed fails as such.
        let sdk = sdkIn clone
        printfn "== SDK: %s" sdk

        // INSTAR_ACCEPTANCE_BASH names the bash to use: on Windows a bare `bash` can start System32's WSL launcher
        // before Git's bash on PATH (scripts/vm-session-windows.ps1 sets it).
        let bash =
            match Environment.GetEnvironmentVariable "INSTAR_ACCEPTANCE_BASH" with
            | null
            | "" -> "bash"
            | path -> path

        for command in strings repo["prepare"] do
            printfn "== prepare: %s" command
            mustRun clone bash [ "-c"; command ]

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
                match sample with
                | Some n ->
                    "--sample"
                    string n
                    "--seed"
                    string seed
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

        if doctorOnly then
            // As a run restores them, so that the packages are those of its build configuration.
            for t in strings repo["build"] do
                mustRun clone "dotnet" [ "restore"; t; "-p:Configuration=Debug" ]

            /// Every file but git's own, with its content's hash.
            let files () =
                Directory.GetFiles(clone, "*", SearchOption.AllDirectories)
                |> Array.filter (fun f -> not (f.StartsWith(Path.Combine(clone, ".git") + string Path.DirectorySeparatorChar)))
                |> Array.sort
                |> Array.map (fun f -> f, Convert.ToHexString(Security.Cryptography.SHA256.HashData(File.ReadAllBytes f)))

            let before = files ()

            // What `doctor` takes of the options above.
            let rec only =
                function
                | "--output" :: _ :: rest -> only rest
                | a :: rest when a = "run" || a = "--full" -> only rest
                | a :: rest -> a :: only rest
                | [] -> []

            let arguments = "doctor" :: only arguments
            printfn "== instar %s" (String.concat " " arguments)
            let log = Path.Combine(root, "doctor.txt")
            let code = run clone instar arguments (Some log)

            let found =
                File.ReadAllLines log
                |> Array.filter (fun line -> line.StartsWith "problem " || line.StartsWith "warning ")

            if code <> 0 || found.Length > 0 then
                eprintfn "FAIL: %s: instar doctor exited with %d, with %d problems or warnings; see %s" name code found.Length log
                exit 1

            if files () <> before then
                eprintfn "FAIL: %s: instar doctor changed files in %s" name clone
                exit 1

            printfn "PASS: %s: instar doctor found nothing wrong, and changed no file (SDK %s)" name sdk
            exit 0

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

let readVerdicts (file: string) =
    match Reports.readVerdicts (Path.Combine(folder, file)) with
    | Ok rows -> rows
    | Error e -> fail e

/// A verdict file the repository may lack.
let readOptional (file: string) =
    if File.Exists(Path.Combine(folder, file)) then readVerdicts file else []

let reported = Reports.withReport reportPath Reports.mutants

/// Each mutant by key (file, start, end, mutator, replacement), with its status.
let actual = reported |> List.map (fun m -> Reports.key m, m.Status)

if not (Reports.duplicates actual).IsEmpty then
    fail $"the report has two mutants with one key: {(Reports.duplicates actual).Head}"

/// The sample the report is of (`instar run --sample <n> --seed <seed>`), as its settings say (the trial's have none).
let sampleOf =
    Reports.withReport reportPath (fun report ->
        match report.TryGetProperty "config" with
        | true, config ->
            match config.TryGetProperty "sample", config.TryGetProperty "seed" with
            | (true, n), (true, seed) -> Some(n.GetInt32(), seed.GetInt32())
            | _ -> None
        | _ -> None)

// The new mutants are recorded with the verdicts of this very run, which a sample gives only some of them.
if sampleOf.IsSome && newMutators.IsSome then
    fail "--new-mutators needs a report of every mutant, and this one is of a sample"

/// The mutants the sample left out: they're Ignored, for the reason that Instar's Run.sample gives them.
let leftOut =
    match sampleOf with
    | None -> Set.empty
    | Some(n, seed) ->
        let reason = $"not in the sample (--sample {n} --seed {seed})"

        reported
        |> List.filter (fun m -> m.Status = "Ignored" && m.Reason = reason)
        |> List.map Reports.key
        |> Set.ofList

// The rest must be the sample, or the comparison would pass over mutants that nothing ran. (The report merges the
// mutants of a file that two projects compile, and the sample is then smaller than asked: no repository here has one.)
match sampleOf with
| None -> ()
| Some(n, _) ->
    let live = actual |> List.filter (fun (_, s) -> s <> "CompileError") |> List.length
    let ran = live - leftOut.Count

    if ran <> min n live then
        fail $"the report is of a sample of {n} of {live} mutants, but it leaves out {leftOut.Count}, which makes the sample {ran}"

/// Mutants whose verdict can't be the same every time (variable.tsv), with the statuses allowed.
let variable =
    readOptional "variable.tsv"
    |> List.map (fun (k, allowed) -> k, allowed.Split ',' |> List.ofArray)
    |> Map.ofList

let allowedHere (key: string) (status: string) =
    variable |> Map.tryFind key |> Option.exists (List.contains status)

let commit = text repo["commit"]

/// The configuration and SDK the report says the code was built with (reports written before M2 D13 don't say).
let builtWith =
    Reports.withReport reportPath (fun report ->
        match report.TryGetProperty "instar" with
        | true, own ->
            match own.TryGetProperty "build" with
            | true, build -> Some(build.GetProperty("configuration").GetString(), build.GetProperty("sdk").GetString())
            | _ -> None
        | _ -> None)

/// A list of mutants under a heading, if there are any.
let section title (rows: string list) =
    [
        if not rows.IsEmpty then
            ""
            $"## {title}"
            ""
            yield! rows |> List.map (fun r -> $"- `{r}`")
    ]

// The instrumented builds as the mutants ran in them, copied to instrumented/ beside the clone, for the audit's probes
// (run-probe.sh): ids and compiler are the run's own. For a first reference and for a run with --new-mutators.
let keepInstrumented (root: string) =
    for project in strings repo["build"] |> List.map Path.GetFileNameWithoutExtension do
        let built = Path.Combine(root, "repo", ".instar", "build", "bin", project)

        if Directory.Exists built then
            let target = Path.Combine(root, "instrumented", project)

            for file in Directory.GetFiles(built, "*", SearchOption.AllDirectories) do
                let copy = Path.Combine(target, Path.GetRelativePath(built, file))
                Directory.CreateDirectory(Path.GetDirectoryName copy) |> ignore
                File.Copy(file, copy)
        else
            printfn "No instrumented build of %s in %s: the audit's probes need one" project built

// ---------- a first reference: checked against exit criterion 1, not compared ----------

if firstReference then
    /// The run's length: measured, or for a report alone, as Instar recorded it.
    let length =
        minutes
        |> Option.defaultWith (fun () ->
            Reports.withReport reportPath (fun report ->
                let performance = report.GetProperty "performance"

                [ "setup"; "initialRun"; "mutation" ]
                |> List.sumBy (fun phase -> performance.GetProperty(phase).GetDouble() / 60000.0)))

    /// What M2 decision D12 allows on the long-run VM.
    let bound = 180.0

    let unsettled =
        actual
        |> List.filter (fun (k, s) -> (s = "Ignored" || s = "Pending") && not (allowedHere k s))

    /// The trial's mutants: its report isn't copied to the VM, where the additions aren't told apart.
    let trialKeys =
        match repo["trialReport"] with
        | null -> None
        | path ->
            let path = Path.GetFullPath(Path.Combine(here, "..", text path))

            if File.Exists path then
                Some(Reports.withReport path Reports.mutants |> List.map Reports.key |> Set.ofList)
            else
                None

    let reportedKeys = actual |> List.map fst |> Set.ofList

    let lost =
        trialKeys |> Option.map (fun keys -> Set.difference keys reportedKeys |> Set.toList) |> Option.defaultValue []

    let added (key: string) = trialKeys |> Option.exists (fun keys -> not (keys.Contains key))
    let additions, others = actual |> List.partition (fst >> added)

    // What makes the report unfit to be a reference.
    let unfit =
        [
            yield! Reports.withReport reportPath Reports.incomplete
            match builtWith with
            | Some("Debug", _) -> ()
            | Some(configuration, _) -> $"it was built in {configuration}, not Debug (M2 decision D13)"
            | None -> "it doesn't say what configuration it was built in"
            if not unsettled.IsEmpty then
                $"{unsettled.Length} mutants that tests reach have no final verdict"
            if not lost.IsEmpty then
                $"{lost.Length} of the trial's mutants are missing"
            // With a final verdict that variable.tsv doesn't allow, one is listed below, not refused: its code can run
            // again by chance, and the verdict is then as good as any other.
            for k in variable.Keys do
                let shown = k.Replace("\t", "  ")

                if not (reportedKeys.Contains k) then
                    $"a mutant in variable.tsv is missing: {shown}"
        ]

    let late = [ if length > bound then $"it took {length:F0} min, more than the {bound:F0} of M2 decision D12" ]
    let problems = unfit @ late
    let result = if problems.IsEmpty then "PASS" else "FAIL: " + String.concat "; " problems
    let ofStatus status = actual |> List.filter (fun (_, s) -> s = status)

    let table title rows =
        $"| {title} | {List.length rows} | {Reports.counts (rows |> List.map snd)} |"

    let lines =
        [
            $"# First reference: {name}"
            ""
            $"- **Commit:** `{commit}`"
            $"- **Report:** `{reportPath}`"
            $"- **Run time:** {length:F1} min"
            match sdk |> Option.orElse (builtWith |> Option.map snd) with
            | Some v -> $"- **SDK:** {v}"
            | None -> ()
            match builtWith with
            | Some(configuration, _) -> $"- **Configuration:** {configuration}"
            | None -> ()
            $"- **Result:** {result}"
            ""
            "| | Mutants | Statuses |"
            "|---|---|---|"
            if trialKeys.IsSome then
                table "In the trial" others
                table "Added since" additions
            table "All" actual
            if trialKeys.IsNone then
                ""
                "The trial's report isn't here, so its mutants aren't told from those added since."
            yield! section "No final verdict" (unsettled |> List.map (fun (k, s) -> $"""{k.Replace("\t", "  ")}  ({s})"""))
            yield! section "Missing from the run" (lost |> List.map _.Replace("\t", "  "))
            yield! section "CompileError (rolled back)" (ofStatus "CompileError" |> List.map (fun (k, _) -> k.Replace("\t", "  ")))
            yield!
                section
                    "Not the same every time (variable.tsv)"
                    (actual
                     |> List.filter (fun (k, _) -> variable.ContainsKey k)
                     |> List.map (fun (k, s) ->
                         let expected = if allowedHere k s then "" else $"""; variable.tsv has {String.concat " or " variable[k]}"""
                         $"""{k.Replace("\t", "  ")}  ({s}{expected})"""))
        ]

    let summary = String.concat "\n" lines + "\n"
    printfn "\n%s" summary

    workFolder
    |> Option.iter (fun root ->
        let path = Path.Combine(root, "reference.md")
        File.WriteAllText(path, summary)
        printfn "Written: %s" path

        keepInstrumented root)

    match options.TryFind "--record" with
    | None -> ()
    | Some _ when not unfit.IsEmpty -> fail "not recorded: the report can't be a reference (above)"
    | Some _ when trialKeys.IsNone ->
        fail "not recorded: repo.json's \"trialReport\" must name the trial's report, to keep the mutants added since apart"
    | Some target ->
        Reports.writeVerdicts (Path.Combine(target, "expected-verdicts.tsv")) others

        if not additions.IsEmpty then
            Reports.writeVerdicts (Path.Combine(target, "additions.tsv")) additions

        let statuses =
            others
            |> List.countBy snd
            |> List.sortBy fst
            |> List.map (fun (s, n) -> $", \"{s}\": {n}")
            |> String.concat ""

        printfn "Recorded in %s: %d verdicts, and %d additions. In repo.json, once the audit is done:" target others.Length additions.Length
        printfn "  \"reference\": { \"run\": \"<where the run is kept>\", \"mutants\": %d%s }," others.Length statuses
        printfn "  \"expected\": \"expected-verdicts.tsv\","

    exit (if problems.IsEmpty then 0 else 1)

/// The reference run's verdicts: the trial's, or Instar's first complete run's.
let reference = readVerdicts (text repo["expected"])

/// Verdicts of the reference that changed since for a recorded cause (changes.tsv, same format, the cause in the README and
/// repo.json's notes): each replaces the reference's verdict for its key, and is listed apart.
let changes = readOptional "changes.tsv"

let referenceKeys = reference |> List.map fst |> Set.ofList

match changes |> List.tryFind (fun (k, _) -> not (referenceKeys.Contains k)) with
| Some(k, _) -> fail $"changes.tsv changes a mutant the reference doesn't have: {k}"
| None -> ()

let changed = changes |> List.map fst |> Set.ofList
let changedMap = Map.ofList changes

/// Mutants the generator gained since the trial, on purpose, with the verdicts of the first run that had them
/// (additions.tsv, same format): compared like the reference's, and listed apart from them.
let additions = readOptional "additions.tsv"

let expected =
    (reference |> List.map (fun (k, s) -> k, changedMap |> Map.tryFind k |> Option.defaultValue s))
    @ additions

if not (Reports.duplicates changes).IsEmpty then
    fail $"changes.tsv lists one key twice: {(Reports.duplicates changes).Head}"

if not (Reports.duplicates expected).IsEmpty then
    fail $"the expected verdicts list one key twice: {(Reports.duplicates expected).Head}"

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

/// The operator mutators, which mutate an operator passed as a value too (M6 D1).
let operatorMutators = set [ "Arithmetic"; "Bitwise"; "Comparison"; "Equality" ]

/// Each file's source, as the report has it, split into lines.
let sources =
    Reports.withReport reportPath (fun report ->
        [
            for file in report.GetProperty("files").EnumerateObject() ->
                match file.Value.TryGetProperty "source" with
                | true, source -> file.Name, source.GetString().Split('\n')
                | _ -> file.Name, [||]
        ]
        |> Map.ofList)

/// An operator mutant whose span is an operator written in parentheses as a value: only spaces between it and `(`
/// before and `)` after, as in `(+)`, `( * )` and `((<) 0)`. An infix operator always has an operand on each side.
let isOperatorValue (m: Reports.Mutant) =
    let (startLine, startColumn), (endLine, endColumn) = m.Start, m.End
    let lines = sources |> Map.tryFind m.File |> Option.defaultValue [||]

    operatorMutators.Contains m.Mutator
    && startLine = endLine
    && startLine <= lines.Length
    && (let line = lines[startLine - 1].TrimEnd '\r'

        endColumn - 1 <= line.Length
        && line.Substring(0, startColumn - 1).TrimEnd().EndsWith "("
        && line.Substring(endColumn - 1).TrimStart().StartsWith ")")

/// What a reported mutant beyond the expected verdicts is added by, if `--new-mutators` names it: its mutator, or
/// `OperatorValue (<mutator>)` for an operator passed as a value.
let addedBy (m: Reports.Mutant) =
    newMutators
    |> Option.bind (fun names ->
        if names.Contains m.Mutator then Some m.Mutator
        elif names.Contains "OperatorValue" && isOperatorValue m then Some $"OperatorValue ({m.Mutator})"
        else None)

let addedByKey =
    reported |> List.choose (fun m -> addedBy m |> Option.map (fun by -> Reports.key m, by)) |> Map.ofList

/// Reported, not expected: those of the new mutators (listed apart) and the others (failed).
let newOnes, extra =
    actual
    |> List.filter (fun (k, _) -> not (expectedMap.ContainsKey k))
    |> List.partition (fun (k, _) -> addedByKey.ContainsKey k)

/// New mutants without a final verdict.
let unsettledNew = newOnes |> List.filter (fun (_, s) -> s = "Ignored" || s = "Pending")

/// The mutants whose verdicts are compared: those both have, but for the ones that a sample left out.
let both =
    expected
    |> List.filter (fun (k, _) -> not (leftOut.Contains k))
    |> List.choose (fun (k, e) -> actualMap |> Map.tryFind k |> Option.map (fun a -> k, e, a))

// A variable verdict is right when it's one of those allowed, whatever the reference run's was.
let variableOnes, fixedOnes = both |> List.partition (fun (k, _, _) -> variable.ContainsKey k)

let classChanges =
    (fixedOnes |> List.filter (fun (_, e, a) -> classOf e <> classOf a))
    @ (variableOnes |> List.filter (fun (k, _, a) -> not (allowedHere k a)))

let detectedMoves =
    fixedOnes |> List.filter (fun (_, e, a) -> e <> a && classOf e = classOf a)

match variable.Keys |> Seq.tryFind (fun k -> not (expectedMap.ContainsKey k)) with
| Some k -> fail $"variable.tsv lists a mutant the expected verdicts don't have: {k}"
| None -> ()

let counts (rows: (string * string) list) = Reports.counts (rows |> List.map snd)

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
    && unsettledNew.IsEmpty
    && outsideChange.IsEmpty
    && (change.IsNone || not actual.IsEmpty)

let added = additions |> List.map fst |> Set.ofList

/// A key as listed: additions and changes are marked, so a difference says where its expected verdict comes from.
let shown (key: string) =
    key.Replace("\t", "  ")
    + (if added.Contains key then "  [added since the trial]"
       elif changed.Contains key then "  [changed since the reference]"
       elif variable.ContainsKey key then $"""  [may be {String.concat " or " variable[key]}]"""
       else "")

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
        match sampleOf with
        | Some(n, seed) ->
            $"- **Sample:** {n} random mutants, seed {seed}: the verdicts of {both.Length} expected mutants compared; all {expected.Length} must be there"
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
        $"| Expected: the reference's | {reference.Length} | {counts reference} |"
        if not changes.IsEmpty then
            $"| Expected: changed since (changes.tsv) | {changes.Length} | {counts changes} |"
        if not additions.IsEmpty then
            $"| Expected: added since (additions.tsv) | {additions.Length} | {counts additions} |"
        if sampleOf.IsSome then
            $"| Expected: the sample's | {both.Length} | {both |> List.map (fun (_, e, _) -> e) |> Reports.counts} |"
            $"| Instar: the sample | {both.Length} | {both |> List.map (fun (_, _, a) -> a) |> Reports.counts} |"
        $"| Instar | {actual.Length} | {counts actual} |"
        ""
        $"- **Missing** (expected, not reported): {missing.Length}"
        $"- **Extra** (reported, not expected): {extra.Length}"
        $"- **Class changes:** {classChanges.Length}"
        $"- **Moves inside the detected class** (reported, not failed): {detectedMoves.Length}"
        match newMutators with
        | Some names ->
            $"""- **Added by new mutators** ({String.concat ", " names}; listed apart, not failed): {newOnes.Length}, {unsettledNew.Length} of them without a final verdict"""
        | None -> ()
        if not variableOnes.IsEmpty then
            let seen = variableOnes |> List.map (fun (_, _, a) -> a) |> Reports.counts
            $"- **Not the same every time** (variable.tsv): {variableOnes.Length}, here {seen}"
        yield! section "Missing" (missing |> List.map (fun (k, s) -> $"{shown k}  ({s})"))
        yield! section "Extra" (extra |> List.map (fun (k, s) -> $"{shown k}  ({s})"))
        yield! section "Class changes" (classChanges |> List.map (fun (k, e, a) -> $"{shown k}  {e} -> {a}"))
        yield! section "Moves inside the detected class" (detectedMoves |> List.map (fun (k, e, a) -> $"{shown k}  {e} -> {a}"))
        // Each new mutator's mutants, and its rollbacks: M6 D5 revisits a mutator that loses more than 10% to them.
        if not newOnes.IsEmpty then
            ""
            "## Added by new mutators"
            ""
            "| Added by | Mutants | Statuses | CompileError |"
            "|---|---|---|---|"
            for by, rows in newOnes |> List.groupBy (fun (k, _) -> addedByKey[k]) |> List.sortBy fst do
                let rolledBack = rows |> List.filter (fun (_, s) -> s = "CompileError") |> List.length
                let share = 100.0 * float rolledBack / float rows.Length
                $"| {by} | {rows.Length} | {counts rows} | {rolledBack} ({share:F0}%%) |"
        yield! section "Added by new mutators, without a final verdict" (unsettledNew |> List.map (fun (k, s) -> $"{shown k}  ({s})"))
    ]

let summary = String.concat "\n" lines + "\n"
printfn "\n%s" summary

workFolder
|> Option.iter (fun root ->
    let path = Path.Combine(root, "comparison.md")
    File.WriteAllText(path, summary)
    printfn "Written: %s" path

    if newMutators.IsSome then
        keepInstrumented root)

// The new mutants' verdicts, for the audit and `--record`.
if newMutators.IsSome then
    let folder = workFolder |> Option.defaultWith (fun () -> Path.GetDirectoryName reportPath)
    let path = Path.Combine(folder, "new-mutants.tsv")
    Reports.writeVerdicts path newOnes
    printfn "Written: %s (%d mutants)" path newOnes.Length

match options.TryFind "--record" with
| None -> ()
| Some _ when not passed -> fail "not recorded: the comparison didn't pass (above)"
| Some target ->
    let path = Path.Combine(target, "additions.tsv")
    let before = if File.Exists path then Reports.readVerdicts path |> Result.defaultWith fail else []
    Reports.writeVerdicts path (before @ newOnes)
    printfn "Recorded in %s: %d additions appended to the %d there. In repo.json's notes, say which mutators they're from." path newOnes.Length before.Length

exit (if passed then 0 else 1)
