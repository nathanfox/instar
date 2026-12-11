# M1: The F# engine as a product

- **Date:** 2026-12-10
- **Status:** decisions settled 2026-12-10 (all recommendations accepted); T1–T7 done
- **Parent:** [product plan §5](../product-plan.md#5-milestones), milestone M1 (size L)
- **Goal:** `instar run` mutation-tests F# projects end to end: it loads the projects, generates typed mutant
  schemata, builds them once with rollback, runs the tests warm with per-test selection, and writes a Stryker-schema
  JSON report, an HTML report and a console summary. The PoC 2 generator and PoC 1 host become tested libraries,
  configured by `instar.json` and the command line.
- **Inherits from M0:** the [carried-forward list](m0-foundations.md#to-m1), each item placed in a task below.

## Exit criteria

From the product plan, made checkable:

1. **Benchmark.** `instar run`, installed as a dotnet tool, on `bench/EdgeCases` and `bench/EdgeCasesPaket`, scored
   by `tools/compare/compare.fsx`: at least 92% of the sites that should get a mutant get one (PoC 2: 149 of 162,
   and 3 of 3); no false kills; no false survivors; every `none` and `dropped` marker rule met. In CI on Linux,
   Windows and macOS.
2. **Both SDKs.** Criterion 1 holds when the benchmark is built with SDK 10 and with SDK 11: generated code compiles
   with the user's compiler, not only Instar's.
3. **Acceptance.** Argu and FsToolkit, run with the installed tool, match `acceptance/*/expected-verdicts.tsv` under
   the rule in [acceptance/README.md](../../acceptance/README.md#how-m1-and-m2-will-run-the-suite): the same mutants,
   each in the same class.
4. **Reports.** The JSON report validates against the mutation-testing report schema. The HTML report opens offline.
   The console summary shows the score, and exit code 1 signals a score below the configured `break` threshold.
5. **The user's tree is left alone.** Instar's own steps (restore, project loading, generation, builds) change
   nothing outside its output folder: `git status` is unchanged, and no file under any `bin/` or `obj/` changes. A
   plain `dotnet build` followed by the tests then behaves as if Instar had never run. (A test suite may change files
   by itself, as FSharpLint's functional tests do when they evaluate fixture projects; plain `dotnet test` does the
   same, and Instar reports it rather than prevents it.)

## Decisions

**Settled by the owner on 2026-12-10: every decision takes the recommended option.** The options considered are
kept below as the record. Facts were checked on 2026-12-10.

### D1. New mutators: in M1 or after?

The plan's §6.1 lists six mutator groups that would cover the benchmark's 13 missed sites, but assigns them to no
milestone. M1's exit criterion is PoC 2's level, which the existing mutators already reach.

| Option | For | Against |
|---|---|---|
| **A. M1 ports PoC 2's mutators unchanged, behind a registry with on/off configuration. §6.1 becomes its own milestone after M1, alongside M2–M4** (recommended) | M1 stays a port, so any verdict change against the PoC is a bug, not a new mutator's effect. Each new mutator lands on a stable engine, with its benchmark markers | v0.1's mutator list grows later |
| B. Add the §6.1 mutators in M1 | One milestone for the engine | M1 is already the largest milestone, and acceptance verdicts would shift for two reasons at once |

With A, the product plan gets a new milestone for the mutators (size M): added as M6.

### D2. Where the instrumented build writes its output

The PoCs built the instrumented code in place, into the user's own `bin/` and `obj/`. In a scratch clone that was
fine. In a user's working tree it isn't: their next incremental build can see up-to-date outputs and keep the
mutated assemblies.

| Option | For | Against |
|---|---|---|
| **A. Redirect all build output into Instar's folder** (`dotnet build --artifacts-path .instar/build`, restore included), and find the test assemblies by asking MSBuild for `TargetPath` rather than assuming `bin/Debug/...` (recommended) | The user's `bin/` and `obj/` are never touched; no clean-up step to forget | Repositories that set their own output paths may not follow the redirect; needs a spike (T2) on the benchmark and all four acceptance repositories |
| B. Build in place, then rebuild the plain code at the end | Exactly what the PoCs proved | A crash or Ctrl+C leaves mutated binaries behind; costs a second full build |
| C. Copy the repository to a temporary folder and build there | Complete isolation | Copying large repositories; paths in reports and errors need mapping back; git-based versioning (MinVer, SourceLink) needs `.git` too |

If the spike shows A can't work for some repositories, the fallback is B for those, with the clean-up run from a
`finally` and a marker file so the next run repairs an interrupted one.

### D3. How the runtime switch reaches the user's build

The PoCs added `Instar.MutantControl.dll` to each project as a `Reference` with a `HintPath`, through the injected
targets file. No package restore was involved.

| Option | For | Against |
|---|---|---|
| **A. Ship the DLL inside the tool package and reference it by path, as the PoCs did. Stop packing `Instar.MutantControl` as a separate package** (recommended) | Works offline; the switch always matches the tool's version; nothing extra to publish or restore | Revises M0 decision D5 (the second package) |
| B. Publish `Instar.MutantControl` and add it as a `PackageReference` | The conventional NuGet route | Needs network access and a restore of the user's projects; the tool and the package can drift apart |

### D4. Configuration: `instar.json` and project discovery

| Question | Recommendation |
|---|---|
| Precedence | Command line over `instar.json` over defaults. `instar.json` is looked for in the current folder |
| Which projects are tests | Projects in the solution that are Microsoft.Testing.Platform test applications |
| Which projects are mutated | F# projects those test projects reference directly, excluding test projects |
| Overrides | `mutate` and `tests` lists (paths or globs), for repositories where discovery guesses wrong. The acceptance manifests list both explicitly |
| Other v1 settings | `targetFramework` (for multi-targeted libraries, as FsToolkit and FSharpLint needed), `mutators` (on/off by name), `thresholds` (`high`, `low`, `break`, as in Stryker), `timeouts`, `output` |
| Unknown keys | An error that names the key, so a typo can't silently change a run |
| Schema | A JSON Schema shipped with the tool, so editors can complete and check the file |

### D5. What `instar run` does by default in M1

- **Scope:** every mutant in the mutated projects. The plan's default of "changed code only" needs `--since`, which
  is M2's. M2 changes the default, before any release.
- **Output:** `.instar/` in the solution folder: `.instar/build/` (D2), `.instar/runs/<timestamp>/` with the reports
  and logs, and a `.instar/.gitignore` containing `*`, so the folder is never committed by accident.
- **Exit codes:** 0 and 2 as now; 1 when the score is below `thresholds.break`; a new **4** when the run can't
  produce verdicts: the build fails even after rollback, the baseline tests fail, or a framework can't run warm (NUnit
  3.14).
- **Options in M1:** `--config`, `--project` (mutate only this project), `--tests`, `--target-framework`,
  `--output`, `--sample <n>` and `--seed` (kept from the PoC host, labelled as a sample in the report), `--verbose`.

### D6. The HTML report

The HTML view is [`mutation-testing-elements`](https://github.com/stryker-mutator/mutation-testing-elements), a
web component (3.9.0, Apache-2.0, released 2026-07-27).

| Option | For | Against |
|---|---|---|
| **A. Vendor the pinned bundle in the repository with its licence, and inline it into each report** (recommended) | One self-contained file that opens offline; Stryker.NET does the same | Each report carries the bundle (a few hundred KB) |
| B. Load it from a CDN | Small files | Needs network access, and tells a third party when a report is opened |

The licence and notice ship in the tool package and are linked from the report (product plan §8).

### D7. CI in M1

| Change | When it runs | Cost estimate |
|---|---|---|
| Benchmark job: install the tool, run it on both fixtures, score with `compare.fsx`, fail below the criteria | Linux on every push; Windows and macOS in the nightly and on demand | The PoC 2 benchmark took about 45 s; with builds, about 3 min a run |
| SDK 11 leg: build and run the benchmark with SDK 11 (overriding `global.json`) | Linux, on every push | About 3 min |
| Acceptance (Argu, FsToolkit) | Not in CI (D8) | — |

**Recommended** as above. A push would then cost about 8 Linux minutes instead of 2, and a full nightly about 50
instead of 30. With nightlies only on days `main` changes, that fits the Free plan's 2,000 minutes a month for a
side project. The numbers get remeasured once the jobs exist.

### D8. Where M1's acceptance runs happen

The product plan left acceptance hardware open until M1. M1 needs only Argu and FsToolkit; the long runs (FSharpx,
FSharpLint) are M2's.

**Recommended:** run Argu and FsToolkit on this laptop, which is the same platform as the trial's reference runs,
so "identical verdicts" compares like with like. They're short: in the trial, Argu's mutants took about 5 minutes and
FsToolkit's about 15, so each run happens separately, with a pause, and only with the owner's go-ahead. The
long-run hardware (the AKS cluster or a cloud VM) is decided at M2's start, when it's first needed.

## Tasks

Each task gets a `/code-review` of its diff before it's committed, and M1 ends with a review of the whole milestone
(the working pattern agreed at M0's close).

| # | Task | Needs | Done when |
|---|---|---|---|
| T1 | **Compiler-service spike:** FSharp.Compiler.Service 43.14.102 with Ionide.ProjInfo 0.76.0, whose FCS adapter was built against 43.13.404. Load and type-check the six targets (the benchmark's two suites and the four acceptance repositories) | — | All load and type-check; or the incompatibility is understood and a workaround chosen (such as building the FCS project options without the adapter) |
| T2 | **Build-isolation spike** (D2): the instrumented build with redirected output, on the six targets (the benchmark's two suites and the four acceptance repositories); test assemblies found through MSBuild | D2 | Each builds and tests with redirected output, and the user's `bin/` and `obj/` stay untouched; or the fallback is chosen per repository |
| T3 | **Configuration** (`Instar.Config`): the `instar.json` model, parsing with errors that name the key and line, the JSON Schema, discovery, and precedence with the command line; `run`'s options in Argu, with per-command help | D4, D5 | Unit tests for parsing, errors, discovery and precedence; `instar run --help` shows `run`'s own options |
| T4 | **Generator: analysis** (`Instar.FSharp.Generator`): port PoC 2's site picking and typed-tree filtering into modules, with the trial's fixes (skip compiler-generated members and resumable code, a node budget per declaration, the target framework option) and a mutator registry | T1, D1 | Unit tests per mutator and per filter on small F# sources: sites found, and sites refused (strings, units of measure, `open Checked`, format strings, literals that aren't expressions) |
| T5 | **Generator: rendering and rollback:** splicing (operators, switches, the `Seq` lambda, conditions), the generated operator module, and mapping compile errors back to sites. Also from T4's review: a site in a local function inside an `inline` function is inlined into callers too, but carries neither the generic flag nor the inline function's name that rollback matches errors against; fix both together | T4 | Snapshot tests of rendered code; rollback tests using the compile errors the PoC met, including FS3569 from `[<TailCall>]` |
| T6 | **Build orchestration** (`Instar.Build`): the injected targets file (shipped inside the tool), the switch reference (D3; also stop packing `Instar.MutantControl` separately), the instrumented build with rollback rounds, and timing of the plain and instrumented builds. The plain build comes before analysis, which reads referenced projects' assemblies (T4). Check FS3569 rollback with the real compiler: the compiler service doesn't run the tail call check (T5) | T2, T5, D3 | The benchmark fixtures build instrumented with redirected output; a forced compile error rolls back one site and the rebuild succeeds |
| T7 | **Test host** (`Instar.Host`): port PoC 1's warm MTP host (server mode, per-test selection by uid or display name, the coverage pass and once-per-process detection, cold runs, restarts, timeouts, the foreign-failure guard, NUnit 3.14 refusal). Processes are only ever killed through the handle that started them. Includes M0's carried items: framework-name filtering in `MutantControl`, checked against every framework in the benchmark, and the guard against bad control inputs (reject a run whose mutant never executed) | T6 | Integration tests on the benchmark's test projects (xUnit v3, NUnit, MSTest, Expecto, and FsCheck through xUnit v3) pass on all three OSes |
| T8 | **Reports** (`Instar.Report`): the schema v2 model and JSON writer, the HTML report with the vendored bundle (D6), the console summary, thresholds and exit code 1 | D5, D6 | The JSON validates against the report schema in a test; the HTML renders offline; threshold tests |
| T9 | **`instar run`:** wire discovery, generation, build, host and reports together; progress output; the `.instar/` layout; exit codes 1 and 4; remove the placeholders. Package the tool with the generator's dependencies. From T7's first CI run: project loading brings the SDK's MSBuild into Instar's process, so Instar must run on the runtime of the SDK the repository selects (SDK 11's MSBuild needs .NET 11): likely `RollForward=LatestMajor` instead of M0 D3's `Major`, checked by T10's SDK 11 leg. Sampling (`--sample`) across test projects needs coverage first | T3, T6, T7, T8 | Running the installed tool on `bench/EdgeCases` writes all three reports; exit-criterion 5 checked on it |
| T10 | **Benchmark in CI** (D7): a script that runs the installed tool on both fixtures and scores the result; the benchmark job; the SDK 11 leg. This is also the first rescore since the trial's generator changes | T9, D7 | Exit criteria 1 and 2 met in CI |
| T11 | **Acceptance runner and runs** (D8): a script that reads `acceptance/<repo>/repo.json`, clones and pins, applies the patch, prepares, runs the installed tool, and compares with `expected-verdicts.tsv` by mutant key and class. Then the Argu and FsToolkit runs | T9, D8 | Exit criterion 3 met; differences, if any, explained in this document |
| T11b | **Fix: sites in a class's `let` functions.** PoC 2's typed walk skips compiler-generated members, and the compiler marks a class's `let` functions as generated, so their code gets no sites (found in T4). Skip only the structural `Equals`, `GetHashCode` and `CompareTo`, which the skip was for. Comes after T11 so the port is first proved identical to the PoC | T11 | T4 measured the effect: 37 more mutants on the acceptance repositories (Argu +10, FSharpx.Collections +21, FSharpLint +6), none removed, the benchmark unchanged. Its pinning test expects the sites; the new mutants are run and listed in this document, apart from the trial comparison |
| T12 | **Close M1:** whole-milestone review; README usage section; CONTRIBUTING updates; this document's results and what M2 inherits | T1–T11b | Exit criteria 1–5 checked and recorded |

T1 and T2 come first because their results can change the design: a dead end in either changes T4–T6.

## Not in M1

- The §6.1 mutators (D1).
- `--since`, `instar estimate`, `--budget`, `--parallel`, cost hotspots, and better once-per-process selection (M2).
- Merging Stryker.NET reports (M3); AI ranking (M4); `instar doctor` (M5).
- The long acceptance runs, FSharpx and FSharpLint (M2), and their hardware (D8).
- A VSTest fallback (v0.2), and publishing to NuGet.

## Risks

| Risk | Mitigation |
|---|---|
| FCS 43.14.102 and Ionide.ProjInfo 0.76.0 don't work together | **Retired by T1:** they work together on all six targets |
| The FCS move changes which sites are found | T1 found identical output on all six targets; the benchmark (T10) and acceptance (T11) still check the full pipeline |
| Redirected output doesn't work for some repositories | **Retired by T2** for the six targets. Repositories that set their own output paths, or have two projects with the same name, remain possible: T6 detects the second and reports the first |
| Windows behaves differently (processes, file locks, paths) | The host's integration tests and the benchmark run on Windows in CI |
| Verdicts drift from the trial for reasons other than bugs (timing, machine load) | The class-based comparison tolerates Killed↔Timeout; any other difference gets explained before the criterion counts as met |
| Laptop heat during acceptance runs | Two short runs, separately, with pauses, and only with the owner's go-ahead (D8) |

## Progress

| Task | Status | Notes |
|---|---|---|
| T1 | Done 2026-12-10 | Spike [`spikes/fcs-43.14/`](../../spikes/fcs-43.14/): the PoC 2 generator's source, unchanged, built against FCS 43.14.102 and FSharp.Core 11.0.102 with Ionide.ProjInfo(.FCS) 0.76.0. It compiles with no warnings, so no FCS API the PoC uses changed. Run next to the PoC's own FCS 43.13.404 build on the six targets (the benchmark's two suites and the four acceptance repositories) by `spikes/fcs-43.14/run.sh` (results in `results.md` there), it loads and type-checks every project with 0 errors and generates byte-identical output (path-normalized): EdgeCases 231 mutants, EdgeCasesPaket 5, Argu 559, FsToolkit 609, FSharpx 3,602, FSharpLint 2,200. Run-time versions checked from the loaded DLLs. So the adapter works with 43.14.102, and the FCS move changes no sites or rendering on these targets. Not covered: compiling the generated code (T6, T10) and SDK 11's MSBuild (T10) |
| T2 | Done 2026-12-10 | Spike [`spikes/build-isolation/`](../../spikes/build-isolation/) ([results](../../spikes/build-isolation/results.md)): D2's option A works on all six targets. With `-p:ArtifactsPath=<repo>/.instar/build` on restore, project loading and build, every target built instrumented (EdgeCases with its one known rollback), every test assembly was found through MSBuild under `.instar/build` and passed with no mutant active (trial counts), and Instar's steps changed nothing in the repository outside `.instar/` (247 to 6,251 entries per target, folders and ignored files included), with `git status` unchanged. No fallback needed. Rules for T6: restore into the artifacts folder before loading; pass `ArtifactsPath` to the project loader; ask for `TargetPath` per framework when a project uses `<TargetFrameworks>`; detect two projects with the same name (artifacts folders are keyed by name). FSharpLint's functional tests change two fixture `obj/` files themselves (exit criterion 5 reworded). Open for T6: FSharpLint built with no rollback here, where the trial needed one (FS3569 stayed a warning), likely because the trial built through a solution file |
| T3 | Done 2026-12-10 | `Instar.Config`: a JSON reader that keeps line and column (in characters) for every value, allows comments and trailing commas, and records duplicate keys; `instar.json` binding that reports every problem as `file(line,col): message`, suggesting the key or mutator a typo meant; merging with command line over file over defaults, then cross-checks (`break ≤ low ≤ high`, naming defaults; `--seed` needs `--sample`; no blank values); path patterns (`*`, `**`, `?`) that carry their own base (the file's folder for file values, the working directory for command-line ones) and are normalized (`./`, `..`, absolute paths); discovery as rules over project facts (MSBuild reads the facts in T9); an unreadable file reported, not thrown; and the JSON Schema, embedded, with tests that it lists exactly the parser's keys and the code's defaults (writing it out for editors is T9's). `instar run` is an Argu subcommand with D5's options and its own `--help`; it validates the configuration (exit 2 on problems) and otherwise still reports not implemented. The generator project names PoC 2's eleven mutators, checked against all 7,206 mutants T1 generated. Code review: 9 findings, all fixed (command-line paths had resolved from the configuration file's folder; `./` and absolute patterns never matched). 94 tests in all; six hand-made breakages each caught |
| T4 | Done 2026-12-11 | `Instar.FSharp.Generator`: PoC 2's analysis split into modules: the mutator registry (names, descriptions and replacement tables), source text and ranges, the typed index (with the node budget per declaration and the compiler-generated skip), operand-type filters, syntax context (quotations, `[<Literal>]`, `open Checked`, resumable code, enclosing binding), and site discovery. Sites are now data (a kind, a span, mutants, the enclosing binding, the generic flag) rather than PoC 2's rendering closures, and every refused site records why. Mutators can be switched off by name. Project loading takes global properties (`ArtifactsPath`) and a framework per project. Analysis reads referenced projects' built assemblies rather than type-checking them from their loaded options: MSBuild passes a requested framework on to referenced projects that may not target it, while the requested project's own references resolve correctly. So referenced projects must be built before analysis: T6 runs the plain build first. **Parity:** [`tools/poc-parity/`](../../tools/poc-parity/) runs PoC 2's generator and the port on the six targets and compares every site (kind, enclosing binding, generic flag, each mutant's span, mutator, replacement and original) in order: identical on all six (EdgeCases 204 sites and 231 mutants, EdgeCasesPaket 4 and 5, Argu 525 and 559, FsToolkit 602 and 609, FSharpx.Collections 3,246 and 3,602, FSharpLint 2,152 and 2,200). **Found:** the trial's compiler-generated skip also drops a class's `let` functions (37 mutants on the acceptance repositories), kept for parity and scheduled as T11b. Also, attribute arguments and enum values never reach the literal checks (the syntax walk doesn't visit them), so that refusal is named for what it checks. Code review: 10 findings. Fixed: an `obj` folder above the repository root rejected every file; a requested path in another case wasn't matched on macOS and Windows; a file-system root matched nothing; the framework leak above; three of PoC 2's own gaps (a `when` guard inside resumable code was still negated; `open X.Checked` counted for any module named `Checked`, and for code before the `open`), none of which changes a site on the six targets (rerun); and two nits in the parity tool and an unused table. Moved to T5: the inline-function gap above (fixing only the flag changed 43 sites' flags and no mutants, but doesn't help rollback alone). Not a problem: `#line` directives don't move the compiler service's ranges (pinned by a test). 47 unit tests: each mutator, each filter (strings, units of measure, user types, `open Checked`, shadowed and foreign operators, named arguments, format strings, `[<Literal>]`, quotations, resumable code, the node budget, union cases), dedupe, and building and loading a multi-targeted fixture (with a single-targeted reference) for each framework, with all output in a temporary artifacts folder. Six hand-made breakages of the filters and fixes each caught |
| T5 | Done 2026-12-11 | `Render` (PoC 2's splicing: generated operators with base-4 suffixes, switch chains, the logical rebuild, the `Seq` helpers, negated conditions; markers; the operator module), `Generation` (ids by project name, file path and site, kept across rollback rounds; instrumented copies, signature files and operator modules in PoC 2's layout; two projects with one name refused) and `Rollback` (MSBuild error lines parsed; mapped by the switch on an operator-module line, by the nearest marker on an instrumented line, else through an inline function). **Parity:** `tools/poc-parity/` now also compares ids, markers, and every instrumented file and operator module byte for byte: identical on all six targets (268 files; only the modules' header comment differs). **Rollback improved on PoC 2 in two ways**, both found by compiling real instrumented code with the compiler service in tests: a caller in the same project of a broken inline function gets a message naming only the operator ("does not support the operator '-'"), so such errors also map through an inline function called on the error's line; and a site in a local function inside an inline function now carries the inline function's name (T4's review), which is what callers' errors name. `Site.Generic` keeps PoC 2's rule, so site parity holds. FS3569 is tested against the trial's error line, verbatim, on a reproduction of FSharpLint's rendered line with the trial's site id: the compiler service doesn't run the tail call check, so the real compiler's check moves to T6. Code review: 7 findings, all fixed. The serious one: a source file outside the repository (a linked `../shared/X.fs`, or another drive on Windows) got an instrumented-copy path outside the output folder, on Windows possibly the user's own file; such copies now go under `files/<project>/_outside/`, and no copy path may leave the output folder. Also: the line match had used ordinary generic sites' binding names too (now inline functions only); an inline operator (`let inline (+.)`) carried its compiled name `op_PlusDot`, so nothing matched it (now its display name); errors from other tools (MSB, NU, CS) were ignored, so a failed build looked like nothing to roll back (now unmapped); one regex per error and name (now one scan per line); stale operator modules weren't removed; and project names differing only in case, or giving the same module name (`My.Lib`, `My-Lib`), weren't refused. 30 new tests (77 in the project): snapshot tests of each splicing kind and the operator definitions; generation order, dropping, layout, collisions, files outside the root, and writing; a sample using every mutator whose instrumented code type-checks; and rollback rounds with real compile errors (a `List.sum` swap on a type without comparison, `addGeneric` within a project, a nested inline function, an inline operator), the trial's FS3569, PoC 2's cross-assembly `addGeneric` error, and other tools' errors. Twelve hand-made breakages each caught |
| T6 | Done 2026-12-11 | `Instar.Build`: running `dotnet` with its output captured (terminal logger off, so errors come one per line); the glue, written to `.instar/generated/`: the injected `instar.targets` (the switch reference and each project's glue, found beside itself), the switch DLL, and per project the operator module compiled first and each instrumented file (and signature file) swapped in, with paths escaped for MSBuild and XML; the pipeline: restore (with the configuration, the trial's fix), the plain build, and the instrumented build with rollback rounds, every step with `ArtifactsPath=.instar/build`; and test assemblies through MSBuild's `TargetPath`, per framework under `<TargetFrameworks>` (T2's rules). D3 done: `Instar.Build` references `Instar.MutantControl`, so the DLL ships inside the tool (the install check verifies it), and it's no longer packed on its own. Tests: the glue's text and escaping, and an integration test on a two-project fixture that builds with the real compiler in about 7 s: round 0 rolls back FS3569 from the FSharpLint-shaped `[<TailCall>]` function (made an error there with `WarningsAsErrors`), round 1 the cross-assembly `addGeneric` error, then the build succeeds; output only in `.instar`. **Runs** with [`tools/build-check/`](../../tools/build-check/) on the benchmark and the acceptance repositories, each checked for isolation with T2's whole-tree snapshot: all six build instrumented, every test assembly in `.instar/build` with the switch beside it, nothing outside `.instar` changed and `git status` unchanged. Plain and instrumented builds: EdgeCases 7.1 and 7.5 s (one rollback round, `addGeneric`, as in PoC 2), EdgeCasesPaket 2.5 and 2.5 s, Argu 3.0 and 3.2 s, FsToolkit 20.3 and 20.7 s, FSharpx.Collections 10.6 and 15.3 s, FSharpLint 8.3 and 9.2 s (incremental after the plain build; macOS arm64). **FS3569 (T2's open question):** Instar's build reports it as a warning, at the trial's very site (`SuggestUseAutoProperty.fs(39,70)`, site 1550), as T2 did, so the mutant builds. The trial's build alone made it an error, and the cause is still unknown: not the solution file (a reproduction gives a warning both ways), not FSharpLint's warnings-as-errors (only outside Debug, and the trial's other warnings stayed warnings), not the SDK (10.0.401 both times), not the patch. For M2: in FSharpLint's acceptance run, site 1550 gets a verdict where the trial recorded CompileError. Code review: 8 findings, all fixed: `-p:` values weren't escaped (a `;` or `,` in the repository's path would have cut `ArtifactsPath` short); compiler messages could be localized, defeating rollback's name matching (child processes now run in English); child processes inherited the MSBuild variables project loading sets in Instar's process; property queries parsed warnings as JSON and threw; a same-named project elsewhere in the build would have imported another's glue (now tied to the project's full path); a project building no assembly gave an empty list silently; a hung restore or build blocked forever (now a timeout, the process tree killed through its own handle); and `build-check`'s argument errors. Making the integration test's folder `it's (a), b` then found one more: a raw apostrophe in `ArtifactsPath` reaches `OutDir` and breaks MSBuild's copy-local transform (MSB3094) once a project has a copy-local reference, which the switch adds to every project; `'` is now escaped too, and the injected targets file names its paths escaped |
| T7 | Done 2026-12-11 | `Instar.Host` (C#), PoC 1's host with the trial's changes, as a library: `ProjectRunner.RunAsync` runs one test application's mutants: the coverage run (which must pass) with once-per-process detection; one warm MTP server-mode process with its own baseline; per-test coverage (each passing test alone, Expecto's by display name, tests that fail or hang alone falling back to the full suite); then each covered mutant warm with only the tests that reach it, or cold when reached from once-per-process code or when the warm process can't restart; restarts after crashes and timeouts; the foreign-failure guard; time limits of at least 3 s, at most 20 times the expected time or 3 times plus `timeouts.extraSeconds`. Processes are stopped only through their own handles. The MTP server-mode client stays `Microsoft.Testing.Platform.ServerMode.Client.Sources` 2.5.3 (still the latest): a source package (MIT), so its notice must ship with the tool (product plan §8, for the release). Everything the host writes goes in a folder the caller gives (under `.instar`). Not ported: the PoC's whole-run cold mode, `--ids`, the load tracer and hand-written manifests. Sampling is left to T9, which can sample across test projects. **M0's carried items:** NUnit 3 is refused before any test process starts, with how to fix it (its version read from `nunit.framework.dll`); a mutant's warm verdict counts only if its site ran while it was active (the hit map), else the full suite runs it once more, and if its site still didn't run the verdict is withheld (Ignored); and `MutantControl`'s framework filter now matches a root name exactly or followed by a dot, ignoring case, checked against every assembly beside the benchmark's test applications: it had missed Expecto's adapter (`expecto.visualstudio.dotnetcore.testadapter`, lower case), `testhost` and `testcentric.*`, and had counted user assemblies such as `SystemMonitor.Core` as framework. **Benchmark:** a new F# test project, `tests/Instar.Benchmark.Tests`, builds each suite with `Instar.Build`, runs every test application through the host, writes a minimal report per project and scores them with `compare.fsx`: both scorecards equal PoC 2's in every row (EdgeCases: 215 correct verdicts of 231 mutants, 10 equivalent, no false kills or survivors; EdgeCasesPaket: 3 correct, 1 equivalent), all five frameworks warm with per-test coverage; about a minute in all. A third test gives the host a hit map too small to record any mutant, as a control file the test process doesn't see would: every warm verdict is withheld. Unit tests: time limits, exit codes, the control file, and the NUnit refusal on emitted `nunit.framework` assemblies (3.14 refused, 4.6 accepted). Three hand-made breakages (once-per-process mutants run warm, the hit guard removed, Expecto's display-name retry removed) each caught. Code review: 10 findings, all fixed: in per-test coverage only the first solo run handled a timeout, so a hang in Expecto's display-name retry, or any crash, would have ended the project's run (now each falls back to the full suite and restarts); the foreign-failure check, run with no mutant active, wrote the hit map, so the not-executed guard could pass wrongly (hits are now read first); that check's own timeout or crash was blamed on the mutant (now no verdict); a cold or coverage run could hang after the test process exited, if a child it started kept the output open (now bounded); exit code 1 meant Killed, but Microsoft.Testing.Platform uses it for an unhandled failure (now RuntimeError; still "detected" for scoring and acceptance); `NUnitLite` was lost from the framework filter; and four nits (a withheld verdict's time and note, an unobserved task after a timeout, a file still in use on Windows at clean-up, an unreadable `nunit.framework.dll`) |
| T8–T12 | Not started | |
