/// JSON parsing that keeps each value's position, so that configuration errors can name the line and column.
module Instar.Config.Json

open System
open System.Text
open System.Text.Json

/// A 1-based line and column (columns count characters).
type Position = { Line: int; Column: int }

type JsonValue =
    | JObject of members: (string * Position * JsonValue) list * at: Position
    | JArray of items: JsonValue list * at: Position
    | JString of value: string * at: Position
    | JNumber of value: float * at: Position
    | JBool of value: bool * at: Position
    | JNull of at: Position

let position =
    function
    | JObject(_, p)
    | JArray(_, p)
    | JString(_, p)
    | JNumber(_, p)
    | JBool(_, p)
    | JNull p -> p

/// A value's kind, as error messages say it.
let kind =
    function
    | JObject _ -> "an object"
    | JArray _ -> "an array"
    | JString _ -> "a string"
    | JNumber _ -> "a number"
    | JBool _ -> "true or false"
    | JNull _ -> "null"

/// A key that appears a second time in the same object.
type Duplicate = { Key: string; At: Position }

// Utf8JsonReader is a ref struct, so the reader goes by reference and the recursion lives outside any closure.
let rec private readValue
    (reader: byref<Utf8JsonReader>)
    (at: int64 -> Position)
    (duplicates: ResizeArray<Duplicate>)
    : JsonValue =
    let start = at reader.TokenStartIndex

    match reader.TokenType with
    | JsonTokenType.StartObject ->
        let members = ResizeArray()
        let mutable finished = false

        while not finished do
            reader.Read() |> ignore

            if reader.TokenType = JsonTokenType.EndObject then
                finished <- true
            else
                let key = reader.GetString()
                let keyAt = at reader.TokenStartIndex

                // Recorded, not thrown, so the caller can report it with every other problem.
                if members |> Seq.exists (fun (k, _, _) -> k = key) then
                    duplicates.Add { Key = key; At = keyAt }

                reader.Read() |> ignore
                members.Add((key, keyAt, readValue &reader at duplicates))

        JObject(List.ofSeq members, start)
    | JsonTokenType.StartArray ->
        let items = ResizeArray()
        let mutable finished = false

        while not finished do
            reader.Read() |> ignore

            if reader.TokenType = JsonTokenType.EndArray then
                finished <- true
            else
                items.Add(readValue &reader at duplicates)

        JArray(List.ofSeq items, start)
    | JsonTokenType.String -> JString(reader.GetString(), start)
    | JsonTokenType.Number -> JNumber(reader.GetDouble(), start)
    | JsonTokenType.True -> JBool(true, start)
    | JsonTokenType.False -> JBool(false, start)
    | _ -> JNull start

/// Parses one JSON value, with any duplicate keys found. Comments and trailing commas are allowed, as editors often
/// leave them. A failure carries a message and the position where parsing stopped.
let parse (text: string) : Result<JsonValue * Duplicate list, string * Position> =
    let bytes = Encoding.UTF8.GetBytes text

    // The byte offset of each line's start, to turn a token's byte offset into a line and a character column.
    let lineStarts =
        [|
            yield 0
            for i in 0 .. bytes.Length - 1 do
                if bytes[i] = byte '\n' then
                    yield i + 1
        |]

    // A 0-based line and a byte offset within it, as a position whose column counts characters.
    let onLine (line: int) (byteInLine: int) =
        let line = min line (lineStarts.Length - 1)
        let byteInLine = max 0 (min byteInLine (bytes.Length - lineStarts[line]))

        {
            Line = line + 1
            Column = Encoding.UTF8.GetCharCount(bytes, lineStarts[line], byteInLine) + 1
        }

    let at (offset: int64) =
        let offset = int offset

        let line =
            match Array.BinarySearch(lineStarts, offset) with
            | i when i >= 0 -> i
            | i -> ~~~i - 1

        onLine line (offset - lineStarts[line])

    let options =
        JsonReaderOptions(CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true)

    let mutable reader = Utf8JsonReader(ReadOnlySpan bytes, options)

    try
        // The reader throws on input with no tokens rather than reporting it, so check first.
        if String.IsNullOrWhiteSpace text then
            Error("the file is empty", { Line = 1; Column = 1 })
        elif not (reader.Read()) then
            Error("the file has no JSON value", { Line = 1; Column = 1 })
        else
            let duplicates = ResizeArray()
            let value = readValue &reader at duplicates

            if reader.Read() then
                Error("unexpected text after the configuration object", at reader.TokenStartIndex)
            else
                Ok(value, List.ofSeq duplicates)
    with :? JsonException as e ->
        // The reader appends its own "LineNumber: ... | BytePositionInLine: ..." to the message; ours says it better.
        let message =
            match e.Message.IndexOf " LineNumber:" with
            | -1 -> e.Message
            | i -> e.Message.Substring(0, i)

        // The reader counts bytes within the line; our columns count characters.
        let line = int (e.LineNumber.GetValueOrDefault 0L)
        let byteInLine = int (e.BytePositionInLine.GetValueOrDefault 0L)
        Error($"invalid JSON: {message}", onLine line byteInLine)
