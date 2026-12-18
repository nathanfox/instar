# M3: Stryker.NET merge

- **Date:** 2026-12-18
- **Status:** dropped by the owner on 2026-12-18, before any decision was settled or task started. Reading Stryker.NET's
  reports moves to M4 ([below](#dropped-what-moves-to-m4)); the rest of this document is kept as the record of what was
  considered
- **Parent:** [product plan §5](../product-plan.md#5-milestones), milestone M3 (size M), and
  [§8](../product-plan.md#8-strykernet-reports)
- **Goal:** a mixed F#/C# solution gets one mutation report. Instar reads Stryker.NET's JSON reports for the C# code
  and merges them with its own F# report: one JSON report in the same schema, one HTML view, one score, and one survivor
  list for M4 to rank. No mutant is lost or counted twice, and no verdict changes in the merge.
- **Inputs:** [product plan §8](../product-plan.md#8-strykernet-reports) and the mixed-solution workflow in
  [§3](../product-plan.md#3-users-and-workflows), M2's [To M3 list](m2-cost-control.md#to-m3-and-later), the
  [C# benchmark](../../bench/EdgeCasesCSharp/README.md) and its Stryker.NET 5.2.0 baseline, and Stryker.NET's source
  (a local clone at `dotnet-stryker@5.2.0`, read for the report format).

## Dropped: what moves to M4

Asked whether M3 was worth doing, the reasons against it were these. A merged HTML view and a combined score add
little over each tool's own: Stryker.NET's report uses the same viewer, and each tool has its own `break` threshold, so
a pipeline can gate on both. What a mixed solution gains is one ranked survivor list, and that's M4's, which needs
Stryker.NET's reports read, not merged. Meanwhile M3 would have added commands and rules to keep once v0.1 is public,
and put off M6, which improves what no other tool does. So the owner dropped M3, and v0.1 is the F# engine, cost
control, new mutators and AI ranking of Instar's and Stryker.NET's survivors (product plan §1, §5, §8).

| From this document | Where it goes |
|---|---|
| Reading reports of schema version 1 and 2, Instar's and Stryker.NET's; fields that may be absent, unknown fields kept; fixtures at both ends of the version range (T1, D6, D7) | M4 |
| Combining several reports of one library by mutant, with the source check and the refusals (D2, T3): otherwise a mutant one test project kills is ranked as a survivor | M4 |
| The nightly job with the latest Stryker.NET release (D7) | M4 |
| Naming a survivor's file and mutant in M4's output (parts of D3 and D4) | M4, as its output needs |
| One merged report, HTML view and score; `instar report`; `run --stryker-report`; a common root (D1, D3–D6, D8) | Not planned. `instar report`, a stub until now, was removed from the command line |
| The facts below (the two report formats, the version history, the benchmark's baseline) | M4's starting point |

## The two reports side by side

Both tools write the mutation-testing report schema, version 2, but they fill it differently (checked on 2026-12-18,
[below](#facts-checked-on-2026-12-18)):

| | Instar | Stryker.NET 5.2.0 |
|---|---|---|
| Files keyed by | Path relative to `projectRoot`, the solution folder | Absolute path; `projectRoot` is the mutated project's folder |
| One report covers | Every project the run mutates, every test project combined (M2 D9) | One run: per test project by default, or every project in solution mode (`--solution`) |
| Mutants of the same file in several reports | Only when the user splits runs | Yes, when it runs per test project: each report has every mutant of the library, NoCoverage where that test project doesn't reach it |
| Mutant ids | Numbers from `"1"`, in Instar's log and console | Numbers from `"0"`, per report |
| Test ids | Numbers from `"1"`; `testFiles` keyed by test project | SHA-256 hashes; `testFiles` keyed by test source file |
| Language | `fsharp` | `cs` |
| Other top-level fields | `framework`, `system`, `performance`, `config`, and Instar's own `instar` | None beyond `thresholds` and `testFiles` |
| Statuses Instar doesn't write | | None: both use the schema's names |

The C# benchmark shows why the second and third rows matter. Its baseline is seven Stryker.NET reports, one per (test
project, library) pair. EdgeCases.Core's 258 mutants are in five of them. 177 are Killed in one report and NoCoverage
in the others, and 2 are Killed in one and Survived in another. A plain union would count EdgeCases.Core five times and
call its mutants both killed and not covered. Combined by mutant (D2), the seven reports hold 267 mutants: 211 detected,
21 survived, 1 without coverage, 21 ignored and 13 compile errors.

## Exit criteria

From the product plan's M3 row ("a Stryker.NET report for the C# benchmark merges with an Instar F# report: one HTML
report, one score, no lost mutants; round-trips through the schema validator"), made checkable. The fixture is D8's.

1. **No mutant lost or doubled.** `instar report` over Instar's report of `bench/EdgeCases` (`--full`) and the seven
   Stryker.NET reports of `bench/EdgeCasesCSharp` writes one JSON report and one HTML view. Every input mutant is in it
   once: Instar's 231 and Stryker.NET's 267 distinct mutants (as many as the reports hold; 267 in the 2026-12-07
   baseline), the reports of the same file combined by D2.
2. **No verdict changed.** `tools/compare/compare.fsx` scores the merged report's C# files as it scores the seven
   reports (232 correct, 10 equivalent surviving as expected, 0 wrong) and its F# files as Instar's own report (215
   correct, 0 wrong).
3. **The schema, both ways.** The merged report validates against the mutation-testing report schema (the vendored
   3.9.0), and `instar report` over the merged report alone gives the same report back.
4. **One score.** The console lists each input with its own score and scope, then the combined score, which equals
   the score computed from the merged statuses; `break` applies to the combined score (exit 1, tested). The HTML view
   opens offline and shows both languages' files.
5. **Refusals that say why.** A report with an unknown `schemaVersion`, and a file whose source differs between two
   reports, are refused with a message naming the report and the file. A CI job runs the current Stryker.NET release
   on the C# benchmark and merges its reports (D7).
6. **Nothing lost elsewhere.** The benchmark still meets M1's criteria 1, 2 and 5 (`scripts/benchmark.sh`). M3 doesn't
   touch the engine, so no acceptance runs or VM sessions are planned.

## Decisions

All proposed on 2026-12-18; none settled.

### D1. How a merge is asked for

The product plan's mixed-solution workflow (§3) is `dotnet stryker` for the C# code, then
`instar run --stryker-report <path>`. In CI the two tools often run in separate jobs, and the merge then happens after
both. `instar report` already exists as a command, described as "write or merge reports", which prints "not implemented
yet (planned for M3)" and exits with 3.

| Option | For | Against |
|---|---|---|
| **A. Both: `instar report <report>...` merges reports already written, Instar's and Stryker.NET's, into one JSON report, HTML view and console summary; `instar run --stryker-report <path>` (repeatable) does the same at the end of a run** (recommended) | The plan's local workflow and the CI one; `instar report` on a single Instar report rewrites its HTML and summary for free | Two ways in to test, though `run` only calls the same merge |
| B. Only `run --stryker-report` | One way in | CI jobs that run Stryker.NET and Instar apart need a full Instar run to merge |
| C. Only `instar report` | One way in | The plan's local workflow takes two commands |

With A, `instar report` writes to `.instar/runs/<time>/` like a run, takes `--root` (D3), `--output`, `--config`
(thresholds) and the console options, and exits 0, 1 below `break`, 2 for a usage error (a missing file), and 4 when
the reports can't be merged (D2, D7), which keeps 4's meaning: no verdicts can be given.

### D2. Several reports of the same files

An Instar report and a Stryker.NET report never share a file: Instar mutates `.fs` files and Stryker.NET `.cs` files,
so merging one of each is a union with nothing to combine. This decision is about several reports from the same tool.

Stryker.NET runs per test project unless it's run in solution mode, and its documentation starts from the test
project's folder. So reports of the same library are the usual case, not a corner case. Instar's own reports can
overlap too, when a CI pipeline splits a run by `--tests`, each job mutating the same projects with some of the tests.

| Option | For | Against |
|---|---|---|
| **A. Combine by mutant: one mutant per key (file, start, end, mutator, replacement), its status from all the reports that have it, by M2 D9's rule** (recommended) | One mutant once, with the verdict the test projects give together: the same rule Instar applies to its own test projects | The reports must be of the same code (below) |
| B. A union, each report's mutants kept apart | Nothing to decide | The benchmark's EdgeCases.Core counted five times; a mutant both Killed and NoCoverage; the score meaningless |
| C. Require one report per library (Stryker.NET's solution mode) | No combining | Refuses how Stryker.NET is most often run, and how the benchmark's own baseline was made (solution mode for one library of three) |

The rule in A, for a mutant in several reports:

| The reports say | The merged status |
|---|---|
| One or more detect it (Killed, Timeout, RuntimeError) | Detected, with the first detecting report's status and `killedBy`; `coveredBy` the union |
| None detects it, and one or more let it survive | Survived |
| None has a final verdict for it, and one or more have it `Pending` (an Instar report that was partial) | Pending: not run, as M2 D9 has it |
| All say NoCoverage | NoCoverage |
| All say CompileError, or all say Ignored | That status |
| Some CompileError or Ignored and some not | Refused: the reports weren't made from the same build or settings |

**The same code:** a file is the same in two reports only if its `source` text is identical. A file whose source
differs, or a key one report has for a file and another lacks, is refused, naming both reports: one of them is stale,
or the tools' versions or settings differ. As a report doesn't say which Stryker.NET wrote it (D7), the message for
keys that don't match asks whether the reports were made with different Stryker.NET versions or mutator settings.

### D3. Paths: one root for the merged report

The merged report needs one root, and the viewer shows its files as a tree under it. Stryker.NET's paths are absolute;
Instar's are relative to the solution folder. A report written in another CI job, on another machine or system, has
absolute paths that don't exist here.

| Option | For | Against |
|---|---|---|
| **A. One root: `--root`, by default the folder the command runs in; every path made relative to it, with `/`. A path that doesn't exist under the root is found by its longest suffix that names a file there with the same source text; none: refused, naming the file** (recommended) | Works for reports from other jobs and from Windows; the source check makes the suffix match safe | A suffix search, though only for paths that aren't under the root |
| B. Paths must be under the root as written | Simple | Every report from another machine or job is refused |
| C. Keep absolute paths | Nothing to map | The viewer's tree starts at `/home/runner/...`; machine paths in a shared report; reports from two machines don't line up |

`projectRoot` in the merged report is the root, as for Instar's own.

### D4. Ids in the merged report

The schema needs each mutant id to be unique across the report, and each test id across `testFiles`.

| Option | For | Against |
|---|---|---|
| **A. The first Instar report's mutant and test ids unchanged; every other report's ids prefixed with its place in the command line: `r2-17` is mutant 17 of the second report, and its tests are `r2-<id>`. A combined mutant (D2) keeps the first report's id** (recommended) | Instar's ids stay those of its log and console (`#17`); every other id is traceable to its report | Ids in the merged report depend on the order the reports are given |
| B. Renumber every mutant and test from 1 | Tidy | Breaks every reference to Instar's log, console and `instar` fields |
| C. A prefix per tool (`fs-`, `cs-`) | Says the tool | Changes Instar's ids too, and two reports of one tool still clash |

### D5. The score, scopes and thresholds

The plan (§8) has the console show each tool's score and the combined one, with thresholds from Instar's
configuration.

| Option | For | Against |
|---|---|---|
| **A. One combined score from the merged statuses, by the formula Instar already uses (detected over detected, survived and no coverage); the console lists each input first: its tool, files, mutants, own score and scope (complete, changed code, partial or sampled); `break` applies to the combined score; the merged report is partial if any input is** (recommended) | One number for CI to judge, as the plan says; each input's part visible; a partial input can't pass for complete (M2's To M3 item) | A changed-code F# run merged with a complete C# report gives a score over mixed scopes: the console says so rather than refusing |
| B. Thresholds per tool | Each team's own bar | Two configurations to keep; not in the plan |
| C. The combined score only | Short | Hides which half is weak |

Stryker.NET marks mutants outside its `--since` scope Ignored, so they're out of the score with no special handling.

### D6. What the merged report keeps

| Option | For | Against |
|---|---|---|
| **A. Every field the schema defines, as each input wrote it (`statusReason`, `static`, `coveredBy`, `killedBy`, `testsCompleted`, `duration`, `description`, `testFiles`), with paths and ids mapped (D3, D4); fields Instar doesn't know, which a newer release can add, carried through unchanged where they were; top-level `framework`, `system`, `performance` and `config` from Instar's run when there is one; `thresholds` from Instar's configuration; and a new `instar.sources`: each input's path, tool, schema version, scope and mutant count** (recommended) | Nothing M4 needs is lost (`killedBy`, the source); the report says what it was made from | Merged reports of large suites are as large as their inputs together |
| B. Only what the score needs (status, location, mutator, replacement) | Small | Drops `killedBy` and test names, which the HTML view and M4's ranking use |

Instar's own fields in `instar` (`build`, `estimate`, `hotspots`, the costs) stay with its mutants and files. They
aren't made up for Stryker.NET's.

**Unknown fields:** the schema grows by adding optional fields within a major version, so a report from a release newer
than Instar's tests can carry fields Instar has never seen. They're kept as written, on the mutant, file, test or
report they came with, so merging loses nothing and a later reader can still use them. Instar reads none of them. Where
two reports give the same mutant different values for such a field, the first report's are kept, as for `killedBy`
(D2).

### D7. Version policy and CI

Instar never runs Stryker.NET: users run whichever release they like, and the pin in `dotnet-tools.json` (5.2.0,
NuGet's latest) only fixes the release Instar's own tests use. What Instar depends on is the report format, the
mutation-testing report schema that the Stryker tools share. Stryker.NET's report holds `schemaVersion` and nothing
that names the tool or its version. The schema allows major versions 1 and 2, and Stryker.NET has written:

| Stryker.NET | `schemaVersion` |
|---|---|
| 1.x | `"1.3"` |
| 2.x and 3.x | `"1"` |
| 4.0 to 5.2 | `"2"` |

So major versions 1 and 2 cover every release to date. Within a major version the schema grows by optional fields:
older reports lack some (1.x's have no `static`, `coveredBy` or `killedBy`, and none before 4.0 has `testFiles`), and
newer ones can add fields (D6).

| Option | For | Against |
|---|---|---|
| **A. Read major schema versions 1 and 2 (`"1.3"` included) and refuse any other, naming the report (exit 4); every optional field may be absent. Fixtures for both ends of the range: the C# benchmark's seven reports from the pinned 5.2.0, regenerated by a script when the pin moves; one from the oldest release that writes `"2"` and runs on the benchmark (4.0 if it can, found in T1); and a small hand-written schema 1 report, as running 2.x or 3.x needs SDKs long out of support. The nightly CI job installs the latest Stryker.NET release, runs it on the C# benchmark (about a minute on the laptop) and merges its reports with the F# benchmark's run. The README states the range: reports of schema version 1 or 2, from any Stryker.NET release so far, tested with the oldest, the pinned and the latest each night** (recommended) | The plan's "test against the current Stryker.NET release in CI"; a new release that changes the report shows up the next night, usually before users meet it; older releases are covered by fixtures; pushes stay fast | The nightly gets a job, a few minutes of Linux time; the fixtures for old releases are kept by hand |
| B. The same job on every push | Found within the push | Minutes on every push, while the repository is private (M0 D1) |
| C. Fixtures only | No CI cost | A new Stryker.NET release is only tried when someone moves the pin |

**Moving the pin** stays a deliberate step for Instar's own tests: regenerate the fixtures, check that the benchmark's
scorecard still holds, and commit both. Users' releases don't have to match it.

### D8. The fixture for the exit criteria

| Option | For | Against |
|---|---|---|
| **A. The two benchmarks as they are, merged with `--root bench`: Instar's run of `bench/EdgeCases` and Stryker.NET's seven reports of `bench/EdgeCasesCSharp`** (recommended) | Both have expected-verdict markers and known scorecards (Instar 215 correct, Stryker.NET 232 and 10 equivalent), so every merged verdict can be checked; nothing new to write | Two solutions under one root, not one mixed solution |
| B. A new mixed solution (`bench/Mixed`: an F# and a C# library with tests in both languages) | The plan's workflow in one solution, `run --stryker-report` included | New markers to write and check before they can judge anything |
| C. Instar's own solution: Instar on its F# projects, Stryker.NET on its C# host and `MutantControl` (the plan's dogfooding, §4) | The most real | Stryker.NET on `Instar.Host.Tests` takes a long time; a moving target; no expected verdicts |

With A, `run --stryker-report` is tested on the benchmark: `instar run` in `bench/EdgeCases` with the C# reports, and
`--root bench`. C stays a good check for M5.

## Tasks

Each task gets a `/code-review` of its diff before it's committed, and `scripts/benchmark.sh` locally on macOS at its
end; M3 ends with a review of the whole milestone. Proposed review levels: **medium** for most tasks and the closing
review, **high for T3**, where a wrong combining rule gives a false survivor or a false kill silently.

| # | Task | Needs | Done when |
|---|---|---|---|
| T1 | **Reading reports** (D6, D7): read major schema version 1 and 2 reports, Instar's and Stryker.NET's, into Instar's report model, adding the schema fields the model lacks, every optional field allowed to be absent, and unknown fields kept; refuse other versions; fixtures from the pinned Stryker.NET (the C# benchmark's seven reports, with the script that regenerates them), from the oldest release that writes `"2"` and runs on the benchmark, and a hand-written schema 1 report | D6, D7 | Each fixture and an Instar report read and written back validate against the schema with every field kept, unknown ones included |
| T2 | **Paths and ids** (D3, D4): the root, relative paths, the suffix-and-source search for paths from elsewhere, id prefixes | T1, D3, D4 | Unit tests for each rule, including a report from another machine with Windows paths, and a path that can't be found |
| T3 | **Combining** (D2): one mutant per key, D2's rule table, the source check and the refusals | T2, D2 | Unit tests for each row of D2's table and each refusal (keys that don't match name different Stryker.NET versions as a likely cause); the seven fixtures combine to 267 mutants with the scorecard's verdicts |
| T4 | **The merged report** (D5, D6): the JSON with `instar.sources`, the HTML view, the console's inputs and combined score, the partial label, `break` | T3, D5, D6 | Exit criteria 3 and 4 on the fixtures |
| T5 | **The commands** (D1): `instar report`, `instar run --stryker-report`, their options and exit codes; the README's section on mixed solutions | T4, D1 | Exit criteria 1 and 2 on the benchmark; the same merged report from `run --stryker-report` as from `report` over its output |
| T6 | **CI** (D7, D8): the nightly job with the latest Stryker.NET release | T5, D7 | Exit criterion 5 in a nightly run; the benchmark unchanged (criterion 6) |
| T7 | **Close M3:** whole-milestone review; this document's results and what M6 inherits; README and CONTRIBUTING; product plan §5 | T1–T6 | Exit criteria 1–6 checked and recorded |

## What M3 inherits from M2

| M2's To M3 item | Where it goes |
|---|---|
| Instar's report as M2 left it (`Pending` and the partial label, `killedBy`, rollback causes in `statusReason`, the `instar` fields); a merged report must keep a partial run partial | D2 (Pending), D5 (partial), D6 (fields kept) |
| The closing review's fixes not yet run on the VM | Not M3's: the next VM session, whichever milestone has it |
| References for M6, unexplained kill checks, M5's hardening items, warnings as errors, estimates, before going public | Not M3's: M6, M5 and the open list, as M2 placed them |

## Not in M3

- Running Stryker.NET for the user (a `--with-stryker` convenience) and reconciling the two tools' configurations
  (product plan §2 and §8).
- A C# engine (option A of the C# decision, synthesis §4).
- Ranking the merged survivors with AI: M4, which reads M3's merged report.
- A PR-comment format (v0.3) and uploading to the Stryker dashboard.
- F# highlighting in the HTML view: the viewer has no F# highlighter (facts, below); that's upstream's.

## Risks

| Risk | Mitigation |
|---|---|
| A Stryker.NET release changes its report | D7: the schema version check, the nightly job with the latest release |
| A user's Stryker.NET is older or newer than Instar's pin | D7: any release whose report is schema 1 or 2 is read, with fixtures at both ends of that range; D6: fields from newer releases carried through |
| Two reports of one library made with different Stryker.NET releases | D2: their keys don't match, so the merge is refused with a message suggesting the versions differ, rather than combining verdicts of different mutants |
| A stale report merged with a fresh one | D2: identical source text per file, the same keys, or a refusal |
| The combining rule gives a wrong verdict | D2's table tested row by row; T3's high review; exit criterion 2's scorecards |
| A path from another machine matched to the wrong file | D3: a suffix match counts only with identical source text; otherwise a refusal |
| A combined score over mixed scopes (changed F# code, complete C#) misread | D5: each input's scope on the console and in `instar.sources` |
| Large merged reports (an Instar report of FSharpx with every `coveredBy` list) | D6 keeps fields as they are; the merge reads each report once; measure on FSharpx's T11 report in T4 |

## Facts checked on 2026-12-18

- **Stryker.NET:** `dotnet-stryker` 5.2.0 is NuGet's latest (5.0.0, 5.1.0 and 5.2.0 since 4.16.0) and the version
  pinned in `dotnet-tools.json`. Its JSON report (`JsonReport.cs`, `JsonMutant.cs` in the local clone at
  `dotnet-stryker@5.2.0`): `schemaVersion` `"2"`, `thresholds`, `projectRoot`, `files`, `testFiles`. Each mutant has
  `id`, `mutatorName`, `description`, `replacement`, `location`, `status`, `statusReason`, `static`, `coveredBy`,
  `killedBy`, `testsCompleted` and `duration`. No `framework`, `system` or `performance` fields, and nothing naming the
  tool or its version. `schemaVersion` by release, from the clone's tags: `"1.3"` at 1.0.0, `"1"` at 2.0.0 and 3.0.0,
  `"2"` from 4.0.0; `static`, `coveredBy` and `killedBy` from 2.0.0, `testFiles` from 4.0.0.
- **Stryker.NET's solution mode** builds one root over every mutated project and writes one report for the run
  (`StrykerRunner.cs`, `AddRootFolderIfMultiProject`); a run per test project writes its own, with every mutant of the
  library and NoCoverage for those it doesn't reach (the benchmark's CsCheck run: 195 of 258).
- **The C# benchmark's baseline** (`bench/results/stryker-20261207-175423`): 7 reports, 267 distinct mutants by
  (file, start, end, mutator, replacement), none repeated within a report, 258 in more than one. Combined as in D2:
  211 detected, 21 survived, 21 ignored, 13 compile errors, 1 no coverage.
- **Instar's report:** schema version 2, files relative to `projectRoot`, language `fsharp`, test ids from `"1"`,
  `testFiles` keyed by test project, Instar's own fields under `instar`; validated in `Instar.Report.Tests` against the
  vendored schema 3.9.0. The schema accepts `schemaVersion` 1 and 2 (`^([1-2])...`), requires `schemaVersion`,
  `thresholds` and `files`, and allows other top-level fields. Instar has no report reader yet: `acceptance/reports.fsx`
  reads reports for the acceptance scripts only.
- **The HTML view** (`mutation-testing-elements` 3.9.0, vendored): it picks a highlighter by file extension, with C#
  (`.cs`) among them and no F#, so F# files show as plain text, as they do today.

## Progress

| Task | Status | Notes |
|---|---|---|
| Decisions | Proposed and dropped 2026-12-18 | D1–D8 proposed; the owner dropped M3 the same day, before settling them ([above](#dropped-what-moves-to-m4)) |
| T1–T7 | Not done | Reading and combining move to M4 |
