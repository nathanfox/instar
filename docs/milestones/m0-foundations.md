# M0: Foundations

- **Date:** 2026-12-09
- **Status:** done 2026-12-10. All five exit criteria met ([results](#exit-criteria-results))
- **Parent:** [product plan §5](../product-plan.md#5-milestones), milestone M0 (size S)
- **Goal:** a repository that builds, tests, packs and installs `instar` as a dotnet tool on Linux, Windows and
  macOS, with the project layout, conventions and CI that M1–M5 build on. No mutation-testing features yet.

## Exit criteria

From the product plan, made checkable:

1. `dotnet tool install --add-source <local feed> instar` installs, and `instar --version` and `instar --help` run, on
   Linux, Windows and macOS in CI.
2. CI builds the solution and runs the unit tests on every push and pull request.
3. The layout in [product plan §4](../product-plan.md#4-architecture) exists, with empty or stub projects where M1+
   will add code.
4. `CONTRIBUTING.md` describes the DCO, and CI rejects commits without `Signed-off-by`.
5. Package versions are current on NuGet at the time of the milestone, and pinned centrally.

## Decisions

**Settled by the owner on 2026-12-10: every decision takes the recommended option.** The options considered are
kept below as the record. Facts were checked on 2026-12-09.

### D1. Visibility and CI budget

The repository is **private**. GitHub Actions minutes are free and unlimited for public repositories, but limited
per month for private ones, and macOS and Windows runners use minutes faster than Linux (check GitHub's current
billing for the exact multipliers).

| Option | For | Against |
|---|---|---|
| **A. Private; Linux CI on every push, the full three-OS matrix on pull requests to `main` and nightly** (recommended) | Stays private until there's something to show; keeps minutes low | A Windows- or macOS-only break shows up later |
| B. Private; all three OSes on every push | Earliest signal | Uses minutes fastest |
| C. Public now | Free CI; early feedback | Publishing before v0.1 works |

*Revised by the owner on 2026-12-12 (M1 T10), once the benchmark job made full matrices costly: macOS leaves the
nightly and pull requests and runs only on demand, with the benchmark script run locally on macOS (the owner's
laptop) at the end of each task. Linux and Windows stay nightly. The full matrix returns when the repository goes
public.*

Either way, heavy acceptance runs (FSharpLint, FSharpx) don't belong in Actions minutes. They run on demand on
other hardware, chosen at M1 ([product plan §11](../product-plan.md#11-open-decisions)).

### D2. Operating systems for v0.1

**Recommended:** all three. The warm host has Unix-specific code (the PoC 1 `SIGSTOP` trap), and Windows path and
process handling differ. Finding problems in M0, on an empty tool, is cheapest. The alternative is Linux and macOS
first, with Windows in M5.

### D3. .NET version and FSharp.Compiler.Service

Current releases:

| | .NET 10 | .NET 11 |
|---|---|---|
| Support | LTS | STS |
| Latest SDK | 10.0.405 (this machine: 10.0.401) | 11.0.101 |
| End of support | 2028-11-14 | 2028-11-14 |
| F# compiler service | FCS 43.13.405 (F# 10) | FCS 43.14.102 (F# 11) |

Instar's own runtime and the compiler service it bundles are separate choices. The compiler service matters more:
it must understand the user's F# code, and a newer one reads older language versions too.

**Recommended:**

- **Instar targets `net10.0` with `RollForward=Major`,** so it runs on .NET 10 and on 11. *Revised in M1 T9:
  `RollForward=LatestMajor`, so it runs on the newest runtime installed: project loading brings the MSBuild of the SDK
  the repository selects into Instar's process, and SDK 11's MSBuild needs .NET 11.*
- **It bundles FCS 43.14.102,** so it can analyze F# 11 code as well as F# 10.
- **`global.json` pins SDK 10.0.4xx** for Instar's own build, with `rollForward: latestFeature`.
- **CI runs with both SDK 10 and SDK 11** from M1, when there is F# analysis to test.

The constraint this creates for M1: Instar's generated code is compiled by the **user's** compiler, which may be
F# 10. Generated code must stay within the user's language version. The benchmark and acceptance runs on both SDKs
check that.

The alternative is FCS 43.13.405, matching the PoCs exactly, with a later move. But then F# 11 users would be
unsupported from day one.

### D4. From `poc/` to `src/`

| Option | For | Against |
|---|---|---|
| **A. Copy into `src/` as M1 needs each piece; `poc/` stays frozen as the record** (recommended) | The PoCs, their READMEs and the trial stay reproducible; the product code is written to product standards rather than inherited | Two copies of some code for a while |
| B. Move `poc/` code into `src/` | One copy | The PoC write-ups would point at code that has changed under them |

M0 itself copies only `MutantControl`, which is tiny and stable. The generator and host move in M1.

### D5. Packages, names and versions

- **Tool package `Instar`, command `instar`.** The name is free on NuGet (checked 2026-12-09).
- **Runtime package `Instar.MutantControl`** (also free). *Revised by M1 decision D3: the DLL ships inside the tool
  and is referenced by path, so this package won't be published.* Users never install it; Instar injects it into the
  instrumented build. It's published so that builds can restore it.
- **Versions:** SemVer, starting at `0.1.0-alpha.N`, taken from git tags by [MinVer](https://github.com/adamralph/minver)
  (Apache-2.0, a build-time-only dependency). Releases are tagged; everything else is a pre-release.
- **Reserve both ids** by publishing a placeholder only when going public (D1). Not before.

### D6. Conventions

- **Languages:** the CLI, config, generator and report are F#. The host and `MutantControl` stay C#, as in the
  PoCs, for technical reasons:
  - **`MutantControl` must have no dependencies.** It is loaded into the user's test process. Every F# assembly
    references FSharp.Core, and one built against a newer FSharp.Core than the project pins could fail to load or
    force a version conflict. A netstandard2.0 C# library with no package references can't clash with anything.
    It is also on the hot path: every mutation site calls it, and it reads the memory-mapped control file through
    a raw `byte*` in `static readonly` fields that the JIT can fold. F# can do this with `NativePtr`, but less
    cleanly, and only the C# version has been measured.
  - **The host has no choice.** The MTP server-mode client ships as
    `Microsoft.Testing.Platform.ServerMode.Client.Sources`, a source-only package of C# files that can only be
    compiled into a C# project.

  A side benefit of the mixed solution: Instar can run both its F# engine and the Stryker.NET merge on itself.
- **CLI parsing:** [Argu](https://github.com/fsprojects/Argu) (MIT). It's the idiomatic F# choice, and the trial
  showed its test suite is solid.
- **Instar's own tests:** xUnit v3 on MTP, for both languages. In the trial it was the framework with the best
  per-test selection (by uid), which matters once Instar tests itself.
- **Build settings:** central package management (`Directory.Packages.props`), `Directory.Build.props` with warnings
  as errors, nullable reference types in C#, deterministic builds, and an `.editorconfig`.
- **Formatting:** Fantomas for F#, `dotnet format` for C#, both checked in CI.

### D7. DCO enforcement

**Recommended:** a small GitHub Actions job that fails a pull request if any commit lacks `Signed-off-by`. It's
self-contained, with no third-party app to install on a private repository. The alternative is the DCO GitHub App.

## Tasks

Each task ends with something that can be checked. **T1 is done in plan mode,** since it lays out the repository;
the others go straight ahead.

| # | Task | Depends on | Done when |
|---|---|---|---|
| T1 | **Repository skeleton:** `Instar.slnx`; `global.json`; `Directory.Build.props`; `Directory.Packages.props`; `.editorconfig`; empty projects under `src/` and `tests/` per the plan's layout; `.gitignore` updated | D3, D4, D6 | `dotnet build` and `dotnet test` succeed on the empty solution |
| T2 | **`MutantControl` copied** from `poc/warm-host` into `src/Instar.MutantControl` (netstandard2.0, `AllowUnsafeBlocks`), with unit tests for the switch, the hit map and the coverage-file append | T1 | Tests pass; the PoC copy is untouched |
| T3 | **CLI shell:** `instar --version`, `--help`, and stub commands `run`, `estimate`, `rank`, `report`, `doctor` that print "not implemented yet" and exit with a distinct code | T1, D6 | Unit tests on argument parsing; manual run prints help |
| T4 | **Packaging:** `PackAsTool`, `ToolCommandName=instar`, MinVer versions; a script that packs to a local feed, installs the tool into a temp folder, and runs `instar --version` | T3, D5 | The script passes locally |
| T5 | **CI:** a workflow that restores, checks formatting, builds, tests, packs, and runs the install script, on the matrix chosen in D1 and D2 | T4, D1, D2 | Green on every OS in the matrix |
| T6 | **Contribution rules:** `CONTRIBUTING.md` (DCO, build and test commands, conventions, including why the host and `MutantControl` are C# — see D6) and the DCO check job | T5, D7 | A test PR without sign-off fails the check; one with it passes |
| T7 | **Acceptance suite data:** `acceptance/` holds the four trial repositories' pinned commits and patches (copied from `poc/real-world-trial/repos`) and a README on how M1+ will run them. No runs in M0 | T1 | Files in place; README explains the plan |
| T8 | **Close M0:** update this document's status and the product plan; note anything M1 inherits | T1–T7 | Exit criteria 1–5 checked and recorded below |

## Not in M0

- Any generator, host, report or AI code (M1–M4).
- Running the benchmark or the acceptance suite (M1 onward).
- Publishing to NuGet.

## Exit criteria results

Checked 2026-12-10.

| # | Criterion | Result | Evidence |
|---|---|---|---|
| 1 | The tool installs from a local feed, and `instar --version` and `--help` run, on Linux, Windows and macOS in CI | **Met** | `scripts/test-install.sh` passed on all three in full-matrix runs 48571305150 and 48588960026. It also checks a stub command's exit code and a usage error |
| 2 | CI builds and runs the unit tests on every push and pull request | **Met, with one deliberate exception** | Linux on every push, all three OSes on pull requests to `main`. Changes to Markdown and `docs/` alone skip the build (added in T6 to save minutes); the DCO check still runs on them |
| 3 | The plan's layout exists, with stub projects where M1+ add code | **Met** | `src/` has the plan's 8 projects, `tests/` one per project (plus the MutantControl probe), and `bench/` and `acceptance/` exist. Config, Generator, Build, Host, Report and Ai are placeholders |
| 4 | `CONTRIBUTING.md` describes the DCO, and CI rejects commits without `Signed-off-by` | **Met; rejection can't block a merge yet** | Test PR #1 (unsigned) failed the DCO check; PR #2 (signed) passed. GitHub Free has no branch protection for private repositories, so the failing check is visible but not enforced |
| 5 | Package versions are current on NuGet and pinned centrally | **Met** | On 2026-12-10, every package (FSharp.Core 11.0.102, Argu 6.2.5, MinVer 8.0.0, xunit.v3 4.0.4) and tool (Fantomas 8.1.3, dotnet-stryker 5.2.0) is NuGet's latest stable. Packages are pinned only in `Directory.Packages.props`, tools in `dotnet-tools.json`; no project sets a version. The workflow actions are on their latest majors |

## Carried forward

### To M1

- **Framework filtering in `MutantControl`** (review finding 5). Once-per-process detection skips frames in assemblies whose names start with `System`, `Microsoft`, `NUnit` and others, so a user assembly such as `SystemMonitor.Core` is wrongly skipped. Matching only `name` or `name.` would instead treat `NUnit3.TestAdapter` and `MSTestAdapter.PlatformServices` as user code. The fix needs the same per-framework validation the trial did, so it belongs with M1's acceptance runs.
- **SDK 11 in CI.** `global.json` pins SDK 10.0.4xx, so the SDK 11 run M1 adds must override it.
- **FCS 43.14.102 arrives with the generator.** FSharp.Core is already pinned to the 11.0.102 it requires. Generated
  code must still compile with a user's F# 10 compiler (D3); the benchmark and acceptance runs on both SDKs check it.
- **The PoC 2 benchmark hasn't been rescored** since the trial's generator changes (resumable-code skip, `--tfm`).
  M1's benchmark criterion (at least 92% of sites, no wrong verdicts) is the first check after them.
- **Acceptance hardware** for long runs is still open (product plan §11): decide at M1.
- **Per-command help.** `instar run --help` shows the main help until the commands get options of their own.
- **Exit code 1** is reserved for "score below the threshold", which M1's `run` implements.
- **Placeholders.** Each `Placeholder` type and its smoke test go when the project's first real code lands.
- **CI costs.** A full matrix uses about 30 minutes of the Free plan's 2,000 a month, a push about 2.
- **Bad control inputs in `MutantControl`** (M0 closing review). A missing or unreadable `INSTAR_MUTANT_FILE` makes
  every instrumented call throw, so every test fails. A malformed `INSTAR_ACTIVE` is ignored, so no mutant is active.
  Either way a host bug would show up as wrong verdicts: false kills or false survivors. The host already guards
  against both: it creates the control file before starting the process, and runs a baseline under the same
  environment, mapping only tests that pass it. M1's host must keep that guard, and should also reject a run whose
  activated mutant never executed (the hit map shows it).

### Before going public

- Publish to a fresh GitHub repository, not this one made public: GitHub can still serve orphaned commits by hash.
- Make the CI and DCO checks required (branch protection becomes available). CI skips Markdown- and docs-only pull
  requests, and a skipped workflow never reports a status, so a required CI check would block those forever: add an
  always-running job that reports success for them first.
- The NuGet and trademark check on the name (product plan §11), then reserve the `Instar` and
  `Instar.MutantControl` package ids (D5).

## Progress

| Task | Status | Notes |
|---|---|---|
| T1 | Done 2026-12-10 | `Instar.slnx` with 8 src and 8 test projects (one smoke test each). FSharp.Core pinned to 11.0.102, the exact version FCS 43.14.102 requires; SDK 10.0.401 builds against it with no warnings. Boundary `Directory.*.props` files in `poc/` and `bench/` keep the root build settings out of them. Fantomas 8.1.3 added to the tool manifest. M1 note: `global.json` pins SDK 10.0.4xx, so the SDK 11 CI leg must override it |
| T2 | Done 2026-12-10 | `MutantControl.cs` copied unchanged from `poc/warm-host` (byte-identical; fixes since, see the review row). 12 tests run it in a child process (`tests/Instar.MutantControl.Probe`), since it reads its environment once per process and writes coverage at exit: the switch (none, `INSTAR_ACTIVE`, the control file, live switching, precedence), the hit map (marking, clearing, out-of-range ids, no map) and coverage (hits, static-initializer and `Lazy` once-per-process, appending across processes). Checked by hand-mutating MutantControl four ways: each was caught. The test project's root namespace is `Instar.MutantControlTests`, because a namespace `Instar.MutantControl` clashes with the class |
| T3 | Done 2026-12-10 | Argu 6.2.5 CLI: `--help`/`-h`, `--version`, and stubs `run`, `estimate`, `rank`, `report`, `doctor` that name the milestone delivering them. Exit codes fixed in `ExitCode.fs`: 0 success, 1 reserved for below-threshold (M1), 2 usage error, 3 not implemented. Help goes to stdout, errors and usage to stderr. 13 tests through `CommandLine.run` with captured output; three hand-made breakages each caught. `--version` shows `1.0.0+<commit>` until MinVer (T4) |
| T4 | Done 2026-12-10 | Two packages: `Instar` (dotnet tool, command `instar`) and `Instar.MutantControl` (netstandard2.0, no dependencies). MinVer 8.0.0 versions from `v`-prefixed tags; untagged commits are `0.1.0-alpha.<height>` (now `0.1.0-alpha.33`). `scripts/test-install.sh` packs to a temporary feed, installs the tool into a temporary folder with a private package cache, and checks `--version`, `--help`, a stub command and a usage error; a copy with a wrong expectation fails. Notes for T5: CI must check out full history (`fetch-depth: 0`) or MinVer can't count height; the script sets `DOTNET_ROOT` from the `dotnet` in use on Linux and macOS |
| T5 | Done 2026-12-10 | `.github/workflows/ci.yml`: restore, format checks (Fantomas, `dotnet format`), Release build, tests, then `scripts/test-install.sh`. Linux on every push; Linux, Windows and macOS on pull requests to `main`, on demand, and nightly, but only when `main` changed in the last 25 hours. First full matrix (run 48571305150) green on all three: 31 tests and the install check each. Job times: Linux 1m45s, Windows 3m46s, macOS 1m26s, so about 30 billed minutes per full matrix (Windows ×2, macOS ×10) and 2 per push. `.gitattributes` keeps text files LF on Windows runners; recorded results are exempt |
| Review T1–T5 | Done 2026-12-10 | `/code-review` (medium) on commits 6ec6558..75d5f58: 7 findings, each checked. Fixed: (1) concurrent coverage appends lost or garbled lines. A new test with 8 probes exiting together failed 4 of 5 runs on macOS with the old `AppendAllText`, and passes 10 of 10 now that each process takes the file exclusively, retries, writes once, and never fails the process. (2) A set-but-empty `INSTAR_COVERAGE_FILE` turned recording on without writing it; empty now means off. (3) The `TargetFramework` default in `Directory.Build.props` was unconditional in practice and would have silently single-targeted a multi-target project; each project now states its own. (4) The once-per-process stack walk now pins its frames with `NoInlining`. (6) Test cleanup waits for a killed probe before deleting its mapped file. Also removed a dead CLI branch. Not covered by tests: (2) and (4), which change no visible output. Deferred: (5), see Carried to M1. Dismissed: SDK selection from `global.json` in CI (`10.0.x` always satisfies it). `MutantControl.cs` now differs from the PoC copy, which stays frozen (D4) |
| T6 | Done 2026-12-10 | `CONTRIBUTING.md`: DCO (sign, check locally, fix), build and test commands, layout, conventions (incl. why the host and `MutantControl` are C#), CI, pull requests. `scripts/check-dco.sh` requires a `Signed-off-by` with the author's email on every non-merge commit in a range; `.github/workflows/dco.yml` runs it on every pull request. Test PR #1 (unsigned) failed the check and PR #2 (signed) passed; both closed unmerged and their branches deleted. CI now skips changes to Markdown and `docs/` alone, so neither test PR ran the matrix. GitHub Free has no branch protection for private repositories, so the check reports but can't block a merge: when the repository goes public, make the DCO and CI checks required |
| T7 | Done 2026-12-10 | `acceptance/` has a folder per trial repository: `repo.json` (URL, full commit SHA, projects, test assemblies, analysis framework, trial settings, reference run, notes) and, for FsToolkit, FSharpx and FSharpLint, `local.patch`, copied unchanged and checked to apply cleanly to its pinned commit. Argu and FsToolkit get `expected-verdicts.tsv` (559 and 609 mutants), extracted by `extract-expected.fsx` from the reference runs 20261208-130939 and 20261208-092004, keyed by file, location, mutator and replacement (unique in both), because product mutant ids may differ from the PoC's. The README sets M1's comparison: same mutants, same class (detected: Killed, Timeout, RuntimeError; Survived; NoCoverage), with exact-status changes inside the detected class reported but not failed. FSharpx and FSharpLint have no expected verdicts (only sampled); their first full M2 runs become the reference. No runs in M0 |
| Closing review | Done 2026-12-10 | `/code-review` (medium) on all of M0 (6f28b7a..b77487a): 9 findings. Fixed: the DCO check ran the pull request's own copy of `check-dco.sh`, so a pull request could pass by editing it. It now uses `pull_request_target`, which runs the base branch's workflow and script and only reads the pull request's commits. Test PR #3 (an unsigned commit that also edits `check-dco.sh` to `exit 0`) still failed the check, which ran `main`'s copy; closed unmerged. MutantControl's flush retried permanent errors (such as a missing directory) for about 10 s at every process exit; it now gives up at once, and a new test that took 10.6 s with the old code now passes in under 5 s. `test-install.sh` finds `DOTNET_ROOT` from `dotnet --list-runtimes`, so version-manager shims work. `extract-expected.fsx` sorts end positions numerically; both TSVs are unchanged. Recorded: bad control inputs (Carried to M1) and the docs-only skip versus required checks (Before going public). Dismissed: "F# `lazy` is never flagged once-per-process", disproved by printing the stack inside a `lazy` (the user's closure sits next to `System.Lazy`, with no FSharp.Core frame) and by the trial (Argu's `lazy` values were flagged); and framework-name filtering, already deferred to M1 |
| T8 | Done 2026-12-10 | Exit criteria checked against evidence (CI runs, test PRs, NuGet versions, the layout) and recorded above, with what M1 and going public inherit |
