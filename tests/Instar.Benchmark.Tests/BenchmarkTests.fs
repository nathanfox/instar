module Instar.Benchmark.Tests.BenchmarkTests

open System
open System.Diagnostics
open System.IO
open System.Security.Cryptography
open System.Text.Json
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
    Assert.Equal(mutants, Metrics.total (Metrics.ofReport run.Report))
    Assert.Contains($"app.report = {Json.script run.Report};", File.ReadAllText run.Written.Html)

/// The expected scorecard, and zero for the rows compare.fsx added since PoC 2's: PoC 2's
/// (poc/typed-schemata/results/20261207-151627), with M6's mutators and their markers added.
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
let ``EdgeCases: all five frameworks' verdicts are PoC 2's, with M6's mutators added`` () =
    skipWhenAsked ()
    let run = run edgeCases.Value
    save "EdgeCases" run

    assertScores
        [
            // M6 T2 (Numeric): 13 marked lines more, 12 of them sites, 34 mutants, 2 missed sites covered.
            // M6 T3 (Empty): 3 mutants on marked lines, the 3 missed sites they cover.
            // M6 T4 (List): 8 mutants on 4 marked lines, 2 of them missed sites.
            // M6 T5 (Format): 6 mutants on 6 marked lines, 2 of them missed sites.
            // M6 T6 (operators as values): 4 marked lines more, each a site, 9 mutants; the missed site, `(+)` on a
            // type without `-`, marked as one where no mutant is right.
            // M6 T7 (StringMethod): 6 mutants on 4 marked lines, 3 of them the last missed sites; 1 equivalent.
            "Marked sites", 187
            "Sites that should get a mutant", 177
            "...of which got none (missed sites)", 0
            "Mutants reported", 297
            "Correct verdicts", 279
            "Equivalent mutants (survived, as expected)", 12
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

    assertReport 297 run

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

/// A status as the acceptance checks compare it: Killed, Timeout and RuntimeError all mean detected. On a busy machine a
/// mutant that overflows the stack can reach its time limit before the process has died (CI, 2026-12-14).
let private verdict =
    function
    | MutantStatus.Timeout
    | MutantStatus.RuntimeError -> MutantStatus.Killed
    | other -> other

let private verdicts (r: ProjectResult) =
    r.Outcomes |> Seq.map (fun o -> o.Id, verdict o.Status) |> Map.ofSeq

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
        hostWith FreshTests.Selected 1 prepared prepared.Generation.NextId assembly

    let selected = fresh selectedRun

    let all =
        fresh (hostWith FreshTests.All 1 prepared prepared.Generation.NextId assembly)

    Assert.NotEmpty selected
    Assert.True(selectedRun.FreshUnits > 0)
    Assert.Equal<int list>(Map.keys all |> List.ofSeq, Map.keys selected |> List.ofSeq)

    for KeyValue(id, o) in selected do
        Assert.Equal(verdict all[id].Status, verdict o.Status)
        Assert.True(o.Selected.HasValue && o.Selected.Value < selectedRun.Tests, $"#{id}: {o.Note}")
        Assert.False(all[id].Selected.HasValue, $"#{id} was selected under All: {all[id].Note}")

[<Fact>]
let ``the class-first per-test map finds the same tests and verdicts as each test alone, on every framework with fixed inputs``
    ()
    =
    skipWhenAsked ()
    // M2 T8: a changed-code run's few mutants map their tests group first, running alone only the tests of groups that
    // reach them. Not FsCheck's, whose inputs change each run.
    let prepared = edgeCases.Value

    for assembly in
        prepared.Assemblies
        |> List.filter (fun a -> not (a.EndsWith "EdgeCases.Tests.FsCheck.dll")) do
        let full = host prepared prepared.Generation.NextId assembly

        let warm =
            full.Outcomes
            |> Seq.filter (fun o -> o.Mode = RunMode.Warm)
            |> Seq.map _.Id
            |> List.ofSeq

        // Four spread across the file order, so they fall in different groups.
        let few =
            [ 0..3 ] |> List.map (fun i -> warm[i * (warm.Length - 1) / 3]) |> List.distinct

        let run testMap =
            hostMapping testMap 1 prepared prepared.Generation.NextId few assembly

        let alone = run TestMap.PerTest
        let classFirst = run TestMap.ClassFirst
        let name = Path.GetFileName assembly
        Assert.True(classFirst.TestMapGroups > 0, $"{name}: no groups run first")
        Assert.Equal(0, alone.TestMapGroups)

        for id in few do
            let status (r: ProjectResult) =
                r.Outcomes |> Seq.find (fun o -> o.Id = id) |> _.Status

            let tests (r: ProjectResult) =
                r.TestsReaching.TryGetValue id
                |> function
                    | true, t -> List.ofSeq t
                    | _ -> []

            Assert.Equal(verdict (status alone), verdict (status classFirst))

            Assert.True(
                tests alone = tests classFirst,
                $"{name} #{id}: alone {tests alone}, class first {tests classFirst}"
            )

[<Fact>]
let ``a test project that reaches none of the mutants stops the warm server started beside its coverage run`` () =
    skipWhenAsked ()
    // M2 T8: the warm server starts before coverage says whether it's needed.
    let prepared = edgeCases.Value

    let assembly =
        prepared.Assemblies
        |> List.find (fun a -> a.EndsWith "EdgeCases.Tests.XunitV3.dll")

    let full = host prepared prepared.Generation.NextId assembly

    let unreached =
        full.Outcomes
        |> Seq.filter (fun o -> o.Status = MutantStatus.NoCoverage)
        |> Seq.map _.Id
        |> Seq.truncate 3
        |> List.ofSeq

    Assert.NotEmpty unreached

    // One test process at a time (the start waits for the coverage run), and four (they overlap).
    for processes in [ 1; 4 ] do
        let r =
            hostMapping TestMap.Auto processes prepared prepared.Generation.NextId unreached assembly

        Assert.Equal(0, r.Tests)
        Assert.All(r.Outcomes, (fun o -> Assert.Equal(MutantStatus.NoCoverage, o.Status)))

[<Fact>]
let ``several warm servers and fresh workers give the serial run's verdicts, on every framework with fixed inputs`` () =
    skipWhenAsked ()
    // M2 T6 (decision D8): mutants spread across warm servers and fresh processes, four at a time.
    let prepared = edgeCases.Value

    // Not FsCheck's: its properties draw new inputs each run, so a mutant only some inputs kill (a boundary such as
    // `n >= 0` for `n > 0`, killed when 0 is drawn) gets either verdict, serially too (seen 2 times in 13).
    for assembly in
        prepared.Assemblies
        |> List.filter (fun a -> not (a.EndsWith "EdgeCases.Tests.FsCheck.dll")) do
        let serial = hostWith FreshTests.Auto 1 prepared prepared.Generation.NextId assembly

        let spread = hostWith FreshTests.Auto 4 prepared prepared.Generation.NextId assembly

        let notes (r: ProjectResult) =
            r.Outcomes |> Seq.map (fun o -> o.Id, o) |> Map.ofSeq

        let differing =
            [
                for KeyValue(id, s) in notes serial do
                    match (notes spread).TryFind id with
                    | Some p when verdict p.Status = verdict s.Status -> ()
                    | Some p -> $"#{id}: serial {s.Status} ({s.Mode}: {s.Note}); spread {p.Status} ({p.Mode}: {p.Note})"
                    | None -> $"#{id}: not in the spread run"
            ]

        Assert.True(differing.IsEmpty, $"{Path.GetFileName assembly}:\n" + String.concat "\n" differing)
        Assert.Equal<Map<int, MutantStatus>>(verdicts serial, verdicts spread)
        Assert.Equal(1, serial.WarmServers)

[<Fact>]
let ``stopping at the first failure gives the verdicts of running every test, on every framework with fixed inputs``
    ()
    =
    skipWhenAsked ()
    // M2 T5 (decision D4). Not FsCheck's, whose inputs change each run.
    let prepared = edgeCases.Value

    for assembly in
        prepared.Assemblies
        |> List.filter (fun a -> not (a.EndsWith "EdgeCases.Tests.FsCheck.dll")) do
        let name = Path.GetFileName assembly
        let stopping = host prepared prepared.Generation.NextId assembly
        let toTheEnd = hostToTheEnd prepared prepared.Generation.NextId assembly
        Assert.Equal<Map<int, MutantStatus>>(verdicts toTheEnd, verdicts stopping)

        for o in stopping.Outcomes do
            let failure = o.Status = MutantStatus.Killed && o.Mode <> RunMode.Cold

            Assert.True(
                (failure = not (isNull o.KilledBy)),
                $"{name} #{o.Id}: {o.Status}, killed by {o.KilledBy}: {o.Note}"
            )

        // NUnit stops by itself, however quick the tests. The others are cancelled once a failure is reported, which
        // these suites mostly finish before (the host's tests cover slower ones).
        if assembly.EndsWith "EdgeCases.Tests.NUnit.dll" then
            Assert.Contains(stopping.Outcomes, (fun o -> o.Note.Contains "stopped at the first failure"))

        // No run needed a restart for being stopped.
        Assert.DoesNotContain(stopping.Outcomes, (fun o -> not (isNull o.KilledBy) && o.Note.Contains "; then "))

[<Fact>]
let ``a run with memory for less than one test process ends, with the same verdicts`` () =
    skipWhenAsked ()
    // M2 T4 (VM session 10): runs wait for memory that warm servers hold; none may wait for ever. xUnit v3's suite has
    // warm and once-per-process mutants.
    let prepared = edgeCases.Value

    let assembly =
        prepared.Assemblies
        |> List.find (fun a -> a.EndsWith "EdgeCases.Tests.XunitV3.dll")

    let serial = host prepared prepared.Generation.NextId assembly
    let tight = hostWithin 1L 4 prepared prepared.Generation.NextId assembly
    Assert.Equal<Map<int, MutantStatus>>(verdicts serial, verdicts tight)
    Assert.Contains(tight.Outcomes, (fun o -> o.Mode = RunMode.Fresh))
    // Only the first server, which a project can't do without, goes over the budget.
    Assert.Equal(1, tight.WarmServers)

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
    let code = Instar.Cli.CommandLine.runIn root out err [| "run"; "--full" |]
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
        Instar.Cli.CommandLine.runIn root strictOut strictErr [| "run"; "--full"; "--config"; "strict.json" |]

    Assert.True((strict = Instar.Cli.ExitCode.BelowThreshold), $"{strictOut}\n{strictErr}")
    Assert.Contains("The score is below the break threshold, 61%: the run fails.", strictOut.ToString())

/// Runs git in `root` with a fixed identity (the machine's config may have none), and fails the test if git does.
let private git (root: string) (arguments: string list) =
    let info =
        ProcessStartInfo("git", arguments, WorkingDirectory = root, RedirectStandardError = true)

    for name, value in
        [
            "GIT_AUTHOR_NAME", "test"
            "GIT_AUTHOR_EMAIL", "test@example.com"
            "GIT_COMMITTER_NAME", "test"
            "GIT_COMMITTER_EMAIL", "test@example.com"
        ] do
        info.Environment[name] <- value

    use p = Process.Start info
    let error = p.StandardError.ReadToEnd()
    p.WaitForExit()
    Assert.True((p.ExitCode = 0), $"""git {String.concat " " arguments}: {error}""")

/// The start lines of a report's mutants.
let private mutantLines (json: string) =
    use doc = JsonDocument.Parse(File.ReadAllText json)

    [
        for file in doc.RootElement.GetProperty("files").EnumerateObject() do
            for m in file.Value.GetProperty("mutants").EnumerateArray() ->
                m.GetProperty("location").GetProperty("start").GetProperty("line").GetInt32()
    ]

[<Fact>]
let ``instar run mutates the code changed since main, and nothing when nothing changed`` () =
    skipWhenAsked ()
    // M2 T8 (decision D5) on the Paket suite in a new repository: changed code is the default scope.
    let root = copySuite "EdgeCasesPaket"
    restoreTools root
    let code, output = dotnet root [ "paket"; "restore" ]
    Assert.True((code = 0), output)
    File.WriteAllText(Path.Combine(root, ".gitignore"), "bin/\nobj/\n.instar/\n")
    git root [ "init"; "--quiet"; "--initial-branch=main" ]
    git root [ "add"; "." ]
    git root [ "-c"; "commit.gpgsign=false"; "commit"; "--quiet"; "-m"; "suite" ]

    let run (arguments: string array) =
        use out = new StringWriter()
        use err = new StringWriter()
        let code = Instar.Cli.CommandLine.runIn root out err arguments
        code, $"{out}\n{err}"

    // Nothing changed: said, and nothing built or run.
    let code, console = run [| "run" |]
    Assert.True((code = Instar.Cli.ExitCode.Success), console)
    Assert.Contains("Nothing to mutate", console)
    Assert.DoesNotContain("Instrumented build", console)

    // One line of one function changed: only that function's mutants.
    let stock = Path.Combine(root, "src", "Inventory", "Stock.fs")
    let lines = File.ReadAllLines stock
    let restock = Array.findIndex (fun (l: string) -> l.StartsWith "let restock") lines
    // That line only, keeping the file's own line ends: WriteAllLines would write the system's (CRLF on Windows), and
    // git would then see every line changed.
    let text = File.ReadAllText stock
    let at = text.IndexOf lines[restock]
    File.WriteAllText(stock, text.Insert(at + lines[restock].Length, " // changed"))

    let code, console = run [| "run" |]
    Assert.True((code = Instar.Cli.ExitCode.Success), console)
    Assert.Contains("Scope: the code changed since main", console)
    Assert.Contains("The score covers the code changed since main", console)

    let report (index: int) =
        Directory.GetDirectories(Path.Combine(root, ".instar", "runs"))
        |> Array.sort
        |> fun runs -> Path.Combine(runs[index], "mutation-report.json")

    let changedRun = mutantLines (report 1)
    Assert.NotEmpty changedRun
    Assert.All(changedRun, fun line -> Assert.Equal(restock + 1, line))

    // --full: everything again.
    let code, console = run [| "run"; "--full" |]
    Assert.True((code = Instar.Cli.ExitCode.Success), console)
    Assert.DoesNotContain("Scope:", console)
    Assert.True((mutantLines (report 2)).Length > changedRun.Length)

    // A source-file pattern that matches nothing is a mistake, not a run with nothing to test.
    let code, console = run [| "run"; "--mutate"; "src/Inventry/**" |]
    Assert.True((code = Instar.Cli.ExitCode.CannotRun), console)
    Assert.Contains("mutate: \"src/Inventry/**\" matches no source file", console)

[<Fact>]
let ``scorecard rows are read with either line ending`` () =
    let text =
        "## Summary\n\n| Metric | Count |\n|---|---|\n| Marked sites | 170 |\n| False kills | 0 |\n"

    for t in [ text; text.Replace("\n", "\r\n") ] do
        Assert.Equal<Map<string, int>>(Map [ "Marked sites", 170; "False kills", 0 ], scorecard t)
