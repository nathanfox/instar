/// Building a report from the generation and the test projects' outcomes.
module Instar.Report.Tests.ResultsTests

open System
open System.Collections.Generic
open System.IO
open Xunit
open Instar.FSharp.Generator
open Instar.Host
open Instar.Report
open Instar.Report.Model

type private Status = Instar.Host.MutantStatus

let private root =
    let dir =
        Path.Combine(Path.GetTempPath(), "instar-report-tests", Guid.NewGuid().ToString("N"))

    Directory.CreateDirectory(Path.Combine(dir, "src", "Lib")) |> ignore
    File.WriteAllText(Path.Combine(dir, "src", "Lib", "A.fs"), "module A\nlet f a b = a + b\n")
    File.WriteAllText(Path.Combine(dir, "src", "Lib", "B.fs"), "module B\nlet t = true\n")
    dir

let private mutant line column replacement : Sites.Mutant =
    {
        Mutator = "Arithmetic"
        Replacement = replacement
        Start = { Line = line; Column = column }
        End = { Line = line; Column = column + 1 }
        Original = "+"
    }

let private site id file dropped (mutants: Sites.Mutant list) : Generation.NumberedSite =
    {
        Id = id
        Project = "Lib"
        File = Path.Combine(root, "src", "Lib", file)
        Site =
            {
                Kind = Sites.BooleanLiteral
                Start = 0
                End = 0
                Mutants = mutants
                Enclosing = "f"
                Generic = false
                InlineFunction = None
            }
        Marker = ""
        Dropped = dropped
    }

/// Mutants 1-3 in A.fs (one site), 4 in B.fs, and 5 in a dropped site in B.fs.
let private generation: Generation.Generation =
    {
        Sites =
            [
                site 4 "B.fs" false [ mutant 2 9 "false" ]
                site 1 "A.fs" false [ mutant 2 15 "-"; mutant 2 15 "*"; mutant 2 15 "/" ]
                site 5 "B.fs" true [ mutant 2 9 "\"\"" ]
            ]
        Files = []
        OperatorModules = []
        NextId = 6
    }

let private run name (outcomes: (int * Status * string) list) (reaching: (int * string list) list) (once: int list) =
    let result =
        ProjectResult(
            $"/out/{name}.dll",
            3,
            TimeSpan.FromSeconds 1.0,
            HashSet(reaching |> List.map fst),
            HashSet once,
            Dictionary(
                reaching
                |> List.map (fun (id, names) -> KeyValuePair(id, List<string>(names) :> IReadOnlyList<_>))
            ),
            List(
                outcomes
                |> List.map (fun (id, status, note) ->
                    MutantOutcome(id, status, TimeSpan.FromMilliseconds 10.0, RunMode.Warm, note))
            ),
            0
        )

    { Name = name; Result = result }: Results.TestRun

let private build runs notRun =
    Results.build root Sample.thresholds generation runs notRun

let private byId (report: Report) =
    mutants report |> List.map (fun (_, m) -> m.Id, m) |> Map.ofList

[<Fact>]
let ``files are keyed by path from the root, with their source and mutants in id order`` () =
    let report = build [] Map.empty
    Assert.Equal<string list>([ "src/Lib/A.fs"; "src/Lib/B.fs" ], report.Files.Keys |> List.ofSeq)
    let a = report.Files["src/Lib/A.fs"]
    Assert.Equal("fsharp", a.Language)
    Assert.Equal("module A\nlet f a b = a + b\n", a.Source)
    Assert.Equal<string list>([ "1"; "2"; "3" ], a.Mutants |> List.map _.Id)
    Assert.Equal<string list>([ "4"; "5" ], report.Files["src/Lib/B.fs"].Mutants |> List.map _.Id)
    let first = a.Mutants.Head
    Assert.Equal("Arithmetic", first.MutatorName)
    Assert.Equal(Some "-", first.Replacement)

    Assert.Equal(
        {
            Start = { Line = 2; Column = 15 }
            End = { Line = 2; Column = 16 }
        },
        first.Location
    )

    Assert.Equal(Some root, report.ProjectRoot)
    Assert.Equal(Sample.thresholds, report.Thresholds)

