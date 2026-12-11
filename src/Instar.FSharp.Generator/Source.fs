/// A source file's text, with conversions between the compiler's ranges and character offsets.
module Instar.FSharp.Generator.Source

open FSharp.Compiler.Text

/// A source file: its full path, its text, and the offset where each line starts.
type SourceFile =
    {
        Path: string
        Text: string
        LineStarts: int[]
    }

/// Reads the line starts of `text`. Lines end at `\n`, so `\r\n` keeps its `\r` at the end of the line, as the
/// compiler's columns expect.
let ofText (path: string) (text: string) =
    let starts = ResizeArray [ 0 ]

    text
    |> String.iteri (fun i c ->
        if c = '\n' then
            starts.Add(i + 1))

    {
        Path = path
        Text = text
        LineStarts = starts.ToArray()
    }

/// The character offset of a 1-based line and a 0-based column.
let offset (file: SourceFile) (line: int) (column: int) = file.LineStarts[line - 1] + column

/// The start and end offsets of a range.
let span (file: SourceFile) (r: range) =
    offset file r.StartLine r.StartColumn, offset file r.EndLine r.EndColumn

/// The text a range covers.
let slice (file: SourceFile) (r: range) =
    let s, e = span file r
    file.Text.Substring(s, e - s)
