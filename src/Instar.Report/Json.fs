/// Writes a report as schema v2 JSON. Properties come in a fixed order and maps in key order, so the same report
/// always gives the same text.
module Instar.Report.Json

open System
open System.IO
open System.Text
open System.Text.Encodings.Web
open System.Text.Json
open Instar.Report.Model

let private milliseconds (t: TimeSpan) = int64 (Math.Round t.TotalMilliseconds)

let private position (w: Utf8JsonWriter) (name: string) (p: Position) =
    w.WriteStartObject name
    w.WriteNumber("line", p.Line)
    w.WriteNumber("column", p.Column)
    w.WriteEndObject()

let private mutant (w: Utf8JsonWriter) (m: MutantResult) =
    w.WriteStartObject()
    w.WriteString("id", m.Id)
    w.WriteString("mutatorName", m.MutatorName)
    m.Replacement |> Option.iter (fun r -> w.WriteString("replacement", r))
    w.WriteStartObject "location"
    position w "start" m.Location.Start
    position w "end" m.Location.End
    w.WriteEndObject()
    w.WriteString("status", MutantStatus.name m.Status)
    m.StatusReason |> Option.iter (fun r -> w.WriteString("statusReason", r))

    if m.Static then
        w.WriteBoolean("static", true)

    if not m.CoveredBy.IsEmpty then
        w.WriteStartArray "coveredBy"
        m.CoveredBy |> List.iter w.WriteStringValue
        w.WriteEndArray()

    m.Duration |> Option.iter (fun d -> w.WriteNumber("duration", milliseconds d))
    w.WriteEndObject()

let private write (w: Utf8JsonWriter) (report: Report) =
    w.WriteStartObject()
    w.WriteString("schemaVersion", SchemaVersion)
    w.WriteStartObject "thresholds"
    w.WriteNumber("high", report.Thresholds.High)
    w.WriteNumber("low", report.Thresholds.Low)
    w.WriteEndObject()
    report.ProjectRoot |> Option.iter (fun r -> w.WriteString("projectRoot", r))

    w.WriteStartObject "files"

    for KeyValue(path, file) in report.Files do
        w.WriteStartObject path
        w.WriteString("language", file.Language)
        w.WriteString("source", file.Source)
        w.WriteStartArray "mutants"
        file.Mutants |> List.iter (mutant w)
        w.WriteEndArray()
        w.WriteEndObject()

    w.WriteEndObject()

    if not report.TestFiles.IsEmpty then
        w.WriteStartObject "testFiles"

        for KeyValue(path, file) in report.TestFiles do
            w.WriteStartObject path
            w.WriteStartArray "tests"

            for t in file.Tests do
                w.WriteStartObject()
                w.WriteString("id", t.Id)
                w.WriteString("name", t.Name)
                w.WriteEndObject()

            w.WriteEndArray()
            w.WriteEndObject()

        w.WriteEndObject()

    report.Performance
    |> Option.iter (fun p ->
        w.WriteStartObject "performance"
        w.WriteNumber("setup", milliseconds p.Setup)
        w.WriteNumber("initialRun", milliseconds p.InitialRun)
        w.WriteNumber("mutation", milliseconds p.Mutation)
        w.WriteEndObject())

    report.Framework
    |> Option.iter (fun f ->
        w.WriteStartObject "framework"
        w.WriteString("name", f.Name)
        f.Version |> Option.iter (fun v -> w.WriteString("version", v))

        if not f.Dependencies.IsEmpty then
            w.WriteStartObject "dependencies"

            for KeyValue(name, version) in f.Dependencies do
                w.WriteString(name, version)

            w.WriteEndObject()

        w.WriteEndObject())

    report.System
    |> Option.iter (fun s ->
        w.WriteStartObject "system"
        w.WriteBoolean("ci", s.Ci)
        w.WriteStartObject "os"
        w.WriteString("description", s.OsDescription)
        w.WriteString("platform", s.Platform)
        w.WriteString("version", s.OsVersion)
        w.WriteEndObject()
        w.WriteStartObject "cpu"
        w.WriteNumber("logicalCores", s.LogicalCores)
        w.WriteEndObject()
        w.WriteStartObject "ram"
        w.WriteNumber("total", s.RamMegabytes)
        w.WriteEndObject()
        w.WriteEndObject())

    report.Config
    |> Option.iter (fun c ->
        w.WritePropertyName "config"
        c.WriteTo w)

    w.WriteEndObject()

let private render (options: JsonWriterOptions) (report: Report) =
    use stream = new MemoryStream()

    do
        use w = new Utf8JsonWriter(stream, options)
        write w report

    Encoding.UTF8.GetString(stream.ToArray())

/// The report file: indented, with only the characters JSON requires escaped, so sources stay readable.
let text (report: Report) =
    render
        (JsonWriterOptions(Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, NewLine = "\n"))
        report

/// For a `<script>` element: compact, with `<`, `>`, `&`, quotes and non-ASCII characters escaped, so no source text
/// can close the element or start an HTML comment in it.
let script (report: Report) =
    render (JsonWriterOptions(Encoder = JavaScriptEncoder.Default)) report
