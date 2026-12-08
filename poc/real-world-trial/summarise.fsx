// Real-world trial: merges the host's per-test-project reports into one Stryker-schema report and writes the
// measurements (summary.md, summary.json) and a seeded random sample of survivors for the hand audit.
//
// dotnet fsi summarise.fsx --name <n> --raw <raw dir> --out <dir> --source <repo> --plain <s> --instrumented <s>
//                          --generate <s> --rounds <n> [--sample 20] [--seed 1]
open System
open System.Collections.Generic
open System.IO
open System.Text.Json
open System.Text.Json.Nodes

let argv = fsi.CommandLineArgs |> Array.skip 1
let arg name = argv |> Array.tryFindIndex ((=) name) |> Option.map (fun i -> argv.[i + 1])
let req name = arg name |> Option.defaultWith (fun () -> failwith $"{name} is required")
let name, raw, outDir, source = req "--name", req "--raw", req "--out", req "--source"
let sampleSize = arg "--sample" |> Option.map int |> Option.defaultValue 20
let seed = arg "--seed" |> Option.map int |> Option.defaultValue 1

let json = JsonSerializerOptions(WriteIndented = true)
let parse (f: string) = JsonNode.Parse(File.ReadAllText f)

// ---- manifest and sites
let manifest = parse (Path.Combine(raw, "manifest.json")) :?> JsonArray |> Seq.map (fun n -> n.AsObject()) |> List.ofSeq
let sites = parse (Path.Combine(raw, "sites.json")) :?> JsonArray |> Seq.map (fun n -> n.AsObject()) |> List.ofSeq
let mid (m: JsonObject) = m.["id"].GetValue<int>()
let str (o: JsonObject) (k: string) = match o.[k] with null -> "" | v -> v.ToString()

// ---- per test project: reports, outcomes and summaries
let reports = Directory.GetFiles(raw, "*.warm.json") |> Array.sort
let testName (f: string) = Path.GetFileName(f).Replace(".warm.json", "")

/// Detection strength, used to merge one mutant's verdicts across test projects.
let rank = function
    // Ignored (covered but not in the run's sample) ranks below NoCoverage: another project may have run it.
    | "Killed" -> 6 | "Timeout" -> 5 | "RuntimeError" -> 4 | "Survived" -> 3 | "NoCoverage" -> 2 | "Ignored" -> 1 | _ -> 0

let perProject =
    [ for f in reports do
          let r = parse f
          let statuses =
              [ for KeyValue(_, file) in r.["files"].AsObject() do
                    for m in file.["mutants"].AsArray() do
                        yield int (m.["id"].GetValue<string>()), m.["status"].GetValue<string>() ]
              |> dict
          testName f, statuses ]

let merged =
    manifest
    |> List.map (fun m ->
        let id = mid m
        let preset = str m "status"
        let status =
            if preset <> "" then preset
            elif perProject.IsEmpty then "NotRun"
            else perProject |> List.map (fun (_, s) -> match s.TryGetValue id with | true, v -> v | _ -> "NotRun") |> List.maxBy rank
        id, status)
    |> dict

// Which test projects killed each mutant (for the audit and redundancy notes).
let killers id = perProject |> List.choose (fun (n, s) -> match s.TryGetValue id with | true, ("Killed" | "Timeout" | "RuntimeError") -> Some n | _ -> None)

// ---- merged Stryker report (positions in the original source)
let filesNode = JsonObject()
for g in manifest |> List.groupBy (fun m -> str m "file") do
    let file, ms = g
    let arr = JsonArray()
    for m in ms do
        arr.Add(
            JsonObject(
                [ KeyValuePair.Create("id", JsonValue.Create(string (mid m)) :> JsonNode)
                  KeyValuePair.Create("mutatorName", JsonValue.Create(str m "mutator") :> JsonNode)
                  KeyValuePair.Create("replacement", JsonValue.Create(str m "replacement") :> JsonNode)
                  KeyValuePair.Create("status", JsonValue.Create(merged.[mid m]) :> JsonNode)
                  KeyValuePair.Create(
                      "location",
                      JsonNode.Parse($"""{{"start":{{"line":{str m "line"},"column":{str m "column"}}},"end":{{"line":{str m "endLine"},"column":{str m "endColumn"}}}}}""")) ]
            )
        )
    filesNode.[file] <- JsonObject([ KeyValuePair.Create("language", JsonValue.Create("fsharp") :> JsonNode)
                                     KeyValuePair.Create("source", JsonValue.Create(File.ReadAllText(Path.Combine(source, file))) :> JsonNode)
                                     KeyValuePair.Create("mutants", arr :> JsonNode) ])
