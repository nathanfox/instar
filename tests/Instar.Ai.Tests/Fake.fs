/// The fake `claude` CLI (`tests/fake-claude/claude`, embedded in this assembly) and what it records.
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

let private script =
    use stream =
        typeof<Call>.Assembly.GetManifestResourceStream "Instar.Ai.Tests.fake-claude"

    use reader = new StreamReader(stream, Encoding.UTF8)
    reader.ReadToEnd()

/// Runs `f` with a fresh copy of the fake, named `claude`, deleted afterwards.
let withFake (f: Fake -> 'a) =
    withTempDir "instar-fake-claude-" (fun dir ->
        let command = Path.Combine(dir, "claude")
        File.WriteAllText(command, script)
        File.SetUnixFileMode(command, enum<UnixFileMode> 0o755)
        f { Folder = dir; Command = command })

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

/// A CLI result in the shape `claude -p --output-format json` writes.
let result (model: string) (cost: decimal) (structured: string) =
    let c = cost.ToString(Globalization.CultureInfo.InvariantCulture)

    sprintf
        "{\"type\":\"result\",\"subtype\":\"success\",\"is_error\":false,\"result\":\"\",\"total_cost_usd\":%s,\"structured_output\":%s,\"modelUsage\":{\"%s\":{\"inputTokens\":900,\"outputTokens\":120,\"cacheReadInputTokens\":10,\"cacheCreationInputTokens\":20,\"costUSD\":%s}}}"
        c
        structured
        model
        c

/// An answer in the verdict schema.
let answer =
    """{"verdict":"equivalent","confidence":0.8,"distinguishing_input":"none","reason":"x + 0 is x"}"""

/// An error result, as the CLI writes one.
let error (subtype: string) (text: string) (cost: decimal) =
    let c = cost.ToString(Globalization.CultureInfo.InvariantCulture)

    sprintf
        "{\"type\":\"result\",\"subtype\":\"%s\",\"is_error\":true,\"result\":\"%s\",\"total_cost_usd\":%s,\"modelUsage\":{}}"
        subtype
        text
        c
