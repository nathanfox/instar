// Compares the warm and cold verdicts of every test project in a raw results folder. Warm runs reuse one test
// process across mutants; cold runs start a fresh process per mutant, the reference. Any difference is a warm-host
// soundness problem (or a flaky test), so each is listed.
//   dotnet fsi warm-vs-cold.fsx <raw dir>
open System.IO
open System.Text.Json.Nodes
let raw = fsi.CommandLineArgs.[1]
let statuses (f: string) =
    JsonNode.Parse(File.ReadAllText f).AsArray()
    |> Seq.map (fun o -> o.["Id"].GetValue<int>(), (o.["Status"].GetValue<string>(), o.["Note"].GetValue<string>(), o.["Ms"].GetValue<double>()))
    |> Map.ofSeq
let mutable total = 0
for warmFile in Directory.GetFiles(raw, "*.warm.outcomes.json") |> Array.sort do
    let coldFile = warmFile.Replace(".warm.", ".cold.")
    if File.Exists coldFile then
        let w, c = statuses warmFile, statuses coldFile
        let diffs = [ for KeyValue(id, (ws, wn, _)) in w do
                          match c.TryFind id with
                          | Some (cs, cn, _) when cs <> ws -> yield id, ws, wn, cs, cn
                          | _ -> () ]
        total <- total + diffs.Length
        let name = Path.GetFileName(warmFile).Replace(".warm.outcomes.json", "")
        let coldMs = c |> Map.toList |> List.sumBy (fun (_, (_, _, ms)) -> ms)
        let warmMs = w |> Map.toList |> List.sumBy (fun (_, (_, _, ms)) -> ms)
        printfn "warm vs cold %s: %d mutants compared, %d differ; mutant time warm %.1f s, cold %.1f s" name w.Count diffs.Length (warmMs / 1000.0) (coldMs / 1000.0)
        for (id, ws, wn, cs, cn) in diffs do printfn "  #%d warm %s (%s) vs cold %s (%s)" id ws wn cs cn
printfn "warm vs cold: %d differences in all" total