let report = JsonObject()
report.["schemaVersion"] <- "2"
report.["thresholds"] <- JsonNode.Parse("""{"high":80,"low":60}""")
report.["files"] <- filesNode
Directory.CreateDirectory outDir |> ignore
File.WriteAllText(Path.Combine(outDir, "mutation-report.json"), report.ToJsonString(json))

// ---- counts
let count s = merged.Values |> Seq.filter ((=) s) |> Seq.length
let statuses = [ "Killed"; "Survived"; "NoCoverage"; "Timeout"; "RuntimeError"; "CompileError"; "Ignored"; "NotRun" ]
let detected = count "Killed" + count "Timeout" + count "RuntimeError"
let valid = detected + count "Survived" + count "NoCoverage"
let pct a b = if b = 0 then 0.0 else 100.0 * float a / float b

// Generator statistics from the first generation (before any rollback).
let genStats =
    File.ReadAllLines(Path.Combine(raw, "generate-0.log"))
    |> Array.filter (fun l -> l.StartsWith "  " && not (l.StartsWith "  discover") && not (l.StartsWith "  render") && not (l.StartsWith "  typed index"))
    |> Array.map (fun l -> l.Trim())

let median (xs: float list) =
    match List.sort xs with
    | [] -> 0.0
    | s -> let n = s.Length in if n % 2 = 1 then s.[n / 2] else (s.[n / 2 - 1] + s.[n / 2]) / 2.0

let projectRows =
    [ for f in reports do
          let n = testName f
          let summary = parse (Path.Combine(raw, $"{n}.summary.json"))
          let outcomes = parse (Path.Combine(raw, $"{n}.warm.outcomes.json")) :?> JsonArray |> Seq.map (fun o -> o.AsObject()) |> List.ofSeq
          let ms (o: JsonObject) = o.["Ms"].GetValue<double>()
          let st (o: JsonObject) = o.["Status"].GetValue<string>()
          let note (o: JsonObject) = o.["Note"].GetValue<string>()
          let warmRun = outcomes |> List.filter (fun o -> (st o = "Killed" || st o = "Survived") && not ((note o).StartsWith "fresh"))
          let fresh = outcomes |> List.filter (fun o -> (note o).StartsWith "fresh")
          let g (k: string) = match summary.[k] with null -> "" | v -> v.ToString()
          {| Name = n
             Tests = g "warmTests"
             ColdBaselineMs = g "baselineColdMs"
             WarmBaselineMs = g "warmBaselineMs"
             Covered = g "covered"
             Once = (match summary.["once"] with null -> 0 | v -> v.AsArray().Count)
             Restarts = g "warmRestarts"
             TotalS = (match summary.["warmTotalMs"] with null -> 0.0 | v -> v.GetValue<double>() / 1000.0)
             Median = median (warmRun |> List.map ms)
             Mean = (if warmRun.IsEmpty then 0.0 else warmRun |> List.averageBy ms)
             Max = (if warmRun.IsEmpty then 0.0 else warmRun |> List.map ms |> List.max)
             Fresh = fresh.Length
             Statuses = outcomes |> List.countBy st |> List.sortBy fst
             Failures = outcomes |> List.filter (fun o -> st o = "Timeout" || st o = "RuntimeError" || (note o).Contains "restart failed") |} ]

let siteCount = sites.Length
let siteDropped = sites |> List.filter (fun s -> s.["dropped"].GetValue<bool>()) |> List.length
let byMutator =
    manifest |> List.groupBy (fun m -> str m "mutator")
    |> List.map (fun (k, ms) ->
        let n st = ms |> List.filter (fun m -> merged.[mid m] = st) |> List.length
        k, ms.Length, n "Survived", n "CompileError")
    |> List.sortBy (fun (k, _, _, _) -> k)

// ---- survivor sample (seeded, reproducible)
let survivors = manifest |> List.filter (fun m -> merged.[mid m] = "Survived")
let rng = Random(seed)
let sample = survivors |> List.sortBy (fun _ -> rng.Next()) |> List.truncate sampleSize |> List.sortBy mid

let context (m: JsonObject) =
    let lines = File.ReadAllLines(Path.Combine(source, str m "file"))
    let l = int (str m "line")
    [ for i in max 1 (l - 3) .. min lines.Length (l + 2) -> sprintf "%s%5d  %s" (if i = l then ">" else " ") i lines.[i - 1] ]
    |> String.concat "\n"

