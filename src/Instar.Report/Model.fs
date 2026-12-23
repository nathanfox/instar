/// The mutation-testing report, schema version 2 (mutation-testing-report-schema 3.9.0): the format Stryker's tools
/// write and mutation-testing-elements displays. Only the fields Instar fills are modelled; the schema allows more.
module Instar.Report.Model

open System
open System.Text.Json.Nodes
open Instar.Config.Settings

/// A mutant's status, named as in the schema.
type MutantStatus =
    | Killed
    | Survived
    | NoCoverage
    | CompileError
    | RuntimeError
    | Timeout
    | Ignored
    | Pending

module MutantStatus =
    /// The schema's name for the status.
    let name =
        function
        | Killed -> "Killed"
        | Survived -> "Survived"
        | NoCoverage -> "NoCoverage"
        | CompileError -> "CompileError"
        | RuntimeError -> "RuntimeError"
        | Timeout -> "Timeout"
        | Ignored -> "Ignored"
        | Pending -> "Pending"

    /// Every status, in the schema's order.
    let all =
        [
            Killed
            Survived
            NoCoverage
            CompileError
            RuntimeError
            Timeout
            Ignored
            Pending
        ]

/// Line and column both start at 1.
type Position = { Line: int; Column: int }

/// Start inclusive, end exclusive.
type Location = { Start: Position; End: Position }

/// What testing a covered mutant costs in a test project, as known before it runs (M2's cost profile).
type CostClass =
    /// In the warm server with the tests that reach it: fewer than half the suite.
    | Warm
    /// In the warm server with half the suite or more, or the whole suite.
    | WarmWide
    /// In a fresh process with the whole suite: reached from code that runs once per process.
    | Fresh

module CostClass =
    /// As the report's data names it.
    let name =
        function
        | Warm -> "warm"
        | WarmWide -> "warmWide"
        | Fresh -> "fresh"

/// How a mutant's run in one test project went.
type MutantRun =
    {
        /// "warm" (in the warm server), "fresh" (in a server-mode process of its own, the mutant active from the start)
        /// or "cold" (in an ordinary process of its own, judged by its exit code).
        Mode: string
        Status: MutantStatus
        /// Tests that reported a result in the run that gave the verdict, when known.
        Tests: int option
        /// Tests that run selected; None for the whole suite.
        Selected: int option
        /// The selected tests' expected time, from their solo runs.
        Expected: TimeSpan option
        /// That run's time limit.
        Limit: TimeSpan option
        /// How long it could go without a test starting or finishing.
        StallLimit: TimeSpan option
        /// The longest it went without one, when it finished.
        Silence: TimeSpan option
        /// When it went silent past the stall limit, if it did.
        StalledAt: TimeSpan option
        /// The run that gave the verdict.
        Duration: TimeSpan
        /// How long it took to check a kill by running the test again with no mutant active, where it was.
        Check: TimeSpan option
        /// Everything the mutant took in this test project: retries, the check and restarts included.
        Elapsed: TimeSpan
    }

/// A mutant's cost in one test project that covers it. Instar's own data, outside the schema.
type MutantCost =
    {
        TestProject: string
        /// None when the test project ran none of a sample's mutants, so only once-per-process ones were classed.
        Class: CostClass option
        /// None when it wasn't run (outside a sample).
        Run: MutantRun option
    }

type MutantResult =
    {
        /// Unique in the report.
        Id: string
        MutatorName: string
        /// The function, value or member it's in, for grouping; "" when unknown.
        Binding: string
        Replacement: string option
        Location: Location
        Status: MutantStatus
        /// Why the mutant has its status, in a few words.
        StatusReason: string option
        /// Reached from code that runs once per process, so it was tested in a fresh process.
        Static: bool
        /// Ids of the tests that reach the mutant (see Report.TestFiles); empty when not measured.
        CoveredBy: string list
        /// Ids of the first test to fail in each test project that killed it; the others weren't run to their end.
        KilledBy: string list
        /// How long testing the mutant took.
        Duration: TimeSpan option
        /// Tests that reported a result in its runs, summed over test projects; None when any run's count is unknown.
        TestsCompleted: int option
        /// Its cost in each test project that covers it.
        Costs: MutantCost list
    }

