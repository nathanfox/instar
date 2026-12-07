// PoC 4, part 3: a declared-mutant gate.
//   dotnet fsi gate.fsx select <declared.txt> <manifest.json> <filtered.json>   keep only the declared mutants
//   dotnet fsi gate.fsx check <declared.txt> <filtered.json> <report.json>...   exit 1 if a declared mutant survives
// Mutants come from the PoC 2 generator; kinds follow the //@ marker names (boundary, negate, arith, string, ...).
open System
open System.IO
open System.Collections.Generic
open System.Text.Json.Nodes

let args = fsi.CommandLineArgs |> Array.skip 1

let declarations =
    File.ReadAllLines args.[1]
    |> Array.map (fun l -> l.Trim())
    |> Array.filter (fun l -> l <> "" && not (l.StartsWith "#"))
    |> Array.map (fun l ->
        let p = l.Split(' ', StringSplitOptions.RemoveEmptyEntries)
        let file, line = p.[0].Substring(0, p.[0].LastIndexOf ':'), int (p.[0].Substring(p.[0].LastIndexOf ':' + 1))
        file, line, p.[1].Split ',' |> Set.ofArray)

let kindOf (m: JsonNode) =
    let o, r = m.["original"].GetValue<string>(), m.["replacement"].GetValue<string>()
    match m.["mutator"].GetValue<string>() with
    | "Comparison" -> if (o.StartsWith "<") = (r.StartsWith "<") then "boundary" else "negate"
    | "Equality" -> "negate"
    | "Arithmetic" | "Bitwise" -> "arith"
    | "String" -> "string"
    | "Boolean" | "Conditional" -> "cond"
    | "Logical" -> "logic"
    | "Option" -> "option"
    | "Result" -> "result"
    | "ModuleFunction" -> "modulefn"
    | other -> other.ToLowerInvariant()

let declaredFor (m: JsonNode) =
    declarations
    |> Array.tryFind (fun (f, l, kinds) ->
        f = m.["file"].GetValue<string>() && l = m.["line"].GetValue<int>() && (kinds.Contains "*" || kinds.Contains(kindOf m)))

match args.[0] with
| "select" ->
    let all = JsonNode.Parse(File.ReadAllText args.[2]).AsArray()
    let keep = JsonArray(all |> Seq.filter (fun m -> (declaredFor m).IsSome && isNull m.["status"]) |> Seq.map (fun m -> m.DeepClone()) |> Array.ofSeq)
    File.WriteAllText(args.[3], keep.ToJsonString())
    printfn "gate: %d declarations select %d of %d mutants" declarations.Length keep.Count all.Count
| "check" ->
    let mutants = JsonNode.Parse(File.ReadAllText args.[2]).AsArray()
    // A mutant is killed if any test project killed it (timeouts and crashes count as kills).
    let status = Dictionary<string, string>()
    for report in args.[3..] do
        for f in JsonNode.Parse(File.ReadAllText report).["files"].AsObject() do
            for m in f.Value.["mutants"].AsArray() do
                let id, s = m.["id"].GetValue<string>(), m.["status"].GetValue<string>()
                let rank (x: string) = match x with "Killed" -> 0 | "Survived" -> 1 | _ -> 2
                let s = if s = "Timeout" || s = "RuntimeError" then "Killed" else s
                // Across test projects: killed beats survived beats no coverage.
                if not (status.ContainsKey id) || rank s < rank status.[id] then status.[id] <- s
    let mutable failures = 0
    for (file, line, kinds) in declarations do
        // Each declaration's own mutants, even when another declaration covers the same line.
        let ms =
            mutants
            |> Seq.filter (fun m -> m.["file"].GetValue<string>() = file && m.["line"].GetValue<int>() = line && (kinds.Contains "*" || kinds.Contains(kindOf m)))
            |> List.ofSeq
        let alive = ms |> List.filter (fun m -> status.GetValueOrDefault(string (m.["id"].GetValue<int>()), "missing") <> "Killed")
        let verdict = if ms.IsEmpty then "FAIL (no mutant)" elif alive.IsEmpty then "pass" else "FAIL"
        if verdict <> "pass" then failures <- failures + 1
        printfn "%-6s %s:%d %s  (%d declared mutants%s)" (verdict.Split(' ').[0]) file line (String.Join(",", kinds)) ms.Length
            (if alive.IsEmpty then "" else ": " + String.Join("; ", alive |> List.map (fun m -> $"""{m.["original"]} -> {m.["replacement"]} {status.GetValueOrDefault(string (m.["id"].GetValue<int>()), "missing")}""")))
    printfn "gate: %d of %d declarations failed" failures declarations.Length
    exit (if failures > 0 then 1 else 0)
| c -> failwithf "unknown command %s" c