let sb = Text.StringBuilder()
let w (s: string) = sb.AppendLine s |> ignore
w $"# Survivor sample: {name}"
w ""
w $"{sample.Length} of {survivors.Length} survivors, drawn with `Random({seed})`. Verdicts are filled in by hand."
w ""
for m in sample do
    w $"""## #{mid m} {str m "file"}:{str m "line"}:{str m "column"} {str m "mutator"}: `{str m "original"}` -> `{str m "replacement"}`"""
    w ""
    w "```fsharp"
    w (context m)
    w "```"
    w ""
    w "- **Verdict:** TODO"
    w "- **Evidence:** TODO"
    w ""
File.WriteAllText(Path.Combine(outDir, "survivor-sample.md"), sb.ToString())

// ---- summary
let f1 (x: float) = x.ToString("F1")
let s = Text.StringBuilder()
let p (x: string) = s.AppendLine x |> ignore
let get k = req k
p $"# Trial summary: {name}"
p ""
p $"- **Sites:** {siteCount} ({siteDropped} dropped by rollback)"
p $"""- **Mutants:** {manifest.Length} ({count "CompileError"} CompileError)"""
p $"""- **Rollback rounds:** {get "--rounds"}"""
p $"""- **Plain build:** {get "--plain"} s"""
p $"""- **Instrumented build (final round):** {get "--instrumented"} s"""
p $"""- **Generation:** {get "--generate"} s"""
p $"- **Mutation score (detected / valid):** {f1 (pct detected valid)}%% ({detected} of {valid})"
p $"""- **Covered score (detected / covered):** {f1 (pct detected (valid - count "NoCoverage"))}%%"""
p ""
p "| Status | Mutants |"
p "|---|---|"
for st in statuses do p $"| {st} | {count st} |"
p ""
p "| Test project | Tests | Cold baseline ms | Warm baseline ms | Covered | Once | Fresh-process runs | Restarts | Warm total s | Median ms/mutant | Mean | Max |"
p "|---|---|---|---|---|---|---|---|---|---|---|---|"
for r in projectRows do
    p $"""| {r.Name} | {r.Tests} | {r.ColdBaselineMs |> float |> f1} | {(if r.WarmBaselineMs = "" then 0.0 else float r.WarmBaselineMs) |> f1} | {r.Covered} | {r.Once} | {r.Fresh} | {r.Restarts} | {f1 r.TotalS} | {f1 r.Median} | {f1 r.Mean} | {f1 r.Max} |"""
p ""
p "Per test project, statuses before merging:"
p ""
for r in projectRows do p $"""- {r.Name}: {r.Statuses |> List.map (fun (k, v) -> $"{k} {v}") |> String.concat ", "}"""
p ""
p "| Mutator | Mutants | Survived | CompileError |"
p "|---|---|---|---|"
for (k, n, sv, ce) in byMutator do p $"| {k} | {n} | {sv} | {ce} |"
p ""
p "Failures (Timeout, RuntimeError, failed restarts):"
p ""
let anyFail = projectRows |> List.exists (fun r -> not r.Failures.IsEmpty)
if not anyFail then p "- none"
for r in projectRows do
    for o in r.Failures do
        let id = o.["Id"].GetValue<int>()
        let m = manifest |> List.find (fun m -> mid m = id)
        p $"""- {r.Name} #{id} {o.["Status"]} ({str m "file"}:{str m "line"} `{str m "original"}` -> `{str m "replacement"}`): {o.["Note"]}"""
p ""
p "Generator statistics (first generation):"
p ""
p "```"
for l in genStats do p l
p "```"
File.WriteAllText(Path.Combine(outDir, "summary.md"), s.ToString())
printfn "%s" (s.ToString())

// Machine-readable totals for the cross-repo table.
let totals = JsonObject()
totals.["name"] <- name
totals.["sites"] <- siteCount
totals.["sitesDropped"] <- siteDropped
totals.["mutants"] <- manifest.Length
for st in statuses do totals.[st] <- count st
totals.["rounds"] <- int (get "--rounds")
totals.["plainS"] <- float (get "--plain")
totals.["instrumentedS"] <- float (get "--instrumented")
totals.["generateS"] <- float (get "--generate")
File.WriteAllText(Path.Combine(outDir, "summary.json"), totals.ToJsonString(json))
