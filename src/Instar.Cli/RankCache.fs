/// The ranking's cache (M4 decision D6): verdicts kept in `<output>/cache/rank.jsonl`, one JSON object a line, each
/// keyed by a SHA-256 of exactly what was asked (the system prompt, the prompt and the schema) and of what was asked:
/// the provider, its command as configured, the model and the effort, with the two prompts' versions. A cached verdict
/// is the answer to the same question, so it can't go stale: any change to the survivor's file, the tests excerpted or
/// the prompt's layout asks again. Only verdicts are kept, never a call that failed or whose answer was refused.
///
/// Lines are only ever appended, each in one write under an exclusive lock on the file, so two Instar processes can
/// share it; the last line for a key wins. A line that can't be read (cut short, edited, of another format) is passed
/// over, so its survivor is asked again, and the file isn't rewritten. Deleting the file clears the cache.
module Instar.Cli.RankCache

open System
open System.Diagnostics
open System.Globalization
open System.IO
open System.Security.Cryptography
open System.Text
open System.Text.Json
open System.Threading
open Instar.Ai
open Instar.Ai.Provider

/// The lines' format: a line of another is passed over.
let formatVersion = 1

/// The cache's file in Instar's output folder.
let file (output: string) =
    Path.Combine(output, "cache", "rank.jsonl")

/// How long a write waits for another process's lock on the file before the verdict isn't kept.
let lockWait = TimeSpan.FromSeconds 5.0

/// The key's parts besides the system prompt and the prompt.
type Context =
    {
        /// The provider's name: "claude".
        Provider: string
        /// The command as configured (`ai.command`): a name, or a path relative to the repository's root when under
        /// it. Not the full path found on PATH, which consent is keyed by: the cache records which question was asked
        /// of which model, and a full path would make a cache restored on another machine miss.
        Command: string
        Model: string
        Effort: string
        /// The answer's schema, sent with each call.
        Schema: string
        SystemPromptVersion: int
        PromptVersion: int
    }

/// When a cached verdict was kept, and from which CLI.
type Kept =
    {
        /// UTC.
        On: DateTime
        /// The CLI's report of its version, for the call that gave the verdict.
        CliVersion: string
    }

/// A verdict the cache has: the answer as it was given, cost and all.
type Cached = { Answer: Answer; Kept: Kept }

type Cache =
    {
        /// The file, as a full path.
        File: string
        /// Whether it is read: `--no-cache` asks again regardless.
        Read: bool
        /// The verdict kept for a system prompt and prompt, if any.
        Find: string -> string -> Cached option
        /// Keeps a verdict, from the CLI version given, for a system prompt and prompt. Error: why it couldn't be.
        Keep: string -> string -> string -> Answer -> Result<unit, string>
        /// What reading the file found wrong, for the summary: lines passed over, or the file unreadable.
        Problems: string list
    }

/// No cache: nothing found, nothing kept.
let none =
    {
        File = ""
        Read = false
        Find = fun _ _ -> None
        Keep = fun _ _ _ _ -> Ok()
        Problems = []
    }

/// The key: a SHA-256 of every part, in a fixed order, as a JSON array (so no two questions share a text), in hex.
let key (context: Context) (systemPrompt: string) (prompt: string) =
    let parts =
        [|
            "instar-rank-cache"
            string formatVersion
            context.Provider
            context.Command
            context.Model
            context.Effort
            string context.SystemPromptVersion
            string context.PromptVersion
            systemPrompt
            context.Schema
            prompt
        |]

    SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes parts)
    |> Convert.ToHexStringLower

let private utf8 = UTF8Encoding(false)

let private invariant = CultureInfo.InvariantCulture

// ---------------------------------------------------------------- a line

