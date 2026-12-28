/// The fake `claude` CLI (`tests/Instar.FakeClaude`, a program built beside this assembly) and what it records.
module Instar.Ai.Tests.Fake

open System
open System.IO
open System.Text

/// Runs `f` with a new temporary folder, deleted afterwards (a folder that can't be deleted is left).
let withTempDir (prefix: string) (f: string -> 'a) =
    let dir = Directory.CreateTempSubdirectory(prefix).FullName

    try
        f dir
    finally
        try
            Directory.Delete(dir, true)
        with _ ->
            ()

/// A copy of the fake in a folder of its own, where it keeps what it records and reads its replies.
type Fake =
    {
        Folder: string
        /// The fake's full path.
        Command: string
    }

/// One call, as the fake recorded it.
type Call =
    {
        Arguments: string list
        /// `pwd -P`: the working folder with links resolved.
        WorkingFolder: string
        /// `ls -A` of the working folder as the call started.
        Listing: string
        Stdin: byte array
        ProcessId: int
        /// It got as far as writing its answer: it wasn't killed.
        Ended: bool
    }

/// The fake's build output, beside this assembly's: `tests/Instar.FakeClaude/bin/<configuration>/<framework>`.
let private built =
    AppContext.BaseDirectory.Replace("Instar.Ai.Tests", "Instar.FakeClaude")

/// The fake's program as a folder holds it: `claude.exe` on Windows, `claude` elsewhere.
let programName =
    if OperatingSystem.IsWindows() then
        "claude.exe"
    else
        "claude"

/// Copies the fake (its program and what it runs on) into `dir`, and gives the program's full path.
let copyTo (dir: string) =
    for file in Directory.GetFiles built do
        File.Copy(file, Path.Combine(dir, Path.GetFileName file))

    Path.Combine(dir, programName)

/// The fake is a framework-dependent program, whose launcher finds .NET through DOTNET_ROOT unless it's in the default
/// place. The provider starts it with this process's environment, so DOTNET_ROOT is set here when it isn't: to the
/// .NET this process runs on (its runtime folder is `<root>/shared/Microsoft.NETCore.App/<version>/`).
let private dotnetRootSet =
    lazy
        (if String.IsNullOrEmpty(Environment.GetEnvironmentVariable "DOTNET_ROOT") then
             let runtime =
                 DirectoryInfo(Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory())

             Environment.SetEnvironmentVariable("DOTNET_ROOT", runtime.Parent.Parent.Parent.FullName))

/// Runs `f` with a fresh copy of the fake, deleted afterwards.
let withFake (f: Fake -> 'a) =
    dotnetRootSet.Force()
    withTempDir "instar-fake-claude-" (fun dir -> f { Folder = dir; Command = copyTo dir })

/// Sets a reply file: `reply.<part>` for every call, or `reply.<n>.<part>` for call n (`out`, `err`, `exit`, `sleep`).
let reply (fake: Fake) (call: int option) (part: string) (text: string) =
    let name =
        match call with
        | Some n -> $"reply.{n}.{part}"
        | None -> $"reply.{part}"

    File.WriteAllText(Path.Combine(fake.Folder, name), text)

let private read (folder: string) =
    let file name = Path.Combine(folder, name)
    // Each argument ends with a NUL, so the last piece after splitting is empty.
    let pieces = File.ReadAllText(file "args", Encoding.UTF8).Split '\000'

    {
        Arguments = pieces |> Array.take (pieces.Length - 1) |> List.ofArray
        WorkingFolder = File.ReadAllText(file "cwd").TrimEnd '\n'
        Listing = File.ReadAllText(file "listing")
        Stdin =
            if File.Exists(file "stdin") then
                File.ReadAllBytes(file "stdin")
            else
                [||]
        ProcessId = int (File.ReadAllText(file "pid").Trim())
        Ended = File.Exists(file "ended")
    }

let private recorded (kind: string) (fake: Fake) =
    let dir = Path.Combine(fake.Folder, kind)

    if Directory.Exists dir then
        Directory.GetDirectories dir
        |> Array.sortBy (fun d -> int (Path.GetFileName d))
        |> Array.map read
        |> List.ofArray
    else
        []

/// The calls other than `--version`, the first first.
let calls = recorded "calls"

/// The `--version` calls.
let versions = recorded "versions"

/// The CLI's stream (`claude -p --output-format stream-json --verbose`) around a result line: the session's start,
/// then, when `answeredBy` names a model, the assistant message giving the answer through StructuredOutput, then the
/// result. As M4 T5's real call wrote it, cut down.
let streamed (answeredBy: string option) (resultLine: string) =
    let init =
        """{"type":"system","subtype":"init","cwd":"/work/call","tools":["StructuredOutput"],"model":"claude-sonnet-5-5"}"""

    let answer =
        answeredBy
        |> Option.map (fun m ->
            sprintf
                "{\"type\":\"assistant\",\"message\":{\"model\":\"%s\",\"role\":\"assistant\",\"content\":[{\"type\":\"tool_use\",\"name\":\"StructuredOutput\",\"input\":{}}]},\"parent_tool_use_id\":null}"
                m)
        |> Option.toList

    String.concat "\n" ([ init ] @ answer @ [ resultLine ]) + "\n"

/// A CLI result line, as the stream's last line (and `--output-format json` alone) has it.
let resultLine (model: string) (cost: decimal) (structured: string) =
    let c = cost.ToString(Globalization.CultureInfo.InvariantCulture)

    sprintf
        "{\"type\":\"result\",\"subtype\":\"success\",\"is_error\":false,\"result\":\"\",\"total_cost_usd\":%s,\"structured_output\":%s,\"modelUsage\":{\"%s\":{\"inputTokens\":900,\"outputTokens\":120,\"cacheReadInputTokens\":10,\"cacheCreationInputTokens\":20,\"costUSD\":%s}}}"
        c
        structured
        model
        c

/// The CLI's stream for an answer from `model`.
let result (model: string) (cost: decimal) (structured: string) =
    streamed (Some model) (resultLine model cost structured)

/// An answer in the verdict schema.
let answer =
    """{"verdict":"equivalent","confidence":0.8,"distinguishing_input":"none","reason":"x + 0 is x"}"""

/// An error, as the CLI's stream ends with one.
let error (subtype: string) (text: string) (cost: decimal) =
    let c = cost.ToString(Globalization.CultureInfo.InvariantCulture)

    sprintf
        "{\"type\":\"result\",\"subtype\":\"%s\",\"is_error\":true,\"result\":\"%s\",\"total_cost_usd\":%s,\"modelUsage\":{}}"
        subtype
        text
        c
    |> streamed None
