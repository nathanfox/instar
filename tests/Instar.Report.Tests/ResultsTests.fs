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

/// The tests' shared project folder, deleted when the test process exits.
let private root =
    let dir =
        Path.Combine(Path.GetTempPath(), "instar-report-tests", Guid.NewGuid().ToString("N"))

    AppDomain.CurrentDomain.ProcessExit.Add(fun _ ->
        try
            Directory.Delete(dir, true)
        with _ ->
            ())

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
                InstanceLazy = false
                Declaration = (1, 1)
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
    Results.build root Sample.thresholds generation Map.empty runs notRun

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
let ``killedBy: the first failing test of each project that killed the mutant, listed even when not mapped`` () =
    let killed test =
        MutantOutcome(1, Status.Killed, TimeSpan.Zero, RunMode.Warm, "2 tests, 1 failed", KilledBy = test)

    let project name (reaching: (int * string list) list) outcome =
        let r = run name [] reaching []

        { r with
            Result =
                ProjectResult(
                    r.Result.TestAssembly,
                    r.Result.Tests,
                    r.Result.ColdBaseline,
                    HashSet [ 1 ],
                    r.Result.OncePerProcess,
                    r.Result.TestsReaching,
                    List [ outcome ],
                    0
                )
        }

    let report =
        build
            [
                project "tests/A" [ 1, [ "a"; "b" ] ] (killed "b")
                project "tests/B" [] (killed "c")
            ]
            Map.empty

    let m = byId report
    Assert.Equal<string list>([ "2"; "3" ], m["1"].KilledBy)
    Assert.Equal<TestDefinition list>([ { Id = "3"; Name = "c" } ], report.TestFiles["tests/B"].Tests)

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

    let report =
        Results.build root Sample.thresholds shared Map.empty [ a; b ] Map.empty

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

    let m = byId (Results.build root Sample.thresholds mixed Map.empty [] Map.empty)
    Assert.Equal(NoCoverage, m["5"].Status)

    let both =
        { mixed with
            Sites =
                mixed.Sites
                |> List.map (fun s -> if s.Id = 6 then { s with Dropped = true } else s)
        }

    let m2 = byId (Results.build root Sample.thresholds both Map.empty [] Map.empty)
    Assert.Equal(CompileError, m2["5"].Status)

[<Fact>]
let ``write puts the JSON and the page in the folder`` () =
    let folder = Path.Combine(root, "out", "run 1")
    let written = Reports.write folder "Lib" (build [] Map.empty)
    Assert.Equal(Path.Combine(folder, "mutation-report.json"), written.Json)
    Assert.Equal(Path.Combine(folder, "mutation-report.html"), written.Html)
    Assert.Empty(SchemaTests.errors (File.ReadAllText written.Json))
    Assert.StartsWith("<!DOCTYPE html>", File.ReadAllText written.Html)

/// A run with the cost data the host records: mutant 1 warm with 2 of 3 tests, 2 not run (outside a sample) but
/// classed, 4 once per process and run in a fresh process with 1 selected test, with times; the project's fixed costs.
let private costedRun name =
    let warm =
        MutantOutcome(
            1,
            Status.Killed,
            TimeSpan.FromMilliseconds 20.0,
            RunMode.Warm,
            "2 tests, 1 failed",
            Tests = 2,
            Selected = 2,
            Expected = TimeSpan.FromMilliseconds 15.0,
            Limit = TimeSpan.FromSeconds 3.0,
            StallLimit = TimeSpan.FromSeconds 4.0,
            Silence = TimeSpan.FromMilliseconds 7.0,
            Checked = TimeSpan.FromMilliseconds 4.0,
            Elapsed = TimeSpan.FromMilliseconds 25.0
        )

    let fresh =
        MutantOutcome(
            4,
            Status.Survived,
            TimeSpan.FromSeconds 2.0,
            RunMode.Fresh,
            "fresh process: reached from once-per-process code; 1 tests, 0 failed",
            Tests = 1,
            Selected = 1,
            Expected = TimeSpan.FromSeconds 1.0,
            Limit = TimeSpan.FromSeconds 15.0,
            Elapsed = TimeSpan.FromSeconds 2.1
        )

    let result =
        ProjectResult(
            $"/out/{name}.dll",
            3,
            TimeSpan.FromSeconds 1.0,
            HashSet [ 1; 2; 4 ],
            HashSet [ 4 ],
            Dictionary(),
            List [ warm; fresh ],
            1,
            WarmStart = TimeSpan.FromSeconds 0.5,
            WarmBaseline = TimeSpan.FromSeconds 0.25,
            TestMap = TimeSpan.FromSeconds 0.75,
            FreshMap = TimeSpan.FromSeconds 2.0,
            FreshUnits = 5,
            PeakMemory = (7L <<< 20),
            Planned =
                Dictionary(
                    dict
                        [
                            1, Instar.Host.CostClass.Warm
                            2, Instar.Host.CostClass.WarmWide
                            4, Instar.Host.CostClass.Fresh
                        ]
                )
        )

    { Name = name; Result = result }: Results.TestRun

