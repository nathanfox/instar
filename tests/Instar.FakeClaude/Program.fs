/// A fake `claude` CLI for Instar's tests (M4 T3; a program since M5 T3, so that it runs on Windows, where Instar's
/// provider refuses batch files). It never calls a model. It records each call and answers as the files beside it say,
/// so each test copies it, its whole output folder, into a folder of its own:
///
///   calls/<n>/args      the arguments, each ended by a NUL byte, in UTF-8
///   calls/<n>/cwd       the working folder, as the system gives it (links resolved, as `pwd -P` would)
///   calls/<n>/listing   what the working folder held when the call started (`ls -A`: a name a line, sorted)
///   calls/<n>/stdin     what came on stdin, byte for byte
///   calls/<n>/pid       its process id, made first and exclusively: the call's claim on its number
///   calls/<n>/started   when it started and, if it got that far, ended (seconds since 1970)
///   calls/<n>/ended
///   calls.log           a line per call: its process id, number and path
///
/// `--version` calls are recorded the same way under versions/<n>/ and print `version` (default "2.1.319 (Claude
/// Code)"), exiting with `version.exit` if present. Other calls are numbered from 1 and answer with reply.<n>.out
/// (else reply.out; else a success from the --model argument, as the CLI's stream-json writes it), print reply.<n>.err
/// (else reply.err) on stderr, sleep reply.<n>.sleep seconds (else reply.sleep) after reading stdin, leave a process
/// holding stdout and stderr open for reply.<n>.linger seconds (else reply.linger), and exit with reply.<n>.exit
/// (else reply.exit, else 0).
///
/// It's framework-dependent: its apphost finds .NET as any other does (DOTNET_ROOT, else the default install).
module Instar.FakeClaude.Program

open System
open System.Diagnostics
open System.Globalization
open System.IO
open System.Text
open System.Text.Json
open System.Threading

/// The folder the fake was copied to: where it records and reads its replies.
let private here = Path.TrimEndingDirectorySeparator AppContext.BaseDirectory

/// The argument a lingering child is started with: it only waits, holding the streams it was given.
let private lingerFlag = "--fake-claude-linger"

let private utf8 = UTF8Encoding false

let private now () =
    DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString CultureInfo.InvariantCulture
    + "\n"

/// Writes standard output or error as bytes, with `\n` line ends on every system, as the CLI does.
let private emitBytes (stream: Stream) (bytes: byte array) =
    stream.Write(bytes, 0, bytes.Length)
    stream.Flush()

let private emit (stream: Stream) (text: string) = emitBytes stream (utf8.GetBytes text)

/// Claims the first free number under `dir` by creating its pid file exclusively, before anything else is recorded,
/// so calls running at once get numbers of their own. Making the number's folder isn't the claim: two calls can both
/// make it (or find it made).
let rec private claim (dir: string) (n: int) =
    let folder = Path.Combine(dir, string n)
    Directory.CreateDirectory folder |> ignore
    let pid = Path.Combine(folder, "pid")

    let claimed =
        try
            use file = new FileStream(pid, FileMode.CreateNew, FileAccess.Write, FileShare.Read)
            emit file (string Environment.ProcessId + "\n")
            true
        with :? IOException when File.Exists pid ->
            false

    if claimed then n, folder else claim dir (n + 1)

/// Appends a line to a log the calls running at once share, one writer at a time: on Windows a second writer is
/// refused while one has the file open, so it's tried again.
let private appendShared (path: string) (line: string) =
    let deadline = Stopwatch.StartNew()

    let rec attempt () =
        try
            use file = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read)
            emit file line
        with :? IOException when deadline.Elapsed < TimeSpan.FromSeconds 10.0 ->
            Thread.Sleep 10
            attempt ()

    attempt ()

/// Records a call under `kind` (`calls` or `versions`): its number and folder.
let private record (kind: string) (arguments: string array) =
    let dir = Path.Combine(here, kind)
    Directory.CreateDirectory dir |> ignore
    let n, folder = claim dir 1
    let file name = Path.Combine(folder, name)

    File.WriteAllText(file "args", arguments |> Array.map (fun a -> a + "\000") |> String.concat "", utf8)

    let cwd = Directory.GetCurrentDirectory()
    File.WriteAllText(file "cwd", cwd + "\n", utf8)

    let listing =
        Directory.EnumerateFileSystemEntries cwd
        |> Seq.map Path.GetFileName
        |> Seq.sortWith (fun a b -> String.CompareOrdinal(a, b))
        |> Seq.map (fun name -> name + "\n")
        |> String.concat ""

    File.WriteAllText(file "listing", listing, utf8)
    File.WriteAllText(file "started", now (), utf8)
    appendShared (Path.Combine(here, kind + ".log")) $"{Environment.ProcessId} {n} {Environment.ProcessPath}\n"
    n, folder

