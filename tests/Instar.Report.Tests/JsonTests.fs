module Instar.Report.Tests.JsonTests

open System.Text.Json
open Xunit
open Instar.Report
open Instar.Report.Model
open Instar.Report.Tests.Sample

let private parse (text: string) = JsonDocument.Parse(text).RootElement

let private str (e: JsonElement) (name: string) = e.GetProperty(name).GetString()

[<Fact>]
let ``the report carries the schema version, thresholds, root and files`` () =
    let root = parse (Json.text full)
    Assert.Equal("2", str root "schemaVersion")
    Assert.Equal(80, root.GetProperty("thresholds").GetProperty("high").GetInt32())
    Assert.Equal(60, root.GetProperty("thresholds").GetProperty("low").GetInt32())
    Assert.False(root.GetProperty("thresholds").TryGetProperty("break") |> fst)
    Assert.Equal("/work/repo", str root "projectRoot")

    let file = root.GetProperty("files").GetProperty("src/Lib/Lib.fs")
    Assert.Equal("fsharp", str file "language")
    Assert.Equal(source, str file "source")
    Assert.Equal(8, file.GetProperty("mutants").GetArrayLength())

[<Fact>]
let ``a mutant's fields, and optional ones left out when empty`` () =
    let mutants =
        (parse (Json.text full)).GetProperty("files").GetProperty("src/Lib/Lib.fs").GetProperty("mutants")

    let first = mutants[0]
    Assert.Equal("1", str first "id")
    Assert.Equal("Arithmetic", str first "mutatorName")
    Assert.Equal("-", str first "replacement")
    Assert.Equal("Killed", str first "status")
    Assert.Equal("3 tests, 1 failed", str first "statusReason")
    Assert.Equal(12L, first.GetProperty("duration").GetInt64())

    Assert.Equal<string list>(
        [ "1"; "2" ],
        [ for t in first.GetProperty("coveredBy").EnumerateArray() -> t.GetString() ]
    )

    Assert.Equal<string list>([ "2" ], [ for t in first.GetProperty("killedBy").EnumerateArray() -> t.GetString() ])

    let start = first.GetProperty("location").GetProperty("start")
    let finish = first.GetProperty("location").GetProperty("end")
    Assert.Equal((2, 17), (start.GetProperty("line").GetInt32(), start.GetProperty("column").GetInt32()))
    Assert.Equal((2, 18), (finish.GetProperty("line").GetInt32(), finish.GetProperty("column").GetInt32()))
    Assert.False(first.TryGetProperty("static") |> fst)

    Assert.True(mutants[1].GetProperty("static").GetBoolean())

    let third = mutants[2]

    for name in
        [
            "statusReason"
            "coveredBy"
            "killedBy"
            "duration"
            "static"
            "testsCompleted"
            "instar"
        ] do
        Assert.False(third.TryGetProperty(name) |> fst, name)

    Assert.False(mutants[3].TryGetProperty("replacement") |> fst)

    Assert.Equal<string list>(
        [
            "Killed"
            "Survived"
            "NoCoverage"
            "CompileError"
            "RuntimeError"
            "Timeout"
            "Ignored"
            "Pending"
        ],
        [ for m in mutants.EnumerateArray() -> str m "status" ]
    )

[<Fact>]
let ``tests, performance, framework, system and config`` () =
    let root = parse (Json.text full)

    let tests =
        root.GetProperty("testFiles").GetProperty("tests/Lib.Tests").GetProperty("tests")

    Assert.Equal("adds </script>", str tests[0] "name")
    Assert.Equal("2", str tests[1] "id")
    Assert.Equal(3000L, root.GetProperty("performance").GetProperty("mutation").GetInt64())
    Assert.Equal("Instar", str (root.GetProperty "framework") "name")
    Assert.Equal("3.9.0", str (root.GetProperty("framework").GetProperty "dependencies") "mutation-testing-elements")
    Assert.Equal("darwin", str (root.GetProperty("system").GetProperty "os") "platform")
    Assert.Equal(8, root.GetProperty("system").GetProperty("cpu").GetProperty("logicalCores").GetInt32())
    Assert.Equal(150, root.GetProperty("config").GetProperty("sample").GetInt32())