[<Fact>]
let ``each mutant's cost per covering test project, including those a sample left out`` () =
    let m = byId (build [ costedRun "T" ] (Map [ 2, "not in the sample" ]))

    match m["1"].Costs with
    | [ {
            TestProject = "T"
            Class = Some Warm
            Run = Some run
        } ] ->
        Assert.Equal("warm", run.Mode)
        Assert.Equal(Killed, run.Status)
        Assert.Equal((Some 2, Some 2), (run.Tests, run.Selected))
        Assert.Equal(Some(TimeSpan.FromMilliseconds 15.0), run.Expected)
        Assert.Equal(Some(TimeSpan.FromSeconds 3.0), run.Limit)

        Assert.Equal(
            (Some(TimeSpan.FromSeconds 4.0), Some(TimeSpan.FromMilliseconds 7.0), None),
            (run.StallLimit, run.Silence, run.StalledAt)
        )

        Assert.Equal(TimeSpan.FromMilliseconds 20.0, run.Duration)
        Assert.Equal(Some(TimeSpan.FromMilliseconds 4.0), run.Check)
        Assert.Equal(TimeSpan.FromMilliseconds 25.0, run.Elapsed)
    | other -> failwithf "unexpected costs for mutant 1: %A" other

    Assert.Equal(Some 2, m["1"].TestsCompleted)

    // Not run, but its class is known.
    Assert.Equal<MutantCost list>(
        [
            {
                TestProject = "T"
                Class = Some WarmWide
                Run = None
            }
        ],
        m["2"].Costs
    )

    Assert.Equal(Ignored, m["2"].Status)
    Assert.Equal(None, m["2"].TestsCompleted)

    match m["4"].Costs with
    | [ { Class = Some Fresh; Run = Some run } ] ->
        Assert.Equal("fresh", run.Mode)
        Assert.Equal((Some 1, Some 1), (run.Tests, run.Selected))
        Assert.Equal(Some(TimeSpan.FromSeconds 1.0), run.Expected)
    | other -> failwithf "unexpected costs for mutant 4: %A" other

    // A fresh server reports its tests, as a warm one does.
    Assert.Equal(Some 1, m["4"].TestsCompleted)
    // Covered by no test project: no costs.
    Assert.Empty(m["3"].Costs)

[<Fact>]
let ``tests completed sum over test projects, and a project's fixed costs are listed`` () =
    let report = build [ costedRun "T1"; costedRun "T2" ] Map.empty
    let m = byId report
    Assert.Equal(Some 4, m["1"].TestsCompleted)
    Assert.Equal<string list>([ "T1"; "T2" ], m["1"].Costs |> List.map _.TestProject)

    Assert.Equal<TestProjectCost list>(
        [
            for name in [ "T1"; "T2" ] ->
                {
                    Name = name
                    Tests = 3
                    CoverageRun = TimeSpan.FromSeconds 1.0
                    WarmStart = TimeSpan.FromSeconds 0.5
                    WarmBaseline = TimeSpan.FromSeconds 0.25
                    TestMap = TimeSpan.FromSeconds 0.75
                    FreshMap = TimeSpan.FromSeconds 2.0
                    FreshUnits = 5
                    PeakMemory = 7L <<< 20
                    Restarts = 1
                    Incomplete = None
                    Mutants = TimeSpan.FromMilliseconds 2125.0
                }
        ],
        report.TestProjects
    )

    Assert.Empty(SchemaTests.errors (Json.text report))

[<Fact>]
let ``a covered mutant no project ran is Ignored, not NoCoverage, and a survivor needs every covering project`` () =
    // Mutant 1: covered by T1 and T2, survived T1, not run by T2. Mutant 4: covered by T1 only, not run there.
    let t1 =
        run "T1" [ 1, Status.Survived, "3 tests, 0 failed" ] [ 1, [ "a" ]; 4, [ "b" ] ] []

    let t2 = run "T2" [] [ 1, [ "c" ] ] []
    let m = byId (build [ t1; t2 ] Map.empty)
    Assert.Equal(Ignored, m["1"].Status)
    Assert.Contains("T2 reaches it and didn't run it", m["1"].StatusReason.Value)
    Assert.Equal(Ignored, m["4"].Status)
    Assert.StartsWith("not run: outside the per-class sample", m["4"].StatusReason.Value)
    // A kill in one project stands, whatever the others did.
    let t1Killed = run "T1" [ 1, Status.Killed, "3 tests, 1 failed" ] [ 1, [ "a" ] ] []
    let killed = byId (build [ t1Killed; t2 ] Map.empty)
    Assert.Equal(Killed, killed["1"].Status)
    // Not covered anywhere: still NoCoverage.
    Assert.Equal(NoCoverage, m["2"].Status)
    // A project that doesn't reach it gives NoCoverage, which mustn't stand in for the one that skipped it.
    let t3 = run "T3" [ 4, Status.NoCoverage, "no test reaches it" ] [] []
    let mixed = byId (build [ t1; t3 ] Map.empty)
    Assert.Equal(Ignored, mixed["4"].Status)

