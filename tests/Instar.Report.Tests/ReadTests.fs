module Instar.Report.Tests.ReadTests

open System
open System.IO
open System.Text.Json.Nodes
open Xunit
open Instar.Report
open Instar.Report.Model
open Instar.Report.Read

/// A fixture's path under the test's output folder (tests/Instar.Report.Tests/fixtures, README there).
let fixture (parts: string list) =
    Path.Combine(Array.ofList (AppContext.BaseDirectory :: "fixtures" :: parts))

let stryker520 =
    Directory.GetFiles(fixture [ "stryker"; "5.2.0" ], "*.json")
    |> Array.sort
    |> List.ofArray

let stryker490 =
    fixture [ "stryker"; "4.9.0"; "EdgeCases.Tests.MSTest--EdgeCases.Core.json" ]

let schema1 = fixture [ "schema1"; "stryker-3.json" ]

let ok (r: Result<'a, ReadError>) =
    match r with
    | Ok v -> v
    | Error e -> failwith (ReadError.message e)

let error (r: Result<'a, ReadError>) =
    match r with
    | Ok _ -> failwith "expected the report to be refused"
    | Error e -> e

/// A fixture's JSON, changed by `change`, read under `name`.
let changed (path: string) (name: string) (change: JsonNode -> unit) =
    let node = JsonNode.Parse(File.ReadAllText path)
    change node
    parse name (node.ToJsonString())

/// A file's mutants in a report's JSON.
let mutantsOf (n: JsonNode) (file: string) =
    n.["files"].[file].["mutants"].AsArray()

let allMutants (r: InputReport) =
    r.Files |> Map.toList |> List.collect (fun (_, f) -> f.Mutants)

[<Fact>]
let ``the seven 5.2.0 reports read: schema 2, 258 or fewer mutants each, test files with sources and locations`` () =
    let reports = stryker520 |> List.map (readFile >> ok)
    Assert.Equal(7, reports.Length)

    for r in reports do
        Assert.Equal("2", r.SchemaVersion)
        // The fixtures script rewrote the machine's root to /work/instar.
        Assert.StartsWith("/work/instar/bench/EdgeCasesCSharp", r.ProjectRoot.Value)

        for KeyValue(path, f) in r.Files do
            Assert.StartsWith("/work/instar/bench/EdgeCasesCSharp/src/", path)
            Assert.Equal("cs", f.Language)
            Assert.NotEmpty f.Source

    let core =
        reports
        |> List.find (fun r -> r.Path.EndsWith "EdgeCases.Tests.NUnit--EdgeCases.Core.json")

    Assert.Equal(258, (allMutants core).Length)

    for KeyValue(_, tf) in core.TestFiles do
        Assert.True tf.Source.IsSome
        Assert.All(tf.Tests, fun t -> Assert.True t.Start.IsSome)

    // A survivor: covered, nothing killed it.
    let survivor = allMutants core |> List.find (fun m -> m.Status = Survived)
    Assert.True(survivor.CoveredBy |> Option.exists (List.isEmpty >> not))
    Assert.Equal(Some [], survivor.KilledBy)

[<Fact>]
let ``the oldest release's report (4.9.0) reads like 5.2.0's`` () =
    let old = ok (readFile stryker490)
    Assert.Equal("2", old.SchemaVersion)
    Assert.Equal(258, (allMutants old).Length)
    Assert.Equal(5, old.TestFiles.Count)

    let current =
        stryker520
        |> List.find (fun p -> p.EndsWith "EdgeCases.Tests.MSTest--EdgeCases.Core.json")
        |> readFile
        |> ok

    let statuses (r: InputReport) =
        allMutants r |> List.countBy (fun m -> m.Status) |> List.sort

    Assert.Equal<(MutantStatus * int) list>(statuses current, statuses old)

[<Fact>]
let ``a schema 1 report reads, with every field Stryker.NET 3 wrote`` () =
    let r = ok (readFile schema1)
    Assert.Equal("1", r.SchemaVersion)
    Assert.Equal(Some "/work/calc/src/Calc", r.ProjectRoot)
    Assert.True r.TestFiles.IsEmpty

    let f = r.Files["/work/calc/src/Calc/Ops.cs"]
    Assert.Equal("cs", f.Language)

    Assert.Equal<MutantStatus list>(
        [ Killed; Survived; Timeout; NoCoverage; Ignored ],
        f.Mutants |> List.map (fun m -> m.Status)
    )

    let killed = f.Mutants.Head
    Assert.Equal("Arithmetic mutation", killed.MutatorName)
    Assert.Equal(Some "Arithmetic mutation", killed.Description)
    Assert.Equal(Some "a - b", killed.Replacement)

    Assert.Equal(
        {
            Start = { Line = 5; Column = 44 }
            End = { Line = 5; Column = 49 }
        },
        killed.Location
    )

    Assert.Equal(Some [ "t1" ], killed.CoveredBy)
    Assert.Equal(Some [ "t1" ], killed.KilledBy)
    Assert.Equal(Some false, killed.Static)
    let line5 = (f.Source.Split '\n')[4]
    Assert.Equal("a + b", line5.Substring(43, 5))

    let noCoverage = f.Mutants[3]
    Assert.Equal(None, noCoverage.CoveredBy)
    Assert.Equal(None, noCoverage.KilledBy)
    Assert.Equal(None, noCoverage.StatusReason)

[<Theory>]
[<InlineData("1")>]
[<InlineData("1.3")>]
[<InlineData("2")>]
[<InlineData("2.1")>]
let ``schema versions 1 and 2 are read, "1.3" included`` (version: string) =
    let r =
        ok (changed schema1 "r.json" (fun n -> n["schemaVersion"] <- JsonValue.Create version))

    Assert.Equal(version, r.SchemaVersion)

[<Theory>]
[<InlineData("3")>]
[<InlineData("0.1")>]
[<InlineData("1.x")>]
[<InlineData("")>]
let ``other schema versions are refused, naming the report`` (version: string) =
    let e =
        error (changed schema1 "other.json" (fun n -> n["schemaVersion"] <- JsonValue.Create version))

    Assert.Equal(UnknownSchema("other.json", Some version), e)
    Assert.StartsWith("other.json: schema version", ReadError.message e)

[<Fact>]
let ``a report without a schema version is refused`` () =
    let e =
        error (changed schema1 "none.json" (fun n -> n.AsObject().Remove "schemaVersion" |> ignore))

    Assert.Equal(UnknownSchema("none.json", None), e)

[<Fact>]
let ``optional fields may be absent, and unknown fields are ignored`` () =
    let r =
        ok (
            changed schema1 "minimal.json" (fun n ->
                n.AsObject().Remove "projectRoot" |> ignore
                n["somethingNew"] <- JsonValue.Create 42
                let m = (mutantsOf n "/work/calc/src/Calc/Ops.cs").[0].AsObject()

                for p in
                    [
                        "replacement"
                        "description"
                        "statusReason"
                        "static"
                        "coveredBy"
                        "killedBy"
                        "testsCompleted"
                        "duration"
                    ] do
                    m.Remove p |> ignore

                m["aFieldFromANewerRelease"] <- JsonArray(JsonValue.Create 1))
        )

    Assert.Equal(None, r.ProjectRoot)
    let m = r.Files["/work/calc/src/Calc/Ops.cs"].Mutants.Head
    Assert.Equal(None, m.Replacement)
    Assert.Equal(None, m.CoveredBy)
    Assert.Equal(None, m.Static)
    Assert.Equal(Killed, m.Status)

[<Fact>]
let ``an unknown status or a missing required field is refused, naming the report and the mutant`` () =
    let status =
        error (
            changed schema1 "status.json" (fun n ->
                (mutantsOf n "/work/calc/src/Calc/Ops.cs").[1].["status"] <- JsonValue.Create "Exploded")
        )

    Assert.Equal(
        Invalid("status.json", "file /work/calc/src/Calc/Ops.cs, mutant 1 has the unknown status \"Exploded\""),
        status
    )

    let location =
        error (
            changed schema1 "location.json" (fun n ->
                (mutantsOf n "/work/calc/src/Calc/Ops.cs").[2].AsObject().Remove("location")
                |> ignore)
        )

    Assert.Equal(Invalid("location.json", "file /work/calc/src/Calc/Ops.cs, mutant 2 has no location"), location)

[<Theory>]
[<InlineData("""{"schemaVersion":"2","files":{"a.cs":{"language":"cs","source":"","mutants":[1]}}}""")>]
[<InlineData("""{"schemaVersion":"2","files":{"a.cs":{"language":"cs","source":"","mutants":{}}}}""")>]
[<InlineData("""{"schemaVersion":"2","files":{"a.cs":{"language":"cs","source":"","mutants":[{"id":"1","mutatorName":"m","status":"Killed","location":"x"}]}}}""")>]
[<InlineData("""{"schemaVersion":"2","files":{"a.cs":{"language":"cs","source":"","mutants":[{"id":"1","mutatorName":"m","status":"Killed","location":{"start":{"line":1.5,"column":1},"end":{"line":1,"column":2}}}]}}}""")>]
[<InlineData("""{"schemaVersion":"2","files":{"a.cs":"text"}}""")>]
[<InlineData("""{"schemaVersion":"2","files":[]}""")>]
[<InlineData("""{"schemaVersion":"2","files":{},"testFiles":{"t.cs":{"tests":{}}}}""")>]
[<InlineData("""{"schemaVersion":"2","files":{},"testFiles":{"t.cs":{"tests":[7]}}}""")>]
let ``a report of the wrong shape is refused as invalid, not a crash`` (json: string) =
    Assert.True(
        match error (parse "shape.json" json) with
        | Invalid("shape.json", _) -> true
        | _ -> false
    )

[<Fact>]
let ``what isn't a JSON report is refused`` () =
    Assert.True(
        match error (parse "broken.json" "{ not json") with
        | CannotRead("broken.json", reason) -> reason.StartsWith "invalid JSON"
        | _ -> false
    )

    Assert.Equal(CannotRead("list.json", "the JSON isn't an object"), error (parse "list.json" "[]"))

    Assert.True(
        match error (readFile (fixture [ "no-such-report.json" ])) with
        | CannotRead _ -> true
        | _ -> false
    )

[<Fact>]
let ``Instar's own report reads back: its paths relative, its binding kept`` () =
    let r = ok (parse "instar.json" (Json.text Sample.full))
    Assert.Equal("2", r.SchemaVersion)
    Assert.Equal(Some "/work/repo", r.ProjectRoot)
    let f = r.Files["src/Lib/Lib.fs"]
    Assert.Equal(Sample.source, f.Source)
    Assert.Equal("fsharp", f.Language)
    Assert.Equal(Sample.full.Files["src/Lib/Lib.fs"].Mutants.Length, f.Mutants.Length)

    let first = f.Mutants.Head
    Assert.Equal(Some "add", first.Binding)
    Assert.Equal(Some [ "1"; "2" ], first.CoveredBy)
    Assert.Equal(Some "3 tests, 1 failed", first.StatusReason)

    Assert.Equal<MutantStatus list>(
        Sample.full.Files["src/Lib/Lib.fs"].Mutants |> List.map (fun m -> m.Status),
        f.Mutants |> List.map (fun m -> m.Status)
    )

    // Instar groups tests by test project, with names only.
    Assert.All(r.TestFiles.Values, fun tf -> Assert.Equal(None, tf.Source))