[<Fact>]
let ``with no runs, mutants are NoCoverage, and a dropped site's are CompileError`` () =
    let m = byId (build [] Map.empty)
    Assert.Equal(NoCoverage, m["1"].Status)
    Assert.Equal(Some "no test project ran it", m["1"].StatusReason)
    Assert.Equal(CompileError, m["5"].Status)
    Assert.Equal(None, m["5"].Duration)

[<Fact>]
let ``mutants left out of the run are Ignored with the reason`` () =
    let m = byId (build [] (Map [ 2, "not in the sample" ]))
    Assert.Equal(Ignored, m["2"].Status)
    Assert.Equal(Some "not in the sample", m["2"].StatusReason)
    Assert.Equal(NoCoverage, m["1"].Status)

[<Fact>]
let ``one run: its outcomes, notes and durations as they are`` () =
    let r =
        run
            "tests/A"
            [
                1, Status.Killed, "3 tests, 1 failed"
                2, Status.Survived, "3 tests, 0 failed"
                3, Status.RuntimeError, "the test process crashed"
                4, Status.NoCoverage, "no test reaches it"
            ]
            []
            []

    let m = byId (build [ r ] Map.empty)
    Assert.Equal(Killed, m["1"].Status)
    Assert.Equal(Some "3 tests, 1 failed", m["1"].StatusReason)
    Assert.Equal(Some(TimeSpan.FromMilliseconds 10.0), m["1"].Duration)
    Assert.Equal(Survived, m["2"].Status)
    Assert.Equal(RuntimeError, m["3"].Status)
    Assert.Equal(NoCoverage, m["4"].Status)
    Assert.Equal(CompileError, m["5"].Status)

[<Fact>]
let ``across test projects the strongest verdict wins, and a withheld one beats Survived`` () =
    let a =
        run
            "tests/A"
            [
                1, Status.Survived, "a1"
                2, Status.Timeout, "a2"
                3, Status.Survived, "a3"
                4, Status.NoCoverage, "a4"
            ]
            []
            []

    let b =
        run
            "tests/B"
            [
                1, Status.Killed, "b1"
                2, Status.RuntimeError, "b2"
                3, Status.Ignored, "b3"
                4, Status.Survived, "b4"
            ]
            []
            []

    let m = byId (build [ a; b ] Map.empty)
    Assert.Equal(Killed, m["1"].Status)
    Assert.Equal(Some "tests/B: b1", m["1"].StatusReason)
    Assert.Equal(Some(TimeSpan.FromMilliseconds 20.0), m["1"].Duration)
    Assert.Equal(Timeout, m["2"].Status)
    Assert.Equal(Ignored, m["3"].Status)
    Assert.Equal(Some "tests/B: b3", m["3"].StatusReason)
    Assert.Equal(Survived, m["4"].Status)

[<Fact>]
let ``every project with the winning verdict gives its reason`` () =
    let a = run "tests/A" [ 1, Status.Killed, "a1" ] [] []
    let b = run "tests/B" [ 1, Status.Killed, "b1" ] [] []
    let m = byId (build [ a; b ] Map.empty)
    Assert.Equal(Some "tests/A: a1; tests/B: b1", m["1"].StatusReason)

[<Fact>]
let ``static: reached from once-per-process code in any project`` () =
    let a = run "tests/A" [ 1, Status.Killed, "" ] [] [ 1 ]
    let b = run "tests/B" [ 1, Status.Killed, ""; 2, Status.Killed, "" ] [] []
    let m = byId (build [ a; b ] Map.empty)
    Assert.True(m["1"].Static)
    Assert.False(m["2"].Static)

[<Fact>]
let ``tests: numbered per project by name, and each mutant lists the tests that reach it`` () =
    let a =
        run "tests/A" [ 1, Status.Killed, "" ] [ 1, [ "z test"; "a test" ]; 2, [ "a test" ] ] []

    let b = run "tests/B" [ 1, Status.Survived, "" ] [ 1, [ "a test" ] ] []
    let c = run "tests/C" [] [] []
    let report = build [ a; b; c ] Map.empty

    Assert.Equal<string list>([ "tests/A"; "tests/B" ], report.TestFiles.Keys |> List.ofSeq)

    Assert.Equal<TestDefinition list>(
        [ { Id = "1"; Name = "a test" }; { Id = "2"; Name = "z test" } ],
        report.TestFiles["tests/A"].Tests
    )

    Assert.Equal<TestDefinition list>([ { Id = "3"; Name = "a test" } ], report.TestFiles["tests/B"].Tests)
    let m = byId report
    Assert.Equal<string list>([ "2"; "1"; "3" ], m["1"].CoveredBy)
    Assert.Equal<string list>([ "1" ], m["2"].CoveredBy)
    Assert.Empty(m["3"].CoveredBy)

