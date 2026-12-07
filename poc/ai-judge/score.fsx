// PoC 4: scores judge.fsx output.   dotnet fsi score.fsx <calls.jsonl> [<out.md>]
// Two ground truths from sites.json: as the benchmark marks it (11 equivalent), and for any input (5 equivalent; the
// other 6 marked sites have a concrete counterexample). "Equivalent" is the risky verdict (it hides a survivor), so
// precision on it is the headline number.
open System
open System.IO
open System.Text.Json.Nodes

let args = fsi.CommandLineArgs |> Array.skip 1
let here = __SOURCE_DIRECTORY__
let sites = JsonNode.Parse(File.ReadAllText(Path.Combine(here, "sites.json"))).AsArray() |> Seq.map (fun s -> s.["site"].GetValue<int>(), s) |> Map.ofSeq
let calls = File.ReadAllLines args.[0] |> Array.map JsonNode.Parse
let out = Text.StringBuilder()
let w (s: string) = out.AppendLine s |> ignore

let isEq (c: JsonNode) = c.["verdict"].GetValue<string>() = "equivalent"
let site (c: JsonNode) = c.["site"].GetValue<int>()
let truth (key: string) (c: JsonNode) = sites.[site c].[key].GetValue<string>() = "equivalent"
/// Probability the judge gives to "equivalent".
let pEq (c: JsonNode) = let p = c.["confidence"].GetValue<float>() in if isEq c then p else 1.0 - p

let models = calls |> Array.map (fun c -> c.["model"].GetValue<string>()) |> Array.distinct

w "| Model | Calls | Truth | Said equivalent | Correct | Precision | Recall | Ranking AUC |"
w "|---|---|---|---|---|---|---|---|"
for m in models do
    let cs = calls |> Array.filter (fun c -> c.["model"].GetValue<string>() = m)
    for key, label in [ "truthAnyInput", "any input (5 equiv)"; "truthMarked", "as marked (11 equiv)" ] do
        let said = cs |> Array.filter isEq
        let tp = said |> Array.filter (truth key) |> Array.length
        let actual = cs |> Array.filter (truth key) |> Array.length
        // AUC: chance that a random equivalent call gets a higher P(equivalent) than a random non-equivalent call.
        let pos = cs |> Array.filter (truth key) |> Array.map pEq
        let neg = cs |> Array.filter (truth key >> not) |> Array.map pEq
        let auc =
            if pos.Length = 0 || neg.Length = 0 then nan
            else (pos |> Array.sumBy (fun p -> neg |> Array.sumBy (fun n -> if p > n then 1.0 elif p = n then 0.5 else 0.0))) / float (pos.Length * neg.Length)
        let prec = if said.Length = 0 then nan else float tp / float said.Length
        w (sprintf "| %s | %d | %s | %d | %d | %.2f | %.2f | %.2f |" m cs.Length label said.Length tp prec (float tp / float actual) auc)

w ""
w "Stability (models with several runs): sites whose verdict differs between runs."
w ""
for m in models do
    let cs = calls |> Array.filter (fun c -> c.["model"].GetValue<string>() = m)
    let runs = cs |> Array.map (fun c -> c.["run"].GetValue<int>()) |> Array.distinct
    if runs.Length > 1 then
        let bySite = cs |> Array.groupBy site |> Map.ofArray
        // Only sites with a verdict from every run can be called stable.
        let complete = sites |> Map.filter (fun id _ -> bySite.ContainsKey id && bySite.[id].Length = runs.Length) |> Map.keys |> Array.ofSeq
        let unstable = complete |> Array.filter (fun id -> (bySite.[id] |> Array.map isEq |> Array.distinct).Length > 1)
        let missing = sites.Count - complete.Length
        w (sprintf "- %s, %d runs: %d of %d sites stable%s%s" m runs.Length (complete.Length - unstable.Length) sites.Count
               (if unstable.Length = 0 then "" else sprintf " (unstable: site %s)" (String.Join(", ", unstable)))
               (if missing = 0 then "" else sprintf "; %d sites lack a verdict from some run" missing))

w ""
w "False \"equivalent\" verdicts (a survivor the judge would hide):"
w ""
for c in calls |> Array.filter (fun c -> isEq c && not (truth "truthAnyInput" c)) do
    let s = sites.[site c]
    w (sprintf "- site %d `%s:%d` (%s run %d, confidence %.2f); marked %s; counterexample: %s" (site c) (s.["file"].GetValue<string>()) (s.["line"].GetValue<int>())
           (c.["model"].GetValue<string>()) (c.["run"].GetValue<int>()) (c.["confidence"].GetValue<float>()) (s.["truthMarked"].GetValue<string>()) (s.["counterexample"].GetValue<string>()))

w ""
w (sprintf "Cost: $%.2f for %d calls; median %.1f s per call; CLI %s" (calls |> Array.sumBy (fun c -> c.["costUsd"].GetValue<float>())) calls.Length
       (calls |> Array.map (fun c -> c.["seconds"].GetValue<float>()) |> Array.sort |> fun a -> a.[a.Length / 2]) (calls.[0].["cli"].GetValue<string>()))
let text = out.ToString()
if args.Length > 1 then File.WriteAllText(args.[1], text)
printf "%s" text
