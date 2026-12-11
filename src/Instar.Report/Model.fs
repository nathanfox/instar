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

/// Line and column both start at 1.
type Position = { Line: int; Column: int }

/// Start inclusive, end exclusive.
type Location = { Start: Position; End: Position }

type MutantResult =
    {
        /// Unique in the report.
        Id: string
        MutatorName: string
        Replacement: string option
        Location: Location
        Status: MutantStatus
        /// Why the mutant has its status, in a few words.
        StatusReason: string option
        /// Reached from code that runs once per process, so it was tested in a fresh process.
        Static: bool
        /// Ids of the tests that reach the mutant (see Report.TestFiles); empty when not measured.
        CoveredBy: string list
        /// How long testing the mutant took.
        Duration: TimeSpan option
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
    }

/// Every mutant in the report, with its file's path, in path order.
let mutants (report: Report) =
    [
        for KeyValue(path, file) in report.Files do
            for m in file.Mutants -> path, m
    ]