/// One kept verdict as its line, without the line's end. The writer escapes control characters, so it is one line.
let line (key: string) (context: Context) (kept: Kept) (a: Answer) =
    use stream = new MemoryStream()

    (use w = new Utf8JsonWriter(stream)
     w.WriteStartObject()
     w.WriteNumber("version", formatVersion)
     w.WriteString("key", key)
     w.WriteString("kept", kept.On.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", invariant))
     w.WriteString("cliVersion", kept.CliVersion)
     // For whoever reads the file: the key holds them already.
     w.WriteString("model", context.Model)
     w.WriteString("effort", context.Effort)
     w.WriteString("answeredBy", a.AnsweredBy)
     // In the schema's own names, so it is read back as any answer is.
     w.WriteStartObject "answer"
     w.WriteString("verdict", Verdict.name a.Judgement.Verdict)
     w.WriteNumber("confidence", a.Judgement.Confidence)
     w.WriteString("distinguishing_input", a.Judgement.DistinguishingInput)
     w.WriteString("reason", a.Judgement.Reason)
     w.WriteEndObject()
     w.WriteNumber("costUsd", a.CostUsd)
     w.WriteNumber("attempts", a.Attempts)
     w.WriteNumber("durationMs", int64 (Math.Round a.Duration.TotalMilliseconds))
     w.WriteStartArray "models"

     for m in a.Models do
         w.WriteStartObject()
         w.WriteString("model", m.Model)
         w.WriteNumber("inputTokens", m.InputTokens)
         w.WriteNumber("outputTokens", m.OutputTokens)
         w.WriteNumber("cacheReadInputTokens", m.CacheReadInputTokens)
         w.WriteNumber("cacheCreationInputTokens", m.CacheCreationInputTokens)
         w.WriteNumber("costUsd", m.CostUsd)
         w.WriteEndObject()

     w.WriteEndArray()
     w.WriteEndObject())

    utf8.GetString(stream.ToArray())

/// A line read back: its key and verdict, or None for a line that isn't one of this format's, whole.
let parseLine (text: string) : (string * Cached) option =
    try
        use doc = JsonDocument.Parse text
        let e = doc.RootElement
        // A string, never a JSON null.
        let str (o: JsonElement) (name: string) =
            match o.GetProperty name with
            | v when v.ValueKind = JsonValueKind.String -> v.GetString()
            | _ -> raise (InvalidOperationException $"{name} isn't a string")

        let text = str e

        let key = text "key"

        let isHex (c: char) =
            Char.IsAsciiDigit c || (c >= 'a' && c <= 'f')

        let kept =
            DateTime.ParseExact(
                text "kept",
                "yyyy-MM-ddTHH:mm:ssZ",
                invariant,
                DateTimeStyles.AdjustToUniversal ||| DateTimeStyles.AssumeUniversal
            )

        let models =
            [
                for m in e.GetProperty("models").EnumerateArray() ->
                    {
                        Model = str m "model"
                        InputTokens = m.GetProperty("inputTokens").GetInt64()
                        OutputTokens = m.GetProperty("outputTokens").GetInt64()
                        CacheReadInputTokens = m.GetProperty("cacheReadInputTokens").GetInt64()
                        CacheCreationInputTokens = m.GetProperty("cacheCreationInputTokens").GetInt64()
                        CostUsd = m.GetProperty("costUsd").GetDecimal()
                    }
            ]

        match e.GetProperty("version").GetInt32(), Verdict.parse (e.GetProperty "answer") with
        | v, Ok judgement when v = formatVersion && key.Length = 64 && Seq.forall isHex key ->
            Some(
                key,
                {
                    Answer =
                        {
                            Judgement = judgement
                            AnsweredBy = text "answeredBy"
                            Models = models
                            CostUsd = e.GetProperty("costUsd").GetDecimal()
                            Attempts = e.GetProperty("attempts").GetInt32()
                            Duration = TimeSpan.FromMilliseconds(float (e.GetProperty("durationMs").GetInt64()))
                        }
                    Kept =
                        {
                            On = kept
                            CliVersion = text "cliVersion"
                        }
                }
            )
        | _ -> None
    with
    | :? JsonException
    | :? InvalidOperationException
    | :? Collections.Generic.KeyNotFoundException
    | :? FormatException -> None

// ---------------------------------------------------------------- the file

/// Tries `f` until it doesn't throw IOException (another process holds the file) or `lockWait` passes.
let private waitingForLock (f: unit -> 'a) : Result<'a, string> =
    let clock = Stopwatch.StartNew()

    let rec attempt () =
        try
            Ok(f ())
        with
        | :? UnauthorizedAccessException as e -> Error e.Message
        | :? IOException as e when clock.Elapsed >= lockWait -> Error e.Message
        | :? IOException ->
            Thread.Sleep 50
            attempt ()

    attempt ()

/// The file's verdicts by key, the last line for a key winning, and the count of lines passed over; Error when the
/// file can't be read at all. No file: no verdicts.
let private readFile (path: string) : Result<Map<string, Cached> * int, string> =
    if not (File.Exists path) then
        Ok(Map.empty, 0)
    else
        waitingForLock (fun () ->
            use stream =
                new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)

            use reader = new StreamReader(stream, utf8)
            reader.ReadToEnd())
        |> Result.map (fun text ->
            text.Split '\n'
            |> Array.map (fun l -> l.TrimEnd '\r')
            |> Array.filter (fun l -> l.Trim() <> "")
            |> Array.fold
                (fun (found: Map<string, Cached>, passedOver) l ->
                    match parseLine l with
                    | Some(k, c) -> found.Add(k, c), passedOver
                    | None -> found, passedOver + 1)
                (Map.empty, 0))

/// Appends one line, in one write, holding the file exclusively (another Instar process waits). A file that doesn't
/// end with a line's end (a write cut short) gets one first, so the cut line can't swallow this one.
let private append (path: string) (text: string) : Result<unit, string> =
    try
        Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore

        waitingForLock (fun () ->
            use stream =
                new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)

            let ended =
                stream.Length = 0L
                || (stream.Seek(-1L, SeekOrigin.End) |> ignore
                    stream.ReadByte() = int '\n')

            let bytes = utf8.GetBytes((if ended then "" else "\n") + text + "\n")
            stream.Seek(0L, SeekOrigin.End) |> ignore
            stream.Write(bytes, 0, bytes.Length)
            stream.Flush())
    with
    | :? IOException
    | :? UnauthorizedAccessException as e -> Error e.Message

