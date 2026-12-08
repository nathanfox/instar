// Compares the per-mutant verdicts of two runs of the same repository (raw folders), test project by test project:
// for example full-suite against per-test selection. Mutant ids must match; the manifests are compared first.
//   dotnet fsi compare-runs.fsx <raw A> <raw B>
open System.IO
open System.Text.Json.Nodes
let a, b = fsi.CommandLineArgs.[1], fsi.CommandLineArgs.[2]
if File.ReadAllText(Path.Combine(a, "manifest.json")) <> File.ReadAllText(Path.Combine(b, "manifest.json")) then
    failwith "manifests differ: the runs mutated different code"
let load (f: string) =
    JsonNode.Parse(File.ReadAllText f).AsArray()
    |> Seq.map (fun o -> o.["Id"].GetValue<int>(), (o.["Status"].GetValue<string>(), o.["Note"].GetValue<string>(), o.["Ms"].GetValue<double>()))
    |> Map.ofSeq
let mutable total = 0
for fa in Directory.GetFiles(a, "*.warm.outcomes.json") |> Array.sort do
    let fb = Path.Combine(b, Path.GetFileName fa)
    if File.Exists fb then
        let x, y = load fa, load fb
        let ran (m: Map<int, string * string * double>) = m |> Map.filter (fun _ (s, _, _) -> s <> "NoCoverage" && s <> "Ignored" && s <> "CompileError")
        let both = Set.intersect (ran x |> Map.keys |> set) (ran y |> Map.keys |> set)
        let diffs = [ for id in both do
                          let (sa, na, _), (sb, nb, _) = x.[id], y.[id]
                          if sa <> sb then yield id, sa, na, sb, nb ]
        let ms (m: Map<int, string * string * double>) = both |> Seq.sumBy (fun id -> let (_, _, t) = m.[id] in t)
        total <- total + diffs.Length
        printfn "%s: %d mutants run in both, %d differ; mutant time A %.1f s, B %.1f s" (Path.GetFileName(fa).Replace(".warm.outcomes.json", "")) both.Count diffs.Length (ms x / 1000.0) (ms y / 1000.0)
        for (id, sa, na, sb, nb) in diffs do printfn "  #%d A %s (%s) vs B %s (%s)" id sa na sb nb
printfn "compare-runs: %d differences in all" total
