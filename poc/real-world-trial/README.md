# Real-world trial: PoC 2 + PoC 1 on four open-source F# repositories

- **Date:** 2026-12-08
- **Question:** does Instar's core (the FCS typed-schemata generator from PoC 2 and the warm MTP host from PoC 1) hold
  up outside the synthetic benchmark? This is step 1 of [synthesis §7](../../docs/synthesis.md).
- **Platform:** macOS arm64 (a laptop), .NET SDK 10.0.401, FCS 43.13.404, MTP server-mode client 2.5.3.
- **Repositories** (cloned locally, built and tested on the host; never pushed to):

| Repository | Commit | Test framework | Mutated projects | Test projects |
|---|---|---|---|---|
| [fsprojects/Argu](https://github.com/fsprojects/Argu) | `8dcad5b` | xUnit v3 (`xunit.v3.mtp-v2`) | Argu | 1 (141 tests) |
| [fsprojects/FSharpx.Collections](https://github.com/fsprojects/FSharpx.Collections) | `679bf64` | Expecto + FsCheck, Paket | Collections, Collections.Experimental | 2 (1,007 and 1,286 tests) |
| [demystifyfp/FsToolkit.ErrorHandling](https://github.com/demystifyfp/FsToolkit.ErrorHandling) | `05df7b8` | Expecto | ErrorHandling, AsyncSeq, IcedTasks | 3 (2,293, 2 and 456 tests) |
| [fsprojects/FSharpLint](https://github.com/fsprojects/FSharpLint) | `411401e7` | NUnit | Core, Console | 3 (1,027, 29 and 14 tests) |

## Summary

- **The generator held up.** Across 6,970 mutants in four real code bases, rollback was needed once (1 site,
  FSharpLint). The instrumented build cost 1.0–1.8× a plain build. Four real-code traps needed generator fixes
  (below), none of which the benchmark had shown.
- **The warm host held up, after fixes.** Warm and cold verdicts agreed on all 559 Argu mutants. Every regression
  rerun after a host change gave identical verdicts. But two framework problems would have produced *wrong* verdicts
  silently, and are now guarded:
  - NUnit 3.14 can serve only one request per process under its MTP runner; every later run would have been a false
    kill.
  - Selecting a test that the suite skips (an NUnit `[Explicit]` test) runs it.
- **Run time on real suites is the real problem, not correctness.** Running the whole suite per mutant projected to
  ~11.5 h for FSharpx.Collections' main project alone. Per-test selection (new here) cut mutant time ~3× on
  FsToolkit and Argu with identical verdicts, but three costs remain that selection doesn't touch:
  - **Once-per-process mutants** (module-level values, static tables): a fresh process and the whole suite each.
    443 of FSharpLint Core.Tests' 1,855 covered mutants, ~64 s each.
  - **Pipeline mutants** reached by most tests (885 of 1,023 in FSharpLint).
  - **Hangs**, which wait out a timeout scaled to the suite.
  FSharpx and FSharpLint were therefore only sampled, and FSharpLint's Core.Tests run was stopped early.
- **Survivors are mostly real test gaps.** Of 60 audited survivors: 45 real gaps, 6 equivalent, 0 tool errors, and
  9 that weren't survivors at all (a sampling artifact, below). Every real-gap verdict is backed by a probe that
  shows the difference through the public API.
- **Laptop heat limited the trial.** Long runs were split into chunks with pauses, and the owner stopped two runs.
  Throttling was ruled out because it would distort timings.

## Results per repository

| | Argu | FSharpx.Collections | FsToolkit.ErrorHandling | FSharpLint |
|---|---|---|---|---|
| Sites / mutants | 525 / 559 | 3,246 / 3,602 | 602 / 609 | 2,152 / 2,200 |
| Generation | 2.5–2.8 s | 5.2 s | 4.9 s | 5.5–6.0 s |
| Rollback rounds (sites dropped) | 0 | 0 | 0 | 1 (1) |
| Plain / instrumented build | 3.1 / 3.8 s | 8.7–9.7 / 14.3–15.6 s | 14.1 / 14.1 s | 5.3 / 5.9 s |
| Mutants run | all 559 | 5 (sample) | all 609 | 150 + 150 + 29 (samples) |
| Killed / Survived / NoCoverage / Timeout / RuntimeError | 326 / 149 / 71 / 13 / 0 | 5 killed of 5 | 415 / 20 / 91 / 49 / 34 | see below |
| Mutation score | 60.6% | — | 81.8% (96.1% of covered) | sample only |
| Warm vs cold verdicts | 0 of 559 differ | — | — | — |
| Selection vs whole suite | 0 of 488 differ | — | 537 of 542 identical (5 hangs: Killed by the test's own timeout vs Timeout) | — |

Run folders: [`results/<repo>/<run>/`](results/) (summary, Stryker-schema report, survivor sample, log).

### Argu

- **Runs:** whole suite, warm and cold (`20261208-053613`); per-test selection (`20261208-063126`); recheck after
  the MutantControl change (`20261208-070725`); recheck after the final host changes (`20261208-130939`). All agree.
- **Timing:** warm mutant time 286 s against 429 s cold. 251 mutants are once-per-process and run in fresh processes
  (median 370 ms); 159 of those come from per-instance `Lazy` fields, which the detector over-flags. Selection cut the
  warm mutants' time from 20.5 s to 13.7 s; a mutant ran a median 15 of 141 tests; the per-test map took 6.2 s.
- **Timeouts** dominate Argu's run time (13 mutants).

### FSharpx.Collections

- **Whole suite per mutant is infeasible:** the warm baseline is 36 s (1,007 FsCheck-heavy tests), so 1,163 covered
  mutants project to ~11.5 h for one of two test projects. Five sampled mutants were all killed (mean 35.8 s each).
- **The hot-loop cost of the switch:** the first warm baseline took 217 s, then 399 s once the hit map was added,
  against 36 s cold, because every mutant check went through `MemoryMappedViewAccessor`. MutantControl now reads a
  raw pointer: 38 s.
- **Not done:** the selection phases (300 sampled mutants per project) and the audit. The owner skipped them for heat
  and time. The Experimental project's suite took 99 s plain.

### FsToolkit.ErrorHandling

- **Runs:** whole suite (`20261208-080753`), then per-test selection (`20261208-092004`); IcedTasks rechecked after the
  final host changes (`20261208-131438`, 0 differ).
- **Selection:** mutant time 2,512 → 826 s (Tests) and 339 → 88 s (IcedTasks). Every Expecto test was selected by
  display name (see failures).
- **34 RuntimeErrors** are crashes (exit 134) from mutants in the task builders' state-machine code; 49 timeouts are
  hangs in the same code. Both count as detected.

### FSharpLint

- **Samples:** 150 covered mutants each for Console.Tests and FunctionalTest, merged in
  [`results/fsharplint/merged-console-functional`](results/fsharplint/merged-console-functional/). Detected 56 of 150
  and 58 of 150. Core.Tests: stopped after 29 of 150 (8 killed, 17 survived, 4 timeouts), at the owner's request; see
  its [note](results/fsharplint/20261208-115659/PARTIAL.md).
- **Why Core.Tests is expensive:** 443 of its 1,855 covered mutants are once-per-process (module-level tables in the
  hint parser, `AstInfo` and rule definitions) and need the whole 64 s suite in a fresh process each, ~7.9 h together.
  A hanging once-per-process mutant waits 5 × 68 s. Mutants in the shared lint pipeline reach 885 tests.
- **The merged report's 5.5% mutation score means nothing:** mutants only Core.Tests covers show as NoCoverage there.

## Survivor audits

| Repository | Audited | Real gap | Equivalent | Tool error | Not a survivor | Evidence |
|---|---|---|---|---|---|---|
| Argu | 20 of 149 (random) | 16 | 4 | 0 | — | [audit](audit/argu/survivor-audit.md) |
| FsToolkit | all 20 | 20 | 0 | 0 | — | [audit](audit/fstoolkit/survivor-audit.md) |
| FSharpLint | 20 of 171 (random) | 9 | 2 | 0 | 9 | [audit](audit/fsharplint/survivor-audit.md) |

- **Method:** a probe script calls the *instrumented* build once with no mutant and once with `INSTAR_ACTIVE=<id>`; a
  difference through the public API proves a mutant killable. Equivalence is argued from the code (and, for one
  FSharpLint mutant, a runtime check).
- **The gaps are mostly narrow:** output text and rule names, error paths (faulted and cancelled tasks), rarely used
  types (`int16`, `uint64`), argument repetition, wrapped usage lines. 13 of FsToolkit's 20 change only whether a
  caller blocks in a dynamic-path bind: killable, but a test author could reasonably skip them.
- **Sampling per test project overstates survivors.** FSharpLint's 20 came from two sampled projects; rerun through
  all three, 9 were detected by Core.Tests, which the samples never ran them against. A mutant's verdict is only final
  once every test project that covers it has run it.

## Failures and their causes

Every failure met in the trial, in the order found. "Fixed" means the change is listed in the next section.

| # | Where | What happened | Cause | Outcome |
|---|---|---|---|---|
| 1 | Argu, generator | Hung on `UnionArgInfo.fs` | FCS hangs converting the compiler-generated `Equals` of a union with `UseNullAsTrueValue` | Fixed: skip compiler-generated members; node budget per declaration |
| 2 | Argu, rollback | 5 innocent sites dropped, one per round | The Seq-swap lambda `unbox<seq<_>> (box xs)` broke type inference downstream (FS0008, FS0072, FS0001), and the errors landed on other sites | Fixed: generated `instarSeq1`/`instarSeq2` helpers; then 0 rounds |
| 3 | FSharpx, build | Paket 9.0.2 couldn't parse `net10.0` | Old Paket | Local patch: Paket 12.0.1 |
| 4 | FSharpx, coverage baseline | Failed intermittently | `Expect.isFasterThan` timing test, flaky under instrumentation and load | Local patch: `ptest` |
| 5 | FSharpx, warm host | Baseline 217 s, then 399 s, against 36 s cold | Per-check `MemoryMappedViewAccessor` calls in hot FsCheck loops | Fixed: raw-pointer MutantControl |
| 6 | FsToolkit, build | FS0247 | MTP's generated entry point uses `$(RootNamespace)`, which clashed with a module name | Local patch: `RootNamespace` |
| 7 | FsToolkit, generator | Referenced projects not built | Ionide loaded the first target framework (netstandard2.x) | Fixed: `--tfm` |
| 8 | FsToolkit, instrumented build | FS3512 | Mutants inside resumable code (`__stateMachine`, `__resumeAt`, …) | Fixed: skip resumable bindings (975 → 609 mutants) |
| 9 | FsToolkit, selection | Selecting an Expecto test by uid returned nothing | The VSTest bridge sends `Id=<guid>` for GUID uids; YoloDev's adapter supports only `FullyQualifiedName` and `DisplayName` filters | Fixed: retry by display name |
| 10 | FsToolkit, selection | Selected runs timed out early | Expected time summed solo runs, each with ~40 ms request overhead | Fixed: min(sum, whole-suite baseline) |
| 11 | FSharpLint, restore | NU1902/NU1903 as errors | `TreatWarningsAsErrors` when `Configuration != 'Debug'`, and a bare `dotnet restore` sets no configuration before `Directory.Build.props` | Fixed: restore with `-p:Configuration=Debug` |
| 12 | FSharpLint, rollback | FS3569 | A mutated `\|\|` in a `[<TailCall>]` function moved a recursive call out of tail position | Rollback dropped the one site, as designed |
| 13 | FSharpLint, warm host | Every request after the first returned one failed assembly node | NUnit 3.14's `InternalTrace.Initialize` throws on a second call; NUnit3TestAdapter's MTP runner reloads the framework per request. Reproduced in [`experiments/NUnitWarm`](experiments/NUnitWarm/); NUnit 4.6.1 and 5.0.0 work | Local patch: NUnit 5.0.0. Host guard against false kills |
| 14 | FSharpLint, coverage | Child processes' hits would be lost | FunctionalTest runs the console as a child; it inherits `INSTAR_COVERAGE_FILE` and overwrote the parent's file | Fixed: append |
| 15 | FSharpLint, per-test map | Host crashed with `TimeoutException` | Selecting the `[Explicit]` performance test by uid runs it; it exceeded the limit | Fixed: map only tests that passed in the baseline; a map timeout no longer crashes the host |
| 16 | Heat | Runs stopped by the owner (FSharpx twice, FSharpLint Core.Tests) | Sustained full load on a laptop | Chunked runs with pauses; samples instead of full runs |

## Changes to PoC code

PoC 2's benchmark was rescored after the first generator changes (compiler-generated members, node budget, Seq helpers,
`--project`) with identical results ([`results/poc2-regression`](results/poc2-regression/)). The two later changes, the
resumable-code skip and `--tfm`, have **not** been rescored yet; it was deferred because of laptop heat.

- **Generator** (`poc/typed-schemata/Generator`):
  - `--project <path>` (repeatable) selects the projects to mutate.
  - `--tfm <tfm>` loads multi-targeted projects for one framework.
  - Skips compiler-generated members; a 2,000,000-node budget per declaration, logged when hit.
  - Seq swaps go through the generated `instarSeq1`/`instarSeq2` helpers, which keep type inference intact.
  - Skips nodes inside resumable code.
  - Per-file timing traces on stderr.
- **MutantControl** (`poc/warm-host/MutantControl`):
  - Reads the active id through a raw pointer acquired once; a per-mutant hit map at offset 4 + id.
  - Appends to the coverage file, one write per process.
- **Host** (`poc/warm-host/Host`):
  - `--select-tests`: a per-test coverage map in the warm server (each test run alone, hit map read after), then
    each mutant runs only the tests that reached it, with a timeout scaled to their time. Tests that fail or time out
    alone send their mutants to the whole suite. Expecto tests are retried by display name.
  - Only tests that passed in the baseline are mapped and selected.
  - A failure on a node that isn't a baseline test is rerun with no mutant; if it fails again, the host stops
    (`FrameworkFailureException`) instead of recording kills.
  - `--sample N --seed S` and `--ids a,b,…` restrict the mutants run; the rest are reported as Ignored.
  - `--baseline-timeout-s`; the warm timeout is now `max(3 s, min(20 × baseline, 3 × baseline + 30 s))`.
  - Per-mutant outcomes file (`*.warm.outcomes.json`).
- **New here:** [`trial.sh`](trial.sh) (one repository end to end), [`summarize.fsx`](summarize.fsx) (merged
  report, summary, survivor sample), [`warm-vs-cold.fsx`](warm-vs-cold.fsx), [`compare-runs.fsx`](compare-runs.fsx),
  the chunked drivers [`fsharpx-step2.sh`](fsharpx-step2.sh) and [`fsharplint-run.sh`](fsharplint-run.sh), and two
  experiments: [`SelectProbe`](experiments/SelectProbe/) (what a framework does with each kind of filter) and
  [`NUnitWarm`](experiments/NUnitWarm/).

## Changes to the repositories

Recorded as patches in [`repos/`](repos/) and applied by `trial.sh`; never pushed.

- **Argu:** none. It already used xUnit v3 on MTP.
- **FSharpx.Collections:** .NET 10 SDK; Paket 12.0.1; Expecto 10.2.3 and YoloDev.Expecto.TestSdk 0.16.1 with MTP
  (`EnableExpectoTestingPlatformIntegration`); the test projects' own `[<EntryPoint>]` removed; one timing test
  pended.
- **FsToolkit.ErrorHandling:** .NET 10 SDK; YoloDev 0.16.1 with MTP; `net11.0` targets removed; `RootNamespace`
  for the generated entry point; the projects' own entry points excluded.
- **FSharpLint:** .NET 10 SDK; NUnit 3.14.0 → 5.0.0 and NUnit3TestAdapter 6.4.0 with `EnableNUnitRunner`; about
  1,000 classic asserts renamed to `ClassicAssert` (NUnit 4 moved them); three wall-clock performance tests marked
  `[Explicit]`.

The migration traps were generic: MTP's generated entry point, a project's
own `[<EntryPoint>]`, old Paket, `Microsoft.NET.Test.Sdk` left in, and for NUnit 3 an unusable warm server.

## What this means for Instar

- **L1/L2 (generator, build) is ready for real code.** Each of its failures was a specific F# construct, now handled
  (one still to be rescored on the benchmark, above).
- **L3 (host) is correct but needs cost control before it's usable on large suites.** In order of payoff:
  1. Per-test selection (done here) for ordinary mutants.
  2. Fresh-process mutants: run them in a fresh *server* with only the tests that reach them. That needs per-test
     coverage taken in fresh processes, or a cheaper over-approximation (the tests in assemblies that touch the
     module).
  3. Timeouts scaled to the selected tests for fresh-process runs too (5 × the whole suite now).
  4. Better `Lazy` detection (per-instance values aren't once-per-process).
- **Frameworks need a compatibility list,** not just "MTP": xUnit v3 selects by uid; Expecto only by display name;
  NUnit needs 4 or later for a warm server; graph filters were ignored by every framework tried.
- **Reports must say what was run.** A sampled or partial run is fine, but a survivor is only final once every test
  project covering the mutant has run it.
- **For the C# decision** (synthesis §4), see the synthesis.

## Reproducing

```sh
./trial.sh argu                                   # whole suite per mutant
EXTRA_HOST_ARGS=--select-tests ./trial.sh argu    # per-test selection
MODES=warm,cold ./trial.sh argu                   # warm and cold, compared
TEST_FILTER=Core.Tests SAMPLE=150 EXTRA_HOST_ARGS=--select-tests ./trial.sh fsharplint
```

`repos/<name>.env` names the repository path, the projects to build, mutate and test, and extra arguments.
Results go to `results/<name>/<run>/`; `raw/` is not committed. The repositories must be cloned to the paths in the
`.env` files first.