/// A reply file's text: call n's own (`reply.<n>.<part>`), else every call's (`reply.<part>`).
let private pick (n: int) (part: string) =
    [ $"reply.{n}.{part}"; $"reply.{part}" ]
    |> List.map (fun name -> Path.Combine(here, name))
    |> List.tryFind File.Exists
    |> Option.map File.ReadAllBytes

let private text (bytes: byte array) = utf8.GetString(bytes).Trim()

let private seconds (bytes: byte array) =
    TimeSpan.FromSeconds(Double.Parse(text bytes, CultureInfo.InvariantCulture))

/// The argument after `--model`, or "" without one.
let private modelOf (arguments: string array) =
    arguments
    |> Array.pairwise
    |> Array.tryFind (fun (flag, _) -> flag = "--model")
    |> Option.map snd
    |> Option.defaultValue ""

/// The CLI's stream (-p --output-format stream-json --verbose): the session's start, the message giving the answer
/// (it names the model), then the result.
let private streamed (cwd: string) (model: string) =
    let s (value: string) = JsonSerializer.Serialize value

    String.concat
        ""
        [
            $"""{{"type":"system","subtype":"init","cwd":{s cwd},"tools":["StructuredOutput"],"model":{s model}}}"""
            "\n"
            $"""{{"type":"assistant","message":{{"model":{s model},"role":"assistant","content":[{{"type":"tool_use","""
            """"name":"StructuredOutput","input":{}}]},"parent_tool_use_id":null}"""
            "\n"
            """{"type":"result","subtype":"success","is_error":false,"result":"","total_cost_usd":0.0123,"""
            """"structured_output":{"verdict":"not_equivalent","confidence":0.9,"distinguishing_input":"x = 1","""
            $""""reason":"the fake says so"}},"modelUsage":{{{s model}:{{"inputTokens":900,"outputTokens":120,"""
            """"cacheReadInputTokens":0,"cacheCreationInputTokens":0,"costUSD":0.0123}}}"""
            "\n"
        ]

/// Leaves a process behind that holds standard output and error open for `wait` after the fake exits. Its input is
/// redirected only so that .NET hands it the fake's own output and error handles on Windows too.
let private linger (wait: TimeSpan) =
    let info =
        ProcessStartInfo(
            Environment.ProcessPath,
            [ lingerFlag; wait.TotalSeconds.ToString CultureInfo.InvariantCulture ],
            UseShellExecute = false,
            RedirectStandardInput = true
        )

    Process.Start info |> ignore

let private version (arguments: string array) =
    let _, folder = record "versions" arguments
    let file name = Path.Combine(here, name)
    use stdout = Console.OpenStandardOutput()

    if File.Exists(file "version") then
        emitBytes stdout (File.ReadAllBytes(file "version"))
    else
        emit stdout "2.1.319 (Claude Code)\n"

    File.WriteAllText(Path.Combine(folder, "ended"), now (), utf8)

    if File.Exists(file "version.exit") then
        int (text (File.ReadAllBytes(file "version.exit")))
    else
        0

let private call (arguments: string array) =
    let n, folder = record "calls" arguments

    (use stdin = Console.OpenStandardInput()
     use saved = File.Create(Path.Combine(folder, "stdin"))
     stdin.CopyTo saved)

    use stdout = Console.OpenStandardOutput()
    use stderr = Console.OpenStandardError()
    pick n "err" |> Option.iter (emitBytes stderr)
    pick n "sleep" |> Option.iter (seconds >> Thread.Sleep)
    pick n "linger" |> Option.iter (seconds >> linger)

    match pick n "out" with
    | Some bytes -> emitBytes stdout bytes
    | None -> emit stdout (streamed (Directory.GetCurrentDirectory()) (modelOf arguments))

    File.WriteAllText(Path.Combine(folder, "ended"), now (), utf8)
    pick n "exit" |> Option.map (text >> int) |> Option.defaultValue 0

[<EntryPoint>]
let main arguments =
    try
        match List.ofArray arguments with
        | [ flag; wait ] when flag = lingerFlag ->
            Thread.Sleep(TimeSpan.FromSeconds(Double.Parse(wait, CultureInfo.InvariantCulture)))
            0
        | "--version" :: _ -> version arguments
        | _ -> call arguments
    with e ->
        eprintfn $"fake claude: {e.Message}"
        2