/// The cache in Instar's output folder for the context given. `read` false (`--no-cache`): nothing is found, and the
/// answers given are kept in place of those before. The file is read once, here; nothing is written until a verdict is
/// kept, so a dry run leaves no file.
let at (output: string) (context: Context) (read: bool) (now: unit -> DateTime) : Cache =
    let path = Path.GetFullPath(file output)

    let found, problems =
        if not read then
            Map.empty, []
        else
            match readFile path with
            | Ok(found, 0) -> found, []
            | Ok(found, 1) -> found, [ "1 line couldn't be read and was passed over: its survivor is asked again" ]
            | Ok(found, n) ->
                found,
                [
                    $"{n} lines couldn't be read and were passed over: their survivors are asked again"
                ]
            | Error e -> Map.empty, [ $"it couldn't be read ({e}): every survivor is asked" ]

    let writing = obj ()

    {
        File = path
        Read = read
        Find = fun systemPrompt prompt -> found.TryFind(key context systemPrompt prompt)
        Keep =
            fun cliVersion systemPrompt prompt answer ->
                let kept =
                    {
                        On = now().ToUniversalTime()
                        CliVersion = cliVersion
                    }

                let text = line (key context systemPrompt prompt) context kept answer
                // One process's calls are kept one at a time too.
                lock writing (fun () -> append path text)
                |> Result.mapError (fun e -> $"a verdict couldn't be kept in {path}: {e}")
        Problems = problems
    }