type FileResult =
    {
        /// For syntax highlighting: "fsharp".
        Language: string
        /// The original source, which the viewer shows each mutant against.
        Source: string
        Mutants: MutantResult list
    }

type TestDefinition = { Id: string; Name: string }

/// Tests grouped by file or, for Instar, by test project.
type TestFile = { Tests: TestDefinition list }

type Framework =
    {
        Name: string
        Version: string option
        /// Package names and versions.
        Dependencies: Map<string, string>
    }

type SystemInfo =
    {
        /// Whether the run looked like a CI run (best effort, from environment variables).
        Ci: bool
        /// Node's platform names: "linux", "darwin", "win32".
        Platform: string
        OsDescription: string
        OsVersion: string
        LogicalCores: int
        /// Memory available to the process, in MB.
        RamMegabytes: int64
    }

/// A test project's fixed costs, before and around its mutants. Instar's own data, outside the schema.
type TestProjectCost =
    {
        Name: string
        /// Tests in the warm baseline (0 when no mutant ran here).
        Tests: int
        /// The coverage run: all tests in an ordinary process.
        CoverageRun: TimeSpan
        /// Starting the warm server.
        WarmStart: TimeSpan
        /// The warm baseline: all tests, no mutant active.
        WarmBaseline: TimeSpan
        /// The per-test coverage map.
        TestMap: TimeSpan
        /// The fresh-process coverage map, for mutants that run in fresh processes (zero when none did).
        FreshMap: TimeSpan
        /// Its units: tests run alone, or groups (0 when it wasn't built).
        FreshUnits: int
        /// The coverage run's peak memory in bytes, sampled (0: unknown).
        PeakMemory: int64
        Restarts: int
        /// Why it left mutants without a verdict, if it did: the run was stopped, or its tests can't give verdicts.
        Incomplete: string option
        /// All its mutants' elapsed time.
        Mutants: TimeSpan
    }

/// What compiled the code under test: the same source can compile to different code under another configuration or SDK,
/// and then get other verdicts (M2 decision D13). Instar's own data, outside the schema.
type BuildInfo =
    {
        /// "Debug", "Release" or a configuration of the user's own.
        Configuration: string
        /// The .NET SDK's version.
        Sdk: string
    }

/// What the run was estimated to take, whole, once its first mutants had shown what they cost (M2 decision D6). Instar's
/// own data, outside the schema.
type EstimateMade =
    {
        /// How long the run had taken when it was made.
        After: TimeSpan
        Point: TimeSpan
        Low: TimeSpan
        High: TimeSpan
    }

/// Time spent in each phase.
type Performance =
    {
        Setup: TimeSpan
        InitialRun: TimeSpan
        Mutation: TimeSpan
    }

type Report =
    {
        /// The folder report paths are relative to.
        ProjectRoot: string option
        /// The schema carries `high` and `low`; `break` is Instar's own.
        Thresholds: Thresholds
        /// By path relative to the project root, with `/` separators. A file outside the root (a linked
        /// `../shared/X.fs`) keeps its `../` path, which still resolves against the root.
        Files: Map<string, FileResult>
        TestFiles: Map<string, TestFile>
        Framework: Framework option
        System: SystemInfo option
        Performance: Performance option
        /// The settings the run used, free-form.
        Config: JsonObject option
        Build: BuildInfo option
        Estimate: EstimateMade option
        /// Each test project's fixed costs, in run order.
        TestProjects: TestProjectCost list
    }

/// The schema version Instar writes.
[<Literal>]
let SchemaVersion = "2"

let empty thresholds =
    {
        ProjectRoot = None
        Thresholds = thresholds
        Files = Map.empty
        TestFiles = Map.empty
        Framework = None
        System = None
        Performance = None
        Config = None
        Build = None
        Estimate = None
        TestProjects = []
    }

/// What a Pending mutant's reason goes on with when it survived the test projects that did run it, then their names.
let survivedOthers = "; it survived "

/// Mutants weren't run that another run could decide, so the score covers only part of them (M2 decision D9).
let isPartial (report: Report) =
    report.Files
    |> Seq.exists (fun f -> f.Value.Mutants |> List.exists (fun m -> m.Status = Pending))

/// Every mutant in the report, with its file's path, in path order.
let mutants (report: Report) =
    [
        for KeyValue(path, file) in report.Files do
            for m in file.Mutants -> path, m
    ]
