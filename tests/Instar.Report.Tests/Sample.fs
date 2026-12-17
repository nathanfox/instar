/// Reports to test with.
module Instar.Report.Tests.Sample

open System
open System.Text.Json.Nodes
open Instar.Config.Settings
open Instar.Report.Model

let thresholds = { High = 80; Low = 60; Break = 50 }

let at line column = { Line = line; Column = column }

let mutant id status =
    {
        Id = string id
        MutatorName = "Arithmetic"
        Binding = "add"
        Replacement = Some "-"
        Location = { Start = at 2 17; End = at 2 18 }
        Status = status
        StatusReason = None
        Static = false
        CoveredBy = []
        KilledBy = []
        Duration = None
        TestsCompleted = None
        Costs = []
    }

/// A source with text that would break an inlined page if it weren't escaped.
let source =
    "module Lib\r\nlet add a b = a + b\nlet html = \"</script><script>alert(1)</script><!-- é   'q' & ` --> \"\n"

/// One mutant in each status, two tests, every optional field set.
let full =
    {
        ProjectRoot = Some "/work/repo"
        Thresholds = thresholds
        Files =
            Map
                [
                    "src/Lib/Lib.fs",
                    {
                        Language = "fsharp"
                        Source = source
                        Mutants =
                            [
                                { mutant 1 Killed with
                                    StatusReason = Some "3 tests, 1 failed"
                                    CoveredBy = [ "1"; "2" ]
                                    KilledBy = [ "2" ]
                                    Duration = Some(TimeSpan.FromMilliseconds 12.4)
                                    TestsCompleted = Some 2
                                    Costs =
                                        [
                                            {
                                                TestProject = "tests/Lib.Tests"
                                                Class = Some Warm
                                                Run =
                                                    Some
                                                        {
                                                            Mode = "warm"
                                                            Status = Killed
                                                            Tests = Some 2
                                                            Selected = Some 2
                                                            Expected = Some(TimeSpan.FromMilliseconds 9.0)
                                                            Limit = Some(TimeSpan.FromSeconds 3.0)
                                                            StallLimit = Some(TimeSpan.FromSeconds 4.0)
                                                            Silence = Some(TimeSpan.FromMilliseconds 7.0)
                                                            StalledAt = None
                                                            Duration = TimeSpan.FromMilliseconds 12.4
                                                            Check = Some(TimeSpan.FromMilliseconds 0.6)
                                                            Elapsed = TimeSpan.FromMilliseconds 13.0
                                                        }
                                            }
                                            {
                                                TestProject = "tests/Other.Tests"
                                                Class = None
                                                Run = None
                                            }
                                        ]
                                }
                                { mutant 2 Survived with
                                    Static = true
                                    Costs =
                                        [
                                            {
                                                TestProject = "tests/Lib.Tests"
                                                Class = Some Fresh
                                                Run = None
                                            }
                                        ]
                                }
                                mutant 3 NoCoverage
                                { mutant 4 CompileError with
                                    Replacement = None
                                }
                                mutant 5 RuntimeError
                                mutant 6 Timeout
                                mutant 7 Ignored
                                mutant 8 Pending
                            ]
                    }
                    "src/Lib/Other.fs",
                    {
                        Language = "fsharp"
                        Source = "module Other\n"
                        Mutants = []
                    }
                ]
        TestFiles =
            Map
                [
                    "tests/Lib.Tests",
                    {
                        Tests = [ { Id = "1"; Name = "adds </script>" }; { Id = "2"; Name = "subtracts" } ]
                    }
                ]
        Framework =
            Some
                {
                    Name = "Instar"
                    Version = Some "0.1.0-alpha.1"
                    Dependencies = Map [ "mutation-testing-elements", "3.9.0" ]
                }
        System =
            Some
                {
                    Ci = false
                    Platform = "darwin"
                    OsDescription = "Darwin 25.6.0"
                    OsVersion = "25.6.0"
                    LogicalCores = 8
                    RamMegabytes = 16384L
                }
        Performance =
            Some
                {
                    Setup = TimeSpan.FromSeconds 1.0
                    InitialRun = TimeSpan.FromSeconds 2.0
                    Mutation = TimeSpan.FromSeconds 3.0
                }
        Config = Some(JsonObject(dict [ "sample", JsonValue.Create 150 :> JsonNode ]))
        Build =
            Some
                {
                    Configuration = "Release"
                    Sdk = "10.0.405"
                }
        Estimate =
            Some
                {
                    After = TimeSpan.FromSeconds 30.0
                    Point = TimeSpan.FromSeconds 90.0
                    Low = TimeSpan.FromSeconds 80.0
                    High = TimeSpan.FromSeconds 100.0
                }
        TestProjects =
            [
                {
                    Name = "tests/Lib.Tests"
                    Tests = 2
                    CoverageRun = TimeSpan.FromSeconds 1.5
                    WarmStart = TimeSpan.FromSeconds 0.5
                    WarmBaseline = TimeSpan.FromSeconds 0.25
                    TestMap = TimeSpan.FromSeconds 0.75
                    FreshMap = TimeSpan.FromSeconds 2.0
                    FreshUnits = 4
                    PeakMemory = 3L <<< 20
                    Restarts = 1
                    Incomplete = Some "interrupted"
                    Mutants = TimeSpan.FromMilliseconds 13.0
                }
            ]
    }

/// A report with just these statuses, in one file.
let withStatuses (statuses: MutantStatus list) =
    { empty thresholds with
        Files =
            Map
                [
                    "src/Lib/Lib.fs",
                    {
                        Language = "fsharp"
                        Source = source
                        Mutants = statuses |> List.mapi (fun i s -> mutant (i + 1) s)
                    }
                ]
    }