[<Fact>]
let ``two runs with one name are refused`` () =
    let a = run "tests/A" [] [] []

    Assert.Throws<ArgumentException>(fun () -> build [ a; a ] Map.empty |> ignore)
    |> ignore

[<Fact>]
let ``the report names Instar, its compiler service and viewer, and the machine`` () =
    let report = build [] Map.empty
    let framework = report.Framework.Value
    Assert.Equal("Instar", framework.Name)
    Assert.True(framework.Version.IsSome)
    Assert.Equal("3.9.0", framework.Dependencies["mutation-testing-elements"])
    Assert.StartsWith("43.14.", framework.Dependencies["FSharp.Compiler.Service"])
    let system = report.System.Value
    Assert.Contains(system.Platform, [ "linux"; "darwin"; "win32" ])
    Assert.True(system.LogicalCores > 0)
    Assert.True(system.RamMegabytes > 0L)

[<Fact>]
let ``a built report validates against the schema`` () =
    let a =
        run "tests/A" [ 1, Status.Killed, "x"; 2, Status.Survived, "y" ] [ 1, [ "a test" ]; 2, [ "a test" ] ] [ 2 ]

    Assert.Empty(SchemaTests.errors (Json.text (build [ a ] (Map [ 3, "not in the sample" ]))))

[<Fact>]
let ``a file compiled into two projects gets one entry per mutant, with both projects' outcomes`` () =
    // A.fs's site again as Lib2's (ids 6-8).
    let again =
        { site 6 "A.fs" false [ mutant 2 15 "-"; mutant 2 15 "*"; mutant 2 15 "/" ] with
            Project = "Lib2"
        }

    let shared =
        { generation with
            Sites = generation.Sites @ [ again ]
            NextId = 9
        }

    let a =
        run
            "tests/A"
            [
                1, Status.Survived, "a1"
                2, Status.Survived, "a2"
                7, Status.Killed, "a7"
                8, Status.Survived, "a8"
            ]
            [ 1, [ "t1" ]; 6, [ "t6" ] ]
            [ 6 ]

    let b = run "tests/B" [ 6, Status.Killed, "b6" ] [] []
    let report = Results.build root Sample.thresholds shared [ a; b ] Map.empty
    let file = report.Files["src/Lib/A.fs"]
    Assert.Equal<string list>([ "1"; "2"; "3" ], file.Mutants |> List.map _.Id)
    let m = byId report
    Assert.Equal(Killed, m["1"].Status)
    Assert.Equal(Some "tests/B: b6", m["1"].StatusReason)
    Assert.True(m["1"].Static)
    Assert.Equal<string list>([ "1"; "2" ], m["1"].CoveredBy)
    Assert.Equal(Killed, m["2"].Status)
    Assert.Equal(Survived, m["3"].Status)

[<Fact>]
let ``a shared file's mutant is a compile error only when every copy was rolled back`` () =
    let mixed =
        { generation with
            Sites =
                generation.Sites
                @ [
                    { site 6 "B.fs" false [ mutant 2 9 "\"\"" ] with
                        Project = "Lib2"
                    }
                ]
            NextId = 7
        }

    let m = byId (Results.build root Sample.thresholds mixed [] Map.empty)
    Assert.Equal(NoCoverage, m["5"].Status)

    let both =
        { mixed with
            Sites =
                mixed.Sites
                |> List.map (fun s -> if s.Id = 6 then { s with Dropped = true } else s)
        }

    let m2 = byId (Results.build root Sample.thresholds both [] Map.empty)
    Assert.Equal(CompileError, m2["5"].Status)

[<Fact>]
let ``write puts the JSON and the page in the folder`` () =
    let folder = Path.Combine(root, "out", "run 1")
    let written = Reports.write folder "Lib" (build [] Map.empty)
    Assert.Equal(Path.Combine(folder, "mutation-report.json"), written.Json)
    Assert.Equal(Path.Combine(folder, "mutation-report.html"), written.Html)
    Assert.Empty(SchemaTests.errors (File.ReadAllText written.Json))
    Assert.StartsWith("<!DOCTYPE html>", File.ReadAllText written.Html)
