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

    let start = first.GetProperty("location").GetProperty("start")
    let finish = first.GetProperty("location").GetProperty("end")
    Assert.Equal((2, 17), (start.GetProperty("line").GetInt32(), start.GetProperty("column").GetInt32()))
    Assert.Equal((2, 18), (finish.GetProperty("line").GetInt32(), finish.GetProperty("column").GetInt32()))
    Assert.False(first.TryGetProperty("static") |> fst)

    Assert.True(mutants[1].GetProperty("static").GetBoolean())

    let third = mutants[2]

    for name in [ "statusReason"; "coveredBy"; "duration"; "static" ] do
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
