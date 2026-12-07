// PoC 4, part 2a: ask the model for mutant proposals on a few F# files, through `claude -p`.
//
//   dotnet fsi propose.fsx --out <dir> [--model sonnet]
//
// Each file is sent with all comments removed (line numbers kept). The model returns mutants as
// {line, original, replacement, rationale}: `original` must be an exact substring of that line. Same isolation as
// judge.fsx. Writes <out>/proposals.json.

open System
open System.Diagnostics
open System.IO
open System.Text.Json.Nodes

let args = fsi.CommandLineArgs |> Array.skip 1
let arg name = args |> Array.tryFindIndex ((=) name) |> Option.map (fun i -> args.[i + 1])
let here = __SOURCE_DIRECTORY__
let bench = Path.GetFullPath(Path.Combine(here, "..", "..", "bench", "EdgeCases"))
let outDir = Directory.CreateDirectory(arg "--out" |> Option.defaultValue (Path.Combine(here, "results", "proposals"))).FullName
let model = arg "--model" |> Option.defaultValue "sonnet"
let files = [ "src/EdgeCases.Core/Collections.fs"; "src/EdgeCases.Core/OptionResult.fs"; "src/EdgeCases.Core/Patterns.fs"; "src/EdgeCases.Core/Objects.fs" ]

let stripComments (lines: string[]) =
    lines |> Array.map (fun l -> if l.TrimStart().StartsWith "//" then "" else (let i = l.IndexOf "//@" in if i >= 0 then l.Substring(0, i).TrimEnd() else l))

let systemPrompt =
    "You help with mutation testing of F# code. Propose mutants: small, realistic faults a developer could plausibly "
    + "introduce, which a good test suite should catch. Prefer domain-level faults (wrong collection function, wrong "
    + "case of an option or result, off-by-one in a range, swapped arguments, wrong default, dropped element) over "
    + "the simple operator swaps that rule-based tools already make. Each mutant must change exactly one line and must "
    + "still type-check. Answer only through the structured output."

let schema =
    """{"type":"object","properties":{"mutants":{"type":"array","maxItems":8,"items":{"type":"object","properties":{"""
    + """"line":{"type":"integer"},"original":{"type":"string"},"replacement":{"type":"string"},"rationale":{"type":"string"}},"""
    + """"required":["line","original","replacement","rationale"],"additionalProperties":false}}},"required":["mutants"],"additionalProperties":false}"""

let emptyDir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "instar-propose-empty-" + string (Guid.NewGuid()))).FullName

let call (prompt: string) =
    let psi = ProcessStartInfo("claude", WorkingDirectory = emptyDir, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true)
    for a in [ "-p"; "--model"; model; "--effort"; "medium"; "--system-prompt"; systemPrompt; "--json-schema"; schema
               "--output-format"; "json"; "--no-session-persistence"; "--tools"; ""; "--strict-mcp-config"; "--setting-sources"; "" ] do
        psi.ArgumentList.Add a
    use p = Process.Start psi
    p.StandardInput.Write prompt
    p.StandardInput.Close()
    let out = p.StandardOutput.ReadToEnd()
    p.WaitForExit()
    JsonNode.Parse out

let all = JsonArray()
for f in files do
    let lines = File.ReadAllLines(Path.Combine(bench, f)) |> stripComments
    let numbered = lines |> Array.mapi (fun i l -> sprintf "%4d  %s" (i + 1) l) |> String.concat "\n"
    let prompt =
        $"File `{f}` (comments removed, line numbers kept):\n\n```fsharp\n{numbered}\n```\n\n"
        + "Propose up to 8 mutants for this file. For each, give the line number, the exact text on that line to replace "
        + "(`original`, copied character for character), the replacement text, and a one-sentence rationale."
    let j = call prompt
    let ms = j.["structured_output"].["mutants"].AsArray()
    printfn "%s: %d proposals ($%.4f)" f ms.Count (j.["total_cost_usd"].GetValue<float>())
    for m in ms do
        let o = m.DeepClone().AsObject()
        o.["file"] <- JsonValue.Create f
        o.["model"] <- JsonValue.Create model
        all.Add o

File.WriteAllText(Path.Combine(outDir, "proposals.json"), all.ToJsonString(Text.Json.JsonSerializerOptions(WriteIndented = true)))
printfn "%d proposals written to %s" all.Count outDir
