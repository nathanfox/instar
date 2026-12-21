// M4 T3: one judge call through the product's provider (Instar.Ai's `claude` value, with its isolation), on a prompt
// that prompts.fsx saved. For the smoke call T3 makes after the owner's go-ahead; it sends nothing with --dry-run.
//
//   dotnet build src/Instar.Ai
//   dotnet fsi tools/rank-eval/judge-one.fsx --prompt tools/rank-eval/out/prompts/fsharp-bench/EdgeCases_8.txt \
//       --model claude-sonnet-5-5 [--effort medium] [--max-cost 0.05] [--dry-run]
//
// The prompt file is the system prompt, "\n\n=====\n\n" and the prompt, with a final newline (prompts.fsx's format).
// Prints what would run (the command line, long values by size), the CLI's version and, unless --dry-run, the
// answer: verdict, confidence, distinguishing input, reason, the models with their tokens, the cost and the attempts.
// Appends the answer to out/judge-one.jsonl.

#r "../../src/Instar.Ai/bin/Debug/net10.0/Instar.Ai.dll"

open System
open System.Globalization
open System.IO
open System.Text
open System.Text.Json
open System.Threading
open Instar.Ai
open Instar.Ai.Provider

let args = fsi.CommandLineArgs |> Array.skip 1

let arg name =
    args
    |> Array.tryFindIndex ((=) name)
    |> Option.map (fun i -> args[i + 1])

let required name =
    arg name |> Option.defaultWith (fun () -> failwithf "%s is required" name)

let dryRun = Array.contains "--dry-run" args
let promptFile = Path.GetFullPath(required "--prompt")
let separator = "\n\n=====\n\n"
let saved = File.ReadAllText promptFile

let systemPrompt, prompt =
    match saved.IndexOf separator with
    | -1 -> failwithf "%s has no separator line (=====): not a file prompts.fsx wrote" promptFile
    | i ->
        let rest = saved.Substring(i + separator.Length)
        saved.Substring(0, i), (if rest.EndsWith "\n" then rest.Substring(0, rest.Length - 1) else rest)

let settings =
    { Claude.defaults (required "--model") with
        Effort = arg "--effort" |> Option.defaultValue "medium"
    }

let request =
    {
        SystemPrompt = systemPrompt
        Prompt = prompt
        MaxCostUsd = Decimal.Parse(arg "--max-cost" |> Option.defaultValue "0.05", CultureInfo.InvariantCulture)
    }

let provider = Claude.provider settings
let bytes (s: string) = Encoding.UTF8.GetByteCount s

let shownArgument (a: string) =
    if a = "" then "\"\""
    elif a.Length > 60 then $"<{bytes a} bytes>"
    else a

printfn "Provider: %s" provider.Description
printfn "Command line: %s" (provider.CommandLine request |> List.map shownArgument |> String.concat " ")
printfn "On stdin: %s (%d bytes, system prompt %d bytes, schema %d bytes)" promptFile (bytes prompt) (bytes systemPrompt) (bytes Verdict.schema)
printfn "Ceiling over all attempts: $%s" (Claude.budgetText request.MaxCostUsd)

let available =
    match provider.Check() with
    | Ok a ->
        printfn "CLI: %s (%s)" a.Version a.Command
        a
    | Error e ->
        eprintfn "%s" e
        exit 4

if dryRun then
    printfn "Dry run: nothing sent."
    exit 0

match provider.Judge request CancellationToken.None with
| Error e ->
    eprintfn "No verdict (%A): %s" e.Kind (JudgeError.message e)
    eprintfn "Spent $%s in %.1f s" (e.CostUsd.ToString CultureInfo.InvariantCulture) e.Duration.TotalSeconds
    exit 1
| Ok a ->
    let j = a.Judgement
    printfn "Verdict: %s, confidence %.2f" (Verdict.name j.Verdict) j.Confidence
    printfn "Distinguishing input: %s" j.DistinguishingInput
    printfn "Reason: %s" j.Reason

    for m in a.Models do
        printfn
            "Model %s: %d in, %d out, %d cache read, %d cache written, $%s"
            m.Model
            m.InputTokens
            m.OutputTokens
            m.CacheReadInputTokens
            m.CacheCreationInputTokens
            (m.CostUsd.ToString CultureInfo.InvariantCulture)

    printfn "Cost $%s, %d attempt(s), %.1f s" (a.CostUsd.ToString CultureInfo.InvariantCulture) a.Attempts a.Duration.TotalSeconds

    let line =
        JsonSerializer.Serialize(
            {|
                time = DateTimeOffset.UtcNow
                prompt = Path.GetRelativePath(Path.Combine(__SOURCE_DIRECTORY__, "..", ".."), promptFile)
                model = settings.Model
                effort = settings.Effort
                cli = available.Version
                verdict = Verdict.name j.Verdict
                confidence = j.Confidence
                distinguishingInput = j.DistinguishingInput
                reason = j.Reason
                models =
                    a.Models
                    |> List.map (fun m ->
                        {|
                            model = m.Model
                            inputTokens = m.InputTokens
                            outputTokens = m.OutputTokens
                            cacheReadInputTokens = m.CacheReadInputTokens
                            cacheCreationInputTokens = m.CacheCreationInputTokens
                            costUsd = m.CostUsd
                        |})
                costUsd = a.CostUsd
                attempts = a.Attempts
                seconds = a.Duration.TotalSeconds
            |}
        )

    let out = Path.Combine(__SOURCE_DIRECTORY__, "out")
    Directory.CreateDirectory out |> ignore
    File.AppendAllText(Path.Combine(out, "judge-one.jsonl"), line + "\n")
