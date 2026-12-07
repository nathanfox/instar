// PoC 4, part 1: an LLM judge for surviving mutants, run through the headless Claude Code CLI (`claude -p`).
//
//   dotnet fsi judge.fsx --out <dir> [--runs sonnet:3,opus:1,haiku:1] [--dry-run]
//
// For each site in sites.json (11 marked-equivalent mutants and 7 planted test gaps from the F# benchmark) the judge
// gets the source file and the covering tests with ALL comments removed (the benchmark's comments and `//@` markers
// state the answers), plus the mutant as a before/after line. It answers through a JSON schema.
// Isolation: an empty working folder, no tools, no MCP servers, no settings files, no session persistence.
// Writes <out>/calls.jsonl (one line per call) and <out>/prompts/<site>.txt.

open System
open System.Diagnostics
open System.IO
open System.Text
open System.Text.Json
open System.Text.Json.Nodes

let args = fsi.CommandLineArgs |> Array.skip 1
let arg name = args |> Array.tryFindIndex ((=) name) |> Option.map (fun i -> args.[i + 1])
let here = __SOURCE_DIRECTORY__
let bench = Path.GetFullPath(Path.Combine(here, "..", "..", "bench", "EdgeCases"))
let outDir = Directory.CreateDirectory(arg "--out" |> Option.defaultValue (Path.Combine(here, "results", DateTime.Now.ToString "yyyyMMdd-HHmmss"))).FullName
let dryRun = args |> Array.contains "--dry-run"

let runs =
    (arg "--runs" |> Option.defaultValue "sonnet:3,opus:1,haiku:1").Split ','
    |> Array.collect (fun r ->
        let p = r.Split ':'
        Array.init (int p.[1]) (fun i -> p.[0], i + 1))

// ---------------------------------------------------------------- prompts

/// Comment lines become empty lines (so line numbers stay true) and `//@` markers are cut off.
let stripComments (lines: string[]) =
    lines
    |> Array.map (fun l ->
        if l.TrimStart().StartsWith "//" then ""
        else
            let i = l.IndexOf "//@"
            if i >= 0 then l.Substring(0, i).TrimEnd() else l)

let numbered (lines: string[]) =
    lines |> Array.mapi (fun i l -> sprintf "%4d  %s" (i + 1) l) |> String.concat "\n"

/// Excerpts of every test file that mentions one of the terms: each mention with 4 lines either side, merged.
let testExcerpts (terms: string list) =
    let files =
        Directory.GetFiles(Path.Combine(bench, "tests"), "*.fs", SearchOption.AllDirectories)
        |> Array.filter (fun f -> not (f.Contains "/obj/" || f.Contains "/bin/"))
        |> Array.sort

    [ for f in files do
          let lines = File.ReadAllLines f |> stripComments
          let hits = lines |> Array.mapi (fun i l -> i, l) |> Array.filter (fun (_, l) -> terms |> List.exists l.Contains) |> Array.map fst
          if hits.Length > 0 then
              let keep = hits |> Array.collect (fun i -> [| max 0 (i - 4) .. min (lines.Length - 1) (i + 4) |]) |> Set.ofArray
              let sb = StringBuilder()
              let mutable last = -2
              for i in keep do
                  if i <> last + 1 then sb.AppendLine "        ..." |> ignore
                  sb.AppendLine(lines.[i]) |> ignore
                  last <- i
              yield sprintf "--- %s (excerpt)\n%s" (Path.GetRelativePath(bench, f)) (sb.ToString().TrimEnd()) ]
    |> String.concat "\n\n"

let leakWords = [ "equiv"; "planted"; "gap"; "never tested"; "surviv"; "//@" ]

let systemPrompt =
    "You review mutation-testing results for an F# code base. A mutant is a small change to the code. The mutant you are "
    + "shown was run against the test suite and no test failed. Decide which of two cases it is:\n"
    + "- equivalent: the mutated code behaves exactly like the original for every possible input and call sequence "
    + "(same return values, same exceptions, same side effects), so no test could ever fail on it.\n"
    + "- not_equivalent: some input or call sequence makes the behaviour differ, so a test could be written that fails "
    + "on the mutant. Give such an input.\n"
    + "Reason about the code itself, not only about the tests shown. Answer only through the structured output."

let schema =
    """{"type":"object","properties":{"verdict":{"type":"string","enum":["equivalent","not_equivalent"]},"""
    + """"confidence":{"type":"number","minimum":0,"maximum":1},"distinguishing_input":{"type":"string"},"""
    + """"reason":{"type":"string"}},"required":["verdict","confidence","distinguishing_input","reason"],"additionalProperties":false}"""

let sites = JsonNode.Parse(File.ReadAllText(Path.Combine(here, "sites.json"))).AsArray() |> Seq.toList

