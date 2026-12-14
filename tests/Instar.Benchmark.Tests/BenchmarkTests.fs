module Instar.Benchmark.Tests.BenchmarkTests

open System
open System.IO
open System.Security.Cryptography
open NJsonSchema
open Xunit
open Instar.Host
open Instar.Report
open Instar.Benchmark.Tests.Pipeline

let private explain (run: Run) = $"{run.Scorecard}\n\n{run.Log}"

/// Keeps the scorecard, log and reports of the last run, for a look after the copy is gone.
let private save (name: string) (run: Run) =
    let dir = Path.Combine(Path.GetTempPath(), "instar-benchmark-last")
    Directory.CreateDirectory dir |> ignore
    File.WriteAllText(Path.Combine(dir, name + ".md"), explain run)
    File.Copy(run.Written.Json, Path.Combine(dir, name + ".json"), true)
    File.Copy(run.Written.Html, Path.Combine(dir, name + ".html"), true)

let private schema =
    lazy
        (JsonSchema
            .FromJsonAsync(
                File.ReadAllText(
                    Path.Combine(AppContext.BaseDirectory, "schema", "mutation-testing-report-schema.json")
                )
            )
            .Result)

/// The run's JSON report validates against the mutation-testing report schema and holds every mutant; the HTML
/// report carries the same JSON.
let private assertReport (mutants: int) (run: Run) =
    let json = File.ReadAllText run.Written.Json
    Assert.Empty(schema.Value.Validate json |> Seq.map string)
    Assert.Equal(mutants, (Metrics.ofReport run.Report).Total)
    Assert.Contains($"app.report = {Json.script run.Report};", File.ReadAllText run.Written.Html)

/// PoC 2's scorecard (poc/typed-schemata/results/20261207-151627), and zero for the rows compare.fsx added since.
let private assertScores (expected: (string * int) list) (run: Run) =
    let expected =
        expected
        @ [
            "Killed where no-coverage or a drop was expected", 0
            "Other wrong verdicts", 0
        ]

    for label, count in expected do
        Assert.True(run.Scores.TryFind label = Some count, $"{label}: expected {count}\n\n{explain run}")

    Assert.Equal(expected.Length, run.Scores.Count)

let private edgeCases = lazy (prepare "EdgeCases")

/// CI's build job sets INSTAR_SKIP_PIPELINE_TESTS on pushes: its benchmark job covers the same ground with the
/// installed tool, and these tests take minutes. They run locally, and in the nightly.
let private skipWhenAsked () =
    Assert.SkipWhen(
        Environment.GetEnvironmentVariable "INSTAR_SKIP_PIPELINE_TESTS" = "1",
        "INSTAR_SKIP_PIPELINE_TESTS=1: the benchmark job covers this"
    )

/// PoC 2's scorecard for the Paket suite.
let private paketScores =
    [
        "Marked sites", 3
        "Sites that should get a mutant", 3
        "...of which got none (missed sites)", 0
        "Mutants reported", 5
        "Correct verdicts", 3
        "Equivalent mutants (survived, as expected)", 1
        "False kills", 0
        "False survivors", 0
        "Reported no-coverage, but tests run it", 0
        "Other unexpected no-coverage", 0
        "Mutants where none were expected", 0
        "Dropped (compile error) where a run was expected", 0
        "Mutants in .fsi files", 0
        "Mutants on unmarked lines", 1
    ]

[<Fact>]
let ``EdgeCases: all five frameworks' verdicts are PoC 2's`` () =
    skipWhenAsked ()
    let run = run edgeCases.Value
    save "EdgeCases" run

    assertScores
        [
            "Marked sites", 170
            "Sites that should get a mutant", 162
            "...of which got none (missed sites)", 13
            "Mutants reported", 231
            "Correct verdicts", 215
            "Equivalent mutants (survived, as expected)", 10
            "False kills", 0
            "False survivors", 0
            "Reported no-coverage, but tests run it", 0
            "Other unexpected no-coverage", 0
            "Mutants where none were expected", 0
            "Dropped (compile error) where a run was expected", 0
            "Mutants in .fsi files", 0
            "Mutants on unmarked lines", 6
        ]
        run

    assertReport 231 run

    // Five test applications (xUnit v3, NUnit, MSTest, Expecto, FsCheck through xUnit v3), all run warm, with per-test
    // selection (Expecto's by display name).
    Assert.Equal(5, run.Results.Length)
    Assert.All(run.Results, fun r -> Assert.True(r.Tests > 0, r.TestAssembly))
    Assert.All(run.Results, fun r -> Assert.True(r.TestsReaching.Count > 0, $"no per-test coverage: {r.TestAssembly}"))
    Assert.Equal(5, run.Report.TestFiles.Count)

[<Fact>]
let ``EdgeCasesPaket: the Paket suite's verdicts are PoC 2's`` () =
    skipWhenAsked ()
    let run = run (prepare "EdgeCasesPaket")
    save "EdgeCasesPaket" run

    assertScores paketScores run
    assertReport 5 run

