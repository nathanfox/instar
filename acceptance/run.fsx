// Runs Instar on an acceptance repository and compares its verdicts with expected-verdicts.tsv, the trial's, and
// additions.tsv if present, mutants gained since on purpose (M1 exit criterion 3; README "How M1 and M2 will run the
// suite").
//
//   dotnet fsi acceptance/run.fsx <name> --instar <installed instar> [--from <clone or URL>] [--work <folder>]
//                                        [--sdk <version>]
//   dotnet fsi acceptance/run.fsx <name> --report <mutation-report.json>
//
// The first form clones the repository from `--from` (default: its URL in repo.json) into a new folder under
// `--work` (default: the system's temporary folder, outside this repository, whose build settings would otherwise
// reach the clone), checks out the pinned commit, applies local.patch, runs the prepare commands, writes `--sdk`
// into global.json if given, and runs `instar run` with repo.json's test projects, projects to mutate and target
// framework. The second form only compares an existing report (to check the comparison itself).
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
open System.Text.Json
open System.Text.Json.Nodes

let here = __SOURCE_DIRECTORY__

let usage () =
    eprintfn "usage: dotnet fsi acceptance/run.fsx <name> --instar <path> [--from <clone or URL>] [--work <folder>] [--sdk <version>]"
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
    if not (List.contains key [ "--instar"; "--from"; "--work"; "--sdk"; "--report" ]) then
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
if isNull repo["expected"] then
    fail $"{name} has no expected verdicts yet (M2 records its first complete run as the reference)"

if not (isNull repo["trialHostArguments"]) && not (strings repo["trialHostArguments"]).IsEmpty then
    fail $"{name}'s repo.json sets trialHostArguments, which this script doesn't translate into Instar options yet"

if options.ContainsKey "--report" && [ "--instar"; "--from"; "--work"; "--sdk" ] |> List.exists options.ContainsKey then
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

// ---------- the run ----------

let reportPath, workFolder, minutes =
    match options.TryFind "--report" with
    | Some report -> Path.GetFullPath report, None, None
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

        let arguments =
            [
                "run"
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

        Path.Combine(latest, "mutation-report.json"), Some root, Some elapsed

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

/// Mutants the generator gained since the trial, on purpose, with the verdicts of the first run that had them
/// (additions.tsv, same format): compared like the trial's, and listed apart from them.
let additions =
    if File.Exists(Path.Combine(folder, "additions.tsv")) then
        readVerdicts "additions.tsv"
    else
        []

let expected = trial @ additions

let duplicates (rows: (string * string) list) =
    rows |> List.countBy fst |> List.filter (fun (_, n) -> n > 1) |> List.map fst

if not (duplicates actual).IsEmpty then
    fail $"the report has two mutants with one key: {(duplicates actual).Head}"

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

let missing =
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

let passed = missing.IsEmpty && extra.IsEmpty && classChanges.IsEmpty
let added = additions |> List.map fst |> Set.ofList

/// A key as listed: an addition is marked, so a difference says whether it's the trial's or one gained since.
let shown (key: string) =
    key.Replace("\t", "  ") + (if added.Contains key then "  [added since the trial]" else "")

let commit = text repo["commit"]

let lines =
    [
        $"# Acceptance: {name}"
        ""
        $"- **Commit:** `{commit}`"
        $"- **Report:** `{reportPath}`"
        match minutes with
        | Some m -> $"- **Run time:** {m:F1} min"
        | None -> ()
        match options.TryFind "--sdk" with
        | Some sdk -> $"- **SDK:** {sdk}"
        | None -> ()
        let result = if passed then "PASS" else "FAIL"
        $"- **Result:** {result}"
        ""
        "| | Mutants | Statuses |"
        "|---|---|---|"
        $"| Expected: the trial's | {trial.Length} | {counts trial} |"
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
