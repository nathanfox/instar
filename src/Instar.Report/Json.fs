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

    if not m.KilledBy.IsEmpty then
        w.WriteStartArray "killedBy"
        m.KilledBy |> List.iter w.WriteStringValue
        w.WriteEndArray()

    m.Duration |> Option.iter (fun d -> w.WriteNumber("duration", milliseconds d))
    m.TestsCompleted |> Option.iter (fun n -> w.WriteNumber("testsCompleted", n))

    // Instar's own data, which the schema allows beside its own properties (M2's cost profile). Times in ms.
    if not m.Costs.IsEmpty then
        w.WriteStartObject "instar"

        if m.Binding <> "" then
            w.WriteString("binding", m.Binding)

        w.WriteStartArray "costs"

        for c in m.Costs do
            w.WriteStartObject()
            w.WriteString("testProject", c.TestProject)
            c.Class |> Option.iter (fun k -> w.WriteString("class", CostClass.name k))

            c.Run
            |> Option.iter (fun r ->
                w.WriteStartObject "run"
                w.WriteString("mode", r.Mode)
                w.WriteString("status", MutantStatus.name r.Status)
                r.Tests |> Option.iter (fun n -> w.WriteNumber("tests", n))
                r.Selected |> Option.iter (fun n -> w.WriteNumber("selected", n))
                r.Expected |> Option.iter (fun t -> w.WriteNumber("expected", milliseconds t))
                r.Limit |> Option.iter (fun t -> w.WriteNumber("limit", milliseconds t))

                r.StallLimit
                |> Option.iter (fun t -> w.WriteNumber("stallLimit", milliseconds t))

                r.Silence |> Option.iter (fun t -> w.WriteNumber("silence", milliseconds t))
                r.StalledAt |> Option.iter (fun t -> w.WriteNumber("stalledAt", milliseconds t))
                w.WriteNumber("duration", milliseconds r.Duration)
                r.Check |> Option.iter (fun t -> w.WriteNumber("check", milliseconds t))
                w.WriteNumber("elapsed", milliseconds r.Elapsed)
                w.WriteEndObject())

            w.WriteEndObject()

        w.WriteEndArray()
        w.WriteEndObject()

    w.WriteEndObject()

let private testProject (w: Utf8JsonWriter) (t: TestProjectCost) =
    w.WriteStartObject()
    w.WriteString("name", t.Name)
    w.WriteNumber("tests", t.Tests)
    w.WriteNumber("coverageRun", milliseconds t.CoverageRun)
    w.WriteNumber("warmStart", milliseconds t.WarmStart)
    w.WriteNumber("warmBaseline", milliseconds t.WarmBaseline)
    w.WriteNumber("testMap", milliseconds t.TestMap)
    w.WriteNumber("freshMap", milliseconds t.FreshMap)
    w.WriteNumber("freshUnits", t.FreshUnits)
    w.WriteNumber("peakMemory", t.PeakMemory)
    w.WriteNumber("restarts", t.Restarts)
    w.WriteNumber("mutants", milliseconds t.Mutants)
    t.Incomplete |> Option.iter (fun why -> w.WriteString("incomplete", why))
    w.WriteEndObject()

/// How many hotspots a report lists.
let private hotspotsWritten = 20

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

    let partial = isPartial report
    let hotspots = Hotspots.ofReport hotspotsWritten report

    if partial || report.Build.IsSome || not report.TestProjects.IsEmpty then
        w.WriteStartObject "instar"

        // Only when so: some mutants are Pending, and the score is the others'.
        if partial then
            w.WriteBoolean("partial", true)

        report.Build
        |> Option.iter (fun b ->
            w.WriteStartObject "build"
            w.WriteString("configuration", b.Configuration)
            w.WriteString("sdk", b.Sdk)
            w.WriteEndObject())

        report.Estimate
        |> Option.iter (fun e ->
            w.WriteStartObject "estimate"
            w.WriteNumber("after", milliseconds e.After)
            w.WriteNumber("point", milliseconds e.Point)
            w.WriteNumber("low", milliseconds e.Low)
            w.WriteNumber("high", milliseconds e.High)
            w.WriteEndObject())

        // The bindings whose mutants took the most time.
        if not hotspots.IsEmpty then
            w.WriteStartArray "hotspots"

            for h in hotspots do
                w.WriteStartObject()
                w.WriteString("file", h.File)
                w.WriteString("binding", h.Binding)
                w.WriteNumber("mutants", h.Mutants)
                w.WriteNumber("elapsed", milliseconds (TimeSpan.FromSeconds h.Cost))
                w.WriteEndObject()

            w.WriteEndArray()

        if not report.TestProjects.IsEmpty then
            w.WriteStartArray "testProjects"
            report.TestProjects |> List.iter (testProject w)
            w.WriteEndArray()

        w.WriteEndObject()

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