[<Fact>]
let ``a mutant whose site never runs while it's active gets no verdict`` () =
    skipWhenAsked ()
    // M0's closing review: a broken control file must not turn into verdicts. A hit map too small to record any
    // mutant makes every site look unexecuted, as a control file the test process doesn't see would.
    let prepared = edgeCases.Value

    let assembly =
        prepared.Assemblies
        |> List.find (fun a -> a.EndsWith "EdgeCases.Tests.XunitV3.dll")

    let result = host prepared 1 assembly

    // Every mutant that ran, warm or in a fresh process (where warm runs that didn't reach their site go, M2 T3).
    let ran =
        result.Outcomes |> Seq.filter (fun o -> o.Mode <> RunMode.None) |> List.ofSeq

    Assert.NotEmpty ran
    Assert.Contains(ran, fun o -> o.Mode = RunMode.Fresh)
    Assert.All(ran, fun o -> Assert.Equal(MutantStatus.Ignored, o.Status))
    Assert.All(ran, fun o -> Assert.Contains("never ran", o.Note))

[<Fact>]
let ``once-per-process mutants get the same verdicts with their selected tests in fresh processes as with the whole suite``
    ()
    =
    skipWhenAsked ()
    // M2 T3 (exit criterion 2 on the benchmark): xUnit v3's suite has a module value reached from once-per-process
    // code. With the fresh-process map forced, it runs only the tests that reach it.
    let prepared = edgeCases.Value

    let assembly =
        prepared.Assemblies
        |> List.find (fun a -> a.EndsWith "EdgeCases.Tests.XunitV3.dll")

    let fresh (r: ProjectResult) =
        r.Outcomes
        |> Seq.filter (fun o -> o.Mode = RunMode.Fresh)
        |> Seq.map (fun o -> o.Id, o)
        |> Map.ofSeq

    let selectedRun =
        hostWith FreshTests.Selected prepared prepared.Generation.NextId assembly

    let selected = fresh selectedRun

    let all =
        fresh (hostWith FreshTests.All prepared prepared.Generation.NextId assembly)

    Assert.NotEmpty selected
    Assert.True(selectedRun.FreshUnits > 0)
    Assert.Equal<int list>(Map.keys all |> List.ofSeq, Map.keys selected |> List.ofSeq)

    for KeyValue(id, o) in selected do
        Assert.Equal(all[id].Status, o.Status)
        Assert.True(o.Selected.HasValue && o.Selected.Value < selectedRun.Tests, $"#{id}: {o.Note}")
        Assert.False(all[id].Selected.HasValue, $"#{id} was selected under All: {all[id].Note}")

/// Every file under `root` outside Instar's folder, with its content's hash.
let private snapshot (root: string) =
    Directory.GetFiles(root, "*", SearchOption.AllDirectories)
    |> Array.map (fun f -> Path.GetRelativePath(root, f))
    |> Array.filter (fun f -> not (f.StartsWith(".instar" + string Path.DirectorySeparatorChar)))
    |> Array.sort
    |> Array.map (fun f -> f, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(root, f)))))
    |> List.ofArray

[<Fact>]
let ``instar run on EdgeCasesPaket: PoC 2's verdicts, the reports, and nothing changed outside .instar`` () =
    skipWhenAsked ()
    let root = copySuite "EdgeCasesPaket"
    restoreTools root

    // A developer's checkout has been restored: on a fresh one, any restore, Instar's included, has Paket write its
    // own paket-files/ (git ignores it).
    let code, output = dotnet root [ "paket"; "restore" ]
    Assert.True((code = 0), output)
    let before = snapshot root
    use out = new StringWriter()
    use err = new StringWriter()
    let code = Instar.Cli.CommandLine.runIn root out err [| "run" |]
    let console = $"{out}\n{err}"
    Assert.True((code = Instar.Cli.ExitCode.Success), console)
    Assert.Contains("Mutation score: ", console)

    let run =
        Assert.Single(Directory.GetDirectories(Path.Combine(root, ".instar", "runs")))

    for file in [ "mutation-report.json"; "mutation-report.html"; "instar.log" ] do
        Assert.True(File.Exists(Path.Combine(run, file)), file)

    let json = Path.Combine(run, "mutation-report.json")
    Assert.Empty(schema.Value.Validate(File.ReadAllText json) |> Seq.map string)
    let text = score root json

    for label, count in paketScores do
        Assert.True((scorecard text).TryFind label = Some count, $"{label}: expected {count}\n\n{text}\n\n{console}")

    Assert.Equal<(string * string) list>(before, snapshot root)

    // M1 exit criterion 4: a score below `break` fails the run with exit code 1. The suite scores 60%.
    File.WriteAllText(Path.Combine(root, "strict.json"), """{ "thresholds": { "high": 90, "low": 70, "break": 61 } }""")
    use strictOut = new StringWriter()
    use strictErr = new StringWriter()

    let strict =
        Instar.Cli.CommandLine.runIn root strictOut strictErr [| "run"; "--config"; "strict.json" |]

    Assert.True((strict = Instar.Cli.ExitCode.BelowThreshold), $"{strictOut}\n{strictErr}")
    Assert.Contains("The score is below the break threshold, 61%: the run fails.", strictOut.ToString())

[<Fact>]
let ``scorecard rows are read with either line ending`` () =
    let text =
        "## Summary\n\n| Metric | Count |\n|---|---|\n| Marked sites | 170 |\n| False kills | 0 |\n"

    for t in [ text; text.Replace("\n", "\r\n") ] do
        Assert.Equal<Map<string, int>>(Map [ "Marked sites", 170; "False kills", 0 ], scorecard t)