/// A test project's result, stopped: it reaches `reaching`, and `ran` have verdicts.
let private stopped name (reaching: int list) (ran: (int * Status) list) =
    let outcomes =
        (ran |> List.map (fun (id, s) -> id, s, "ran"))
        @ [
            for id in reaching do
                if not (ran |> List.exists (fun (r, _) -> r = id)) then
                    id, Status.Pending, "not run: interrupted"
        ]

    let r = run name outcomes (reaching |> List.map (fun id -> id, [])) []

    { r with
        Result =
            ProjectResult(
                r.Result.TestAssembly,
                3,
                r.Result.ColdBaseline,
                r.Result.Covered,
                r.Result.OncePerProcess,
                r.Result.TestsReaching,
                [
                    for o in r.Result.Outcomes ->
                        if o.Status = Status.Pending then
                            MutantOutcome(o.Id, o.Status, TimeSpan.Zero, RunMode.None, o.Note)
                        else
                            o
                ]
                |> List,
                0,
                Incomplete = "interrupted"
            )
    }

[<Fact>]
let ``a mutant a stopped test project didn't run is Pending, unless another detected it`` () =
    let t1 =
        run
            "T1"
            [
                1, Status.Survived, "3 tests"
                2, Status.Killed, "1 failed"
                3, Status.NoCoverage, "no test reaches it"
            ]
            [ 1, []; 2, [] ]
            []

    let report =
        build [ t1; stopped "T2" [ 1; 2; 3; 4 ] [ 4, Status.Survived ] ] Map.empty

    let m = byId report
    Assert.Equal(Pending, m["1"].Status)
    Assert.Equal(Some "not run: interrupted; it survived T1", m["1"].StatusReason)
    Assert.Equal(Killed, m["2"].Status)
    Assert.Equal(Pending, m["3"].Status)
    Assert.Equal(None, m["3"].Duration)
    Assert.Equal(Survived, m["4"].Status)
    Assert.True(isPartial report)
    Assert.Equal<string option list>([ None; Some "interrupted" ], report.TestProjects |> List.map _.Incomplete)
    Assert.Equal(None, (m["3"].Costs |> List.exactlyOne).Run)

[<Fact>]
let ``a mutant left over is Pending, not outside the per-class sample`` () =
    let m = byId (build [ stopped "T1" [ 1; 2 ] [] ] Map.empty)
    Assert.Equal((Pending, Some "not run: interrupted"), (m["1"].Status, m["1"].StatusReason))

[<Fact>]
let ``a compile error says what the compiler did`` () =
    let cause: Rollback.CompileError =
        {
            File = "A.fs"
            Line = 1
            Column = 2
            Code = "FS0001"
            Message = "The type 'int' does not match"
        }

    let m =
        byId (Results.build root Sample.thresholds generation (Map [ 5, cause ]) [] Map.empty)

    Assert.Equal(
        Some "rolled back: the instrumented build didn't compile with it (FS0001: The type 'int' does not match)",
        m["5"].StatusReason
    )

[<Fact>]
let ``with --sample, a linked file's copy outside the sample doesn't withhold the other copy's survival`` () =
    // Mutant 1 survived in T1; its copy, 6 in T2 (a file linked into two projects), wasn't in the sample.
    let linked =
        { generation with
            Sites =
                generation.Sites
                @ [
                    { site 6 "A.fs" false [ mutant 2 15 "-" ] with
                        Project = "Lib2"
                    }
                ]
            NextId = 7
        }

    let t1 = run "T1" [ 1, Status.Survived, "3 tests, 0 failed" ] [ 1, [ "a" ] ] []
    let t2 = run "T2" [] [ 6, [ "b" ] ] []

    let m =
        byId (Results.build root Sample.thresholds linked Map.empty [ t1; t2 ] (Map [ 6, "not in the sample" ]))

    Assert.Equal(Survived, m["1"].Status)
