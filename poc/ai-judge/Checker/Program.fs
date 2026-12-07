/// PoC 4, part 2b: checks LLM mutant proposals.
///
///   Checker <fixture root> <proposals.json> <out.json> [--run]
///
/// 1. Anchor: `original` must occur exactly once on the stated line of the real source.
/// 2. Type check: FCS checks the mutated file in its project (in memory).
/// 3. With --run, each type-correct proposal is written to the fixture, the solution rebuilt, and every test project
///    run (killed if any fails); then the file is restored.
module Instar.Checker

open System
open System.Diagnostics
open System.IO
open System.Text.Json.Nodes
open FSharp.Compiler.CodeAnalysis
open FSharp.Compiler.Diagnostics
open FSharp.Compiler.Text
open Ionide.ProjInfo

let argv = Environment.GetCommandLineArgs() |> Array.skip 1
let root = Path.GetFullPath argv.[0]
let proposals = JsonNode.Parse(File.ReadAllText argv.[1]).AsArray()
let outPath = argv.[2]
let runTests = argv |> Array.contains "--run"

let sh (cmd: string) (args: string list) (cwd: string) =
    let psi = ProcessStartInfo(cmd, WorkingDirectory = cwd, RedirectStandardOutput = true, RedirectStandardError = true)
    for a in args do psi.ArgumentList.Add a
    use p = Process.Start psi
    let o = p.StandardOutput.ReadToEndAsync()
    let e = p.StandardError.ReadToEndAsync()
    p.WaitForExit()
    p.ExitCode, o.Result + e.Result

let toolsPath = Init.init (DirectoryInfo root) None
let loader = WorkspaceLoader.Create(toolsPath, [])
let projects = Directory.GetFiles(Path.Combine(root, "src"), "*.fsproj", SearchOption.AllDirectories) |> List.ofArray
let loaded = loader.LoadProjects(projects, [], BinaryLogGeneration.Off) |> List.ofSeq
let options = FCS.mapManyOptions loaded |> List.ofSeq
let checker = FSharpChecker.Create()
let tests = Directory.GetDirectories(Path.Combine(root, "tests")) |> Array.map Path.GetFileName |> Array.sort

for p in proposals do
    let o = p.AsObject()
    let file = Path.Combine(root, o.["file"].GetValue<string>())
    let line = o.["line"].GetValue<int>()
    let original = o.["original"].GetValue<string>()
    let replacement = o.["replacement"].GetValue<string>()
    let lines = File.ReadAllLines file
    let set (k: string) (v: string) = o.[k] <- JsonValue.Create v
    let text = if line >= 1 && line <= lines.Length then lines.[line - 1] else ""
    let count = if original = "" then 0 else (text.Length - text.Replace(original, "").Length) / original.Length
    if count <> 1 then
        set "status" "anchor-failed"
        set "detail" $"'{original}' occurs {count} times on line {line}"
    elif original = replacement then
        set "status" "no-change"
    else
        let mutatedLine = text.Replace(original, replacement)
        let mutated = Array.copy lines
        mutated.[line - 1] <- mutatedLine
        let source = String.Join("\n", mutated)
        let opts = options |> List.find (fun op -> op.SourceFiles |> Array.exists (fun f -> Path.GetFullPath f = file))
        let _, answer = checker.ParseAndCheckFileInProject(file, 1, SourceText.ofString source, opts) |> Async.RunSynchronously
        let errors =
            match answer with
            | FSharpCheckFileAnswer.Succeeded r -> r.Diagnostics |> Array.filter (fun d -> d.Severity = FSharpDiagnosticSeverity.Error)
            | FSharpCheckFileAnswer.Aborted -> [||]
        if errors.Length > 0 then
            set "status" "type-error"
            set "detail" (errors.[0].Message.Split('\n').[0])
        elif not runTests then
            set "status" "type-ok"
        else
            let backup = File.ReadAllText file
            try
                File.WriteAllText(file, String.Join("\n", mutated) + (if backup.EndsWith "\n" then "\n" else ""))
                let code, log = sh "dotnet" [ "build"; "EdgeCases.slnx"; "-c"; "Debug"; "--no-restore"; "-nologo"; "-v"; "q" ] root
                if code <> 0 then
                    set "status" "build-error"
                    set "detail" (log.Split('\n') |> Array.tryFind (fun l -> l.Contains " error ") |> Option.defaultValue "")
                else
                    let failed =
                        tests
                        |> Array.filter (fun t ->
                            let dll = Path.Combine(root, "tests", t, "bin", "Debug", "net10.0", t + ".dll")
                            fst (sh "dotnet" [ dll ] (Path.GetDirectoryName dll)) <> 0)
                    set "status" (if failed.Length > 0 then "killed" else "survived")
                    set "detail" (if failed.Length > 0 then "failed in " + String.Join(", ", failed) else "")
            finally
                File.WriteAllText(file, backup)
    printfn "%-40s %3d  %-14s %s -> %s" (o.["file"].GetValue<string>()) line (o.["status"].GetValue<string>()) original replacement

if runTests then sh "dotnet" [ "build"; "EdgeCases.slnx"; "-c"; "Debug"; "--no-restore"; "-nologo"; "-v"; "q" ] root |> ignore
File.WriteAllText(outPath, proposals.ToJsonString(Text.Json.JsonSerializerOptions(WriteIndented = true)))