[<Fact>]
let ``a mutant's tests completed, and its costs per test project as Instar's own data`` () =
    let mutants =
        (parse (Json.text full)).GetProperty("files").GetProperty("src/Lib/Lib.fs").GetProperty("mutants")

    let first = mutants[0]
    Assert.Equal(2, first.GetProperty("testsCompleted").GetInt32())
    let costs = first.GetProperty("instar").GetProperty("costs")
    Assert.Equal(2, costs.GetArrayLength())
    Assert.Equal("tests/Lib.Tests", str costs[0] "testProject")
    Assert.Equal("warm", str costs[0] "class")
    let run = costs[0].GetProperty "run"
    Assert.Equal("warm", str run "mode")
    Assert.Equal("Killed", str run "status")

    Assert.Equal<(string * int64) list>(
        [
            "tests", 2L
            "selected", 2L
            "expected", 9L
            "limit", 3000L
            "stallLimit", 4000L
            "silence", 7L
            "duration", 12L
            "check", 1L
            "elapsed", 13L
        ],
        [
            for p in run.EnumerateObject() do
                if p.Value.ValueKind = JsonValueKind.Number then
                    p.Name, p.Value.GetInt64()
        ]
    )

    // Not classed (the project ran none of a sample's mutants) and not run: only the project.
    Assert.Equal<string list>([ "testProject" ], [ for p in costs[1].EnumerateObject() -> p.Name ])
    let second = mutants[1].GetProperty("instar").GetProperty("costs")[0]
    Assert.Equal("fresh", str second "class")
    Assert.False(second.TryGetProperty("run") |> fst)

[<Fact>]
let ``the configuration and SDK the code was built with`` () =
    let build = (parse (Json.text full)).GetProperty("instar").GetProperty("build")
    Assert.Equal(("Release", "10.0.405"), (str build "configuration", str build "sdk"))

[<Fact>]
let ``the estimate, and the bindings that took the time`` () =
    let own = (parse (Json.text full)).GetProperty "instar"

    Assert.Equal<(string * int) list>(
        [ "after", 30000; "point", 90000; "low", 80000; "high", 100000 ],
        [
            for p in own.GetProperty("estimate").EnumerateObject() -> p.Name, p.Value.GetInt32()
        ]
    )

    let hotspot = Assert.Single(own.GetProperty("hotspots").EnumerateArray())
    Assert.Equal(("src/Lib/Lib.fs", "add"), (str hotspot "file", str hotspot "binding"))
    Assert.Equal((1, 13), (hotspot.GetProperty("mutants").GetInt32(), hotspot.GetProperty("elapsed").GetInt32()))

[<Fact>]
let ``a report is marked partial only when mutants weren't run`` () =
    Assert.True((parse (Json.text full)).GetProperty("instar").GetProperty("partial").GetBoolean())
    let complete = parse (Json.text (withStatuses [ Killed; Ignored ]))
    Assert.False(complete.TryGetProperty "instar" |> fst)

[<Fact>]
let ``each test project's fixed costs`` () =
    let projects =
        (parse (Json.text full)).GetProperty("instar").GetProperty("testProjects")

    Assert.Equal(1, projects.GetArrayLength())

    Assert.Equal<(string * string) list>(
        [
            "name", "tests/Lib.Tests"
            "tests", "2"
            "coverageRun", "1500"
            "warmStart", "500"
            "warmBaseline", "250"
            "testMap", "750"
            "freshMap", "2000"
            "freshUnits", "4"
            "peakMemory", "3145728"
            "restarts", "1"
            "mutants", "13"
            "incomplete", "interrupted"
        ],
        [
            for p in projects[0].EnumerateObject() ->
                p.Name,
                (if p.Value.ValueKind = JsonValueKind.String then
                     p.Value.GetString()
                 else
                     p.Value.GetRawText())
        ]
    )

[<Fact>]
let ``an empty report has only the required fields`` () =
    let root = parse (Json.text (empty thresholds))

    Assert.Equal<string list>([ "schemaVersion"; "thresholds"; "files" ], [ for p in root.EnumerateObject() -> p.Name ])

[<Fact>]
let ``the same report gives the same text, files in path order`` () =
    let text = Json.text full
    Assert.Equal(text, Json.text full)
    Assert.True(text.IndexOf "src/Lib/Lib.fs" < text.IndexOf "src/Lib/Other.fs")
    Assert.DoesNotContain("\r\n", text.Replace("\\r\\n", ""))

[<Fact>]
let ``the file keeps sources readable; the script form escapes what HTML would act on`` () =
    let file = Json.text full
    Assert.Contains("</script>", file)
    Assert.Contains("é", file)

    let script = Json.script full

    for unsafe in [ "<"; ">"; "&"; "é"; " "; "'" ] do
        Assert.DoesNotContain(unsafe, script)

    // Both forms are the same JSON.
    Assert.Equal(str (parse file) "projectRoot", str (parse script) "projectRoot")

    Assert.Equal(
        str ((parse file).GetProperty("files").GetProperty "src/Lib/Lib.fs") "source",
        str ((parse script).GetProperty("files").GetProperty "src/Lib/Lib.fs") "source"
    )