let promptFor (s: JsonNode) =
    let file = s.["file"].GetValue<string>()
    let line = s.["line"].GetValue<int>()
    let col = s.["column"].GetValue<int>() - 1
    let original = s.["original"].GetValue<string>()
    let replacement = s.["replacement"].GetValue<string>()
    let lines = File.ReadAllLines(Path.Combine(bench, file)) |> stripComments
    let before = lines.[line - 1]
    // sites.json must still match the source: a moved line would show the judge the wrong mutant.
    if col + original.Length > before.Length || before.Substring(col, original.Length) <> original then
        failwithf "site %d: `%s` is not at %s:%d:%d any more" (s.["site"].GetValue<int>()) original file line (col + 1)
    let after = before.Substring(0, col) + replacement + before.Substring(col + original.Length)
    let terms = s.["tests"].AsArray() |> Seq.map (fun t -> t.GetValue<string>()) |> List.ofSeq

    let tests = testExcerpts terms

    // The leak check covers everything taken from the benchmark (source, mutant lines, tests), not the question.
    let material = numbered lines + "\n" + before + "\n" + after + "\n" + tests
    match leakWords |> List.tryFind (fun w -> material.ToLowerInvariant().Contains w) with
    | Some w ->
        let i = material.ToLowerInvariant().IndexOf w
        failwithf "site %d: benchmark text contains '%s': ...%s..." (s.["site"].GetValue<int>()) w (material.Substring(max 0 (i - 120), min 240 (material.Length - max 0 (i - 120))))
    | None ->
        $"Source file `{file}` (comments removed, line numbers kept):\n\n```fsharp\n{numbered lines}\n```\n\n"
        + $"The mutant changes line {line}:\n\n```diff\n- {before.Trim()}\n+ {after.Trim()}\n```\n\n"
        + $"Tests that exercise this code (comments removed):\n\n```fsharp\n{tests}\n```\n\n"
        + "No test failed on this mutant. Is it equivalent to the original, or not_equivalent?"

// ---------------------------------------------------------------- calls

let emptyDir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "instar-judge-empty-" + string (Guid.NewGuid()))).FullName

let call (model: string) (prompt: string) =
    let psi = ProcessStartInfo("claude", WorkingDirectory = emptyDir, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true)
    for a in [ "-p"; "--model"; model; "--effort"; "medium"; "--system-prompt"; systemPrompt; "--json-schema"; schema
               "--output-format"; "json"; "--no-session-persistence"; "--tools"; ""; "--strict-mcp-config"; "--setting-sources"; "" ] do
        psi.ArgumentList.Add a
    let sw = Stopwatch.StartNew()
    use p = Process.Start psi
    p.StandardInput.Write prompt
    p.StandardInput.Close()
    let stdout = p.StandardOutput.ReadToEndAsync()
    let stderr = p.StandardError.ReadToEndAsync()
    p.WaitForExit()
    stdout.Result, stderr.Result, p.ExitCode, sw.Elapsed.TotalSeconds

let promptsDir = Directory.CreateDirectory(Path.Combine(outDir, "prompts")).FullName
let prompts = sites |> List.map (fun s -> s.["site"].GetValue<int>(), promptFor s) |> dict
for KeyValue(id, p) in prompts do File.WriteAllText(Path.Combine(promptsDir, $"site{id:D2}.txt"), systemPrompt + "\n\n=====\n\n" + p)
printfn "%d prompts written to %s (no leak words found)" prompts.Count promptsDir

if dryRun then exit 0

let version = (let p = Process.Start(ProcessStartInfo("claude", "--version", RedirectStandardOutput = true)) in p.StandardOutput.ReadToEnd().Trim())
let callsFile = Path.Combine(outDir, "calls.jsonl")
// A rerun into the same folder must not add to an earlier run's calls (score.fsx would count them twice).
if File.Exists callsFile then failwithf "%s already exists; use a new --out folder" callsFile
let mutable failedJobs = 0
let lockObj = obj ()

let jobs = [ for (model, run) in runs do for s in sites -> model, run, s.["site"].GetValue<int>() ]
printfn "%d calls (%s), claude %s" jobs.Length (String.Join(", ", runs |> Array.countBy fst |> Array.map (fun (m, n) -> $"{m} x{n}"))) version

let work (model: string, run: int, site: int) =
    async {
        let mutable attempt = 0
        let mutable result = None
        while result.IsNone && attempt < 3 do
            attempt <- attempt + 1
            let stdout, stderr, exit, secs = call model prompts.[site]
            try
                let j = JsonNode.Parse stdout
                let so = j.["structured_output"]
                if exit = 0 && not (isNull so) && not (j.["is_error"].GetValue<bool>()) then
                    result <-
                        Some(JsonObject(dict [
                            "site", JsonValue.Create site :> JsonNode; "model", JsonValue.Create model; "run", JsonValue.Create run
                            "verdict", so.["verdict"].DeepClone(); "confidence", so.["confidence"].DeepClone()
                            "distinguishing_input", so.["distinguishing_input"].DeepClone(); "reason", so.["reason"].DeepClone()
                            "seconds", JsonValue.Create secs; "costUsd", j.["total_cost_usd"].DeepClone()
                            "models", JsonArray((j.["modelUsage"].AsObject() |> Seq.map (fun (kv: Collections.Generic.KeyValuePair<string, JsonNode>) -> JsonValue.Create(kv.Key) :> JsonNode)) |> Array.ofSeq)
                            "cli", JsonValue.Create version ]))
                else eprintfn "site %d %s run %d attempt %d: exit %d %s" site model run attempt exit (stderr.Trim())
            with e -> eprintfn "site %d %s run %d attempt %d: %s %s" site model run attempt e.Message (stdout.Substring(0, min 300 stdout.Length))
        match result with
        | Some r -> lock lockObj (fun () -> File.AppendAllText(callsFile, r.ToJsonString() + "\n"); printf ".")
        | None -> lock lockObj (fun () -> failedJobs <- failedJobs + 1; printf "x")
    }

jobs |> List.map work |> fun js -> Async.Parallel(js, maxDegreeOfParallelism = 4) |> Async.RunSynchronously |> ignore
printfn "\ndone: %s" callsFile
if failedJobs > 0 then
    eprintfn "%d calls failed after 3 attempts; their sites are missing from calls.jsonl" failedJobs
    exit 1
