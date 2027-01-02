# M5: Hardening and release

- **Date:** 2026-12-23
- **Status:** proposed 2026-12-23; decisions D1–D7, the exit criteria and the review levels settled 2026-12-25,
  every recommendation accepted (D1 as recorded under it)
- **Parent:** [product plan §5](../product-plan.md#5-milestones), milestone M5 (size M): "Acceptance suite green on
  all three OSes; docs; `instar doctor`; v0.1 published"; §2 (what v0.1 is), §6.4 (framework compatibility and
  `doctor`), §10 (risks) and §11 (the name check)
- **Goal:** v0.1 on nuget.org, installable with `dotnet tool install -g Instar` on Linux, Windows and macOS, from a
  public repository. Its acceptance suite passes on all three systems as D2 defines it, `instar doctor` explains what
  stops a run, and the docs cover what a new user needs. What each milestone left for the release is fixed, or
  deferred with its reason.
- **Inputs:** product plan §2, §5, §6.4, §10 and §11; M0's [Before going public](m0-foundations.md#before-going-public)
  and D5 (packages, names and versions); the hardening items in M1's [To M2](m1-fsharp-engine.md#to-m2), M2's progress
  notes, M6's [To M4 and later](m6-mutators.md#to-m4-and-later) and M4's [To M5 and later](m4-ai-ranking.md#to-m5-and-later);
  `acceptance/README.md`; `.github/workflows/ci.yml`.

## What M5 starts from

Checked on 2026-12-23 ([Facts checked](#facts-checked-on-2026-12-23)):

- **v0.1's features are built.** The F# engine (M1), cost control (M2), the new mutators (M6), and reading Stryker.NET's
  reports and ranking survivors with AI (M4). §2's four items are in; nothing in §2's "Not in v0.1" is.
- **Tests:** 888, all passing on macOS with SDK 10. `scripts/benchmark.sh`: EdgeCases 91.75% (279 of 297 correct, no
  false kills or survivors), EdgeCasesPaket 3 of 5.
- **CI is off until 2027-01-01.** The workflow is disabled and its schedule commented out: December's minutes are 97%
  used (about 63 left of 2,000), as the repository is private. The nightly ran Linux (SDK 10 and 11) and Windows
  (SDK 10): build, unit tests, `test-install.sh` and the benchmark. macOS ran on demand only.
  - The last nightly, 2026-12-19, failed on Windows. Its fix (8f927c6) has run only on Linux.
  - Since then nothing has run on Windows: the end of M6 and all of M4.
  - The `stryker-latest` job (M4 T7) waits for the schedule to return.
- **The acceptance suite has run on Linux only**, apart from M1's runs of Argu and FsToolkit on the macOS laptop. It
  runs on the on-demand Azure VM (`Standard_D16as_v6`, 16 vCPUs, Linux). The full runs take Argu 2.4 minutes,
  FsToolkit 5.1, FSharpx.Collections 93 and FSharpLint 138 (M6's close). On a 4-vCPU CI runner the two long ones would
  pass GitHub's 6-hour job limit or come near it.
  - `acceptance/run.fsx` compares only complete runs: a sampled run (`--sample-per-class`) writes `run.md` and isn't
    compared.
  - Nothing of it has run on Windows.
- **`instar doctor` is a placeholder.** The command parses and prints that it's planned for M5. §6.4 lists what it
  should check.
- **Packaging:**
  - The tool is the `Instar` package (command `instar`), versioned by MinVer from git tags. No tag exists yet, so
    every build is `0.1.0-alpha.N`.
  - The runtime switch ships inside the tool, and the third-party notices are packed.
  - The metadata has the authors, copyright, MIT license and tags. It has no repository or project URL and no readme
    in the package.
- **The name:** `Instar` and `Instar.MutantControl` are free on nuget.org: the registration index gives 404 and a
  search finds nothing (2026-12-23). The name was settled in T8.
- **Before going public** (M0, still open):
  - publish to a fresh GitHub repository, not this one made public, since GitHub can serve orphaned commits by hash;
  - make the CI and DCO checks required, with a job that reports success for docs-only changes, which CI skips;
  - the name check, then reserve the package id;
  - restore the full CI matrix (M0 D1: macOS returns to the matrix when the repository is public).
- **Public repositories' CI is free** on GitHub's standard runners, Windows and macOS included (M0 D1's reason for
  the minutes' care), so going public changes what D2 can afford.

## The first Windows session, 2026-12-25

`scripts/vm-run-windows.sh --hours 1 argu tests` on Windows 11 Enterprise 25H2 (build 26200), `Standard_D16as_v6`. About
27 minutes of VM, about $0.33, the resource group deleted. An attempt before it, the same day, made the VM but never
reached SSH: Windows Firewall's rule for OpenSSH, as Windows 11 makes it, didn't admit the connection, so the setup now
makes its own rule (c004bd6, 5903008). It cost about $0.30.

**What ran on Windows for the first time:**

- Instar installed from its package and ran a full mutation run;
- `acceptance/run.fsx` cloned Argu and applied its patch;
- Microsoft.Testing.Platform's test processes ran warm and fresh;
- the full `dotnet test`: 888 tests, 855 passed, 6 failed, 27 skipped. The skips are for reasons the tests give: the
  fake `claude` is a POSIX script, Unix file modes, `sleep`. Host (1 min 49 s), Generator, Build, Report, Config, Ai
  and MutantControl all passed.

**Argu: 792 mutants, every key matched, none missing or extra; FAIL on 2 class changes, both explained.**

- `src/Argu/Utils.fs` 330:33 Arithmetic went from Survived to NoCoverage, and 331:19 Numeric `81` from NoCoverage to
  Survived. That's Argu's `getDefaultCharacterWidthSafeMin80`: `try Console.WindowWidth - 1 with _ -> 80`.
- The session runs without a console, as it's started through WMI so that it outlives the SSH connection. So
  `WindowWidth` throws, and Argu's fallback runs where on the Linux VM the subtraction did. That's Argu's code taking
  another path in another environment, not a wrong verdict.
- Either the session gets a console, or the two go in Argu's `variable.tsv` with both statuses: D2's question for
  T6.
- 7 Timeout-to-Killed moves, inside the detected class, were reported and not failed. The run took 2.4 minutes, the
  same as on Linux.

**The 6 failures, T3's starting list:**

- **`RankPromptTests`, 3 tests:** they expect POSIX full paths (`/work/repo/src/Lib/Lib.cs`) where Windows gives
  `C:\work\repo\src\Lib\Lib.cs`. The tests' expectations, most likely; to check that the prompts' own file names stay
  relative and `/`-separated.
- **`RankingTests`, 2 tests:**
  - `ranking.json` gives a report's path with `/` (`C:/instar/...`) where the test expects the path as given, with
    `\`. The reader normalizes `\` to `/`: decide which is right.
  - The console test got the plan but no ranked list, so a ranking may not have run there. To investigate first: it
    could be a real Windows failure on the ranking's path.
- **`BenchmarkTests`, changed-code scope:** every mutant should be on the one line the test changes, but on Windows
  they're on lines 8, 10, 13 and 15. The test rewrites `Stock.fs` with `File.WriteAllLines`, which writes CRLF to a
  file committed with LF, so git sees every line changed. Most likely the test's doing, not Instar's; to confirm by
  keeping the file's line endings.

**Fixed, the same day (ce5b0a7), all six in the tests:**

- The ranking ran on Windows: the console test's exit code was 0. Its check failed on the text, as did the other four
  ranking tests'. They expected the fixtures' POSIX paths (`/work/tiny/...`) as written, and Windows takes
  `/work/tiny` as rooted but not fully qualified, so `Path.GetFullPath` gives it the current drive. The tests now
  expect the path as the system makes it (`RankTests.shownFull`), and `ranking.json`'s report path with `/`.
- The benchmark test now inserts its comment in place, keeping the file's LF line ends.
- **Checked on Windows 11 by a second session** (`tests` only, about 25 minutes of VM, about $0.30): 888 tests, 861
  passed, none failed, 27 skipped (the POSIX-only tests).
- **Left for M5:** a report made on another system (Linux CI's `/work/...`), ranked on Windows, has its files named
  with an invented drive (`C:/work/...`), a place that doesn't exist on that machine. That's cosmetic, as those files
  aren't on the machine anyway; whether to show such paths as the report gives them is T4's call.

**Smaller things seen:**

- MinVer warns in every project and builds `0.0.0-alpha`, as the session's copy of the repository has no `.git`.
  Harmless for the tests; a `git bundle` instead of a tar would keep the version.
- The session's log starts with a UTF-8 byte-order mark (Windows PowerShell 5.1's `-Encoding UTF8`).

## Exit criteria

Proposed. Each is checkable by a run or a record:

1. **CI green on three systems.** On the release commit, on Linux, Windows and macOS with SDK 10, and on Linux with
   SDK 11: the build, the full `dotnet test` (none skipped for want of a tool, the ranking's process tests included),
   `scripts/test-install.sh` and `scripts/benchmark.sh`.
2. **Acceptance on three systems,** as D2 settles it. Every run compared against its expected verdicts (`run.fsx`),
   with no unexplained difference.
3. **`instar doctor`.** Each check of D3 is tested, passing and failing. On each acceptance repository and the
   benchmark it finds nothing wrong; on a VSTest-only test project and an NUnit 3 project it names the problem and the
   fix. It never builds anything or sends anything.
4. **Docs.** A new user can install, run, read the report and turn on ranking from the README alone, and every
   setting in `instar.json` is documented (D6). A CHANGELOG gives v0.1.0's contents and known limits.
5. **Published.** The name check is done and recorded. `v0.1.0` is tagged in the public repository and published to
   nuget.org. `dotnet tool install -g Instar` from nuget.org installs a tool that runs `instar --version` and the
   benchmark on all three systems.
6. **Inherited items settled.** Every item in [What M5 inherits](#what-m5-inherits) is fixed with a test, or deferred
   with its reason in the CHANGELOG's known limits (D4).
7. **Nothing lost.** `scripts/benchmark.sh`, the full `dotnet test` and `tools/poc-parity` as at M4's close (SDK 10).

## Decisions

**Settled by the owner on 2026-12-25: D1–D7 take the recommended option,** D1 with the details recorded under it,
and the exit criteria and the review levels (D7 A: high for T1 and T9) as proposed. Each table puts the recommended
option first, and the options considered and set aside after it.

### D1. Going public: when, and with what history

M0's rule stands: a fresh repository, not this one made public. What's open is when, and what goes in it.

| Option | For | Against |
|---|---|---|
| **A. A fresh public repository before the release's CI, with `main`'s history pushed as it is: only commits reachable from `main`, so no orphaned objects. First a scan of every file and commit for machine paths, secrets and personal details (T1), and a check by the owner that the commits' author and sign-off details are the ones meant to be public. CI then runs there, free, on all three systems; the package is published only after it's green** (recommended) | Three-system CI and acceptance cost no minutes; the milestone documents' commit hashes keep working; the DCO sign-offs stay with their commits | The work is visible before the release; the history must be scanned first |
| B. As A, but one squashed initial commit | Nothing of the history to scan | The documents' commit references (about 70 in `docs/`, and 11 in commit messages) break; the sign-offs are lost |
| C. Release from the private repository, public after | Nothing visible before v0.1 | Three-system CI on private minutes (about 2,000 a month; Windows counts twice, macOS ten times); the long acceptance runs can't use Actions at all |

The private repository stays as it is, as the record. The trial repositories' clones and the `.vm-runs/` reports are
never in git, so they aren't affected.

**Settled** (the owner, 2026-12-25): **A**, a fresh public repository with `main`'s history pushed as it is.

- **The facts checked** (2026-12-25): 188 commits on `main`, about 1 MB packed, one author and one email
  throughout. Besides `main`: three `dco-test/*` branches, their three closed test pull requests (#1–#3), 110 Actions
  runs and no issues or tags.
- **Why fresh, though this repository is clean:** making it public would also publish what GitHub keeps beside the
  branches. Some of that owners can't remove: the pull requests' pages and refs (`refs/pull/*`), which only GitHub
  Support can delete, and any commits no branch reaches, which GitHub serves by hash and lists only in its activity
  log, as a force push's old head. A fresh repository holds exactly what is pushed, so T1's scan covers everything that
  goes public. Pushing `main` keeps every commit's hash, so blame, bisect and the documents' citations keep working.
- **The email** in every commit and sign-off may be published as it is (the owner's GitHub repositories use it), so no
  history is rewritten.
- **The name:** this repository is renamed (for example to `instar-private`) and kept private as the record, with its
  CI history and test pull requests. The new public repository takes `instar`, so `github.com/nathanfox/instar` names
  it.

### D2. What "acceptance green on three systems" means

| Option | For | Against |
|---|---|---|
| **A. Argu and FsToolkit complete on Linux, Windows and macOS, in CI (public: free). FSharpx.Collections and FSharpLint complete on Linux (the VM, as their references were made), and sampled on Windows and macOS in CI, each sample compared against the expected verdicts: `run.fsx` learns to compare a sample's mutants. Each long repository's sample is about 300 mutants, spread over its cost classes** (recommended) | Every repository and framework (xUnit v3, Expecto, NUnit, FsCheck, Paket) runs on every system; the long runs stay on hardware that fits them; no Windows VM to script | A sample can miss a system-specific failure in the mutants it skips |
| B. All four complete on all three systems: a Windows VM session for the long two (a new script, Windows VM rates), and the macOS laptop for 4 hours | Complete coverage | A Windows VM script to write; hours of laptop; more VM cost |
| C. Argu and FsToolkit on three systems; the long two on Linux only | Least to build | FSharpLint's NUnit and FSharpx's Paket never run on Windows or macOS |

*Since proposed (2026-12-24):* `scripts/vm-run-windows.sh` is written, the Windows VM script B needed. It defaults to
Windows 11 Enterprise, as developers use, at the Linux rate where a dev/test offer allows it
($0.726 an hour on `Standard_D16as_v6`), with Windows Server 2025 as an option ($1.462). It also runs the full `dotnet test` and the
benchmark there, so it serves T3 as well as D2. With it, B's Windows half costs at least about 4 hours of VM for the two
long repositories (their Linux times; Windows, with Defender on, may be slower), about $3 or more with Windows 11. macOS would still be the laptop's 4 hours. Two sessions ran on 2026-12-25 ([The first Windows session](#the-first-windows-session-2026-12-25)). The owner kept A; the script serves T3 and T6's checks on Windows.

*Settled with T6's plan (the owner, 2026-12-31):* a sample is 300 mutants chosen at random from all of them
(`instar run --sample 300`), not a number for each cost class: `--sample-per-class` samples in each test project, so a
mutant that another project reaches too often ends without a final verdict. And Argu's two mutants around
`Console.WindowWidth` go in its `variable.tsv` with both statuses, on every system.

### D3. What `instar doctor` checks

§6.4's list, made concrete.

| Option | For | Against |
|---|---|---|
| **A. Without building or sending anything, in the folder's solution:** <br>- the .NET SDK (10 or later; what global.json selects and whether it's installed);<br>- the solution found;<br>- each test project's platform: MTP, or VSTest-only with the migration steps;<br>- its framework and version: xUnit v3, NUnit 4 with adapter 6.x (NUnit 3 refused, with the upgrade), MSTest, TUnit, Expecto with YoloDev's adapter and its version;<br>- the migration traps: `Microsoft.NET.Test.Sdk` left in, a project's own `[<EntryPoint>]` or `GenerateProgramFile`, old Paket;<br>- multi-targeted libraries, naming the framework a run would pick and `--target-framework`;<br>- `instar.json` read and valid;<br>- for C#: Stryker.NET found (optional);<br>- for ranking: `ai.command` found, and its version, which needs no consent as nothing is sent.<br>Each check prints ok, warning or problem with its fix; exit 4 if a problem would stop `instar run`, else 0** (recommended) | One command answers "why won't it run"; every check is one a real user hit in the trial or the acceptance work; nothing slow, nothing sent | The most to build and test of the three |
| B. The SDK and MTP checks only | Small | Leaves out the framework traps the trial found |
| C. No `doctor`: the same in the docs | Nothing to build | The plan promises it (§2, §6.4), and VSTest-only users get no help at the point of failure |

**Details settled** (the owner, 2026-12-29, on T5's plan), where A was unclear or can't be done without a build:

- **A project that isn't restored** gets a warning: restore it, then run `doctor` again. Only the restored packages'
  build files say whether a project is on Microsoft.Testing.Platform. `doctor` doesn't restore, as that downloads
  packages and runs Paket, and it isn't a problem, as `run` restores for itself. A restore that no longer matches
  the project gets the same warning.
- **SDK 8 and 9** get a warning, as untested, not a problem: a run on a solution of two functions worked on both.
- **A VSTest-only project** is a problem when `tests` names it or no test project on Microsoft.Testing.Platform is
  left, else a warning.
- **`ai.command`'s version** is asked only of the default, `claude`, found on `PATH`. A cloned repository's
  `instar.json` can name any other command, by a path or as any program on `PATH`, and `PATH` can lead into the
  repository. Those are asked only with consent already kept (M4 D2), else `doctor` only says where the command is.
  (Settled at first as any name found on `PATH`; made stricter with PR #18, the owner, 2026-12-30.)
- **Options:** `run`'s `--config`, `--tests`, `--project`, `--mutate`, `--target-framework` and `--configuration`.
  In criterion 3, "finds nothing wrong" is with the options the acceptance run of that repository uses.
- **Not traps by themselves** (checked with current packages): `Microsoft.NET.Test.Sdk` left in, as EdgeCasesPaket
  has it and works; and `GenerateProgramFile`, unless its evaluated value is `true`.

### D4. The inherited items

Each item is listed in [What M5 inherits](#what-m5-inherits) with a recommendation: fix in M5, or defer with its
reason in the CHANGELOG.

| Option | For | Against |
|---|---|---|
| **A. Fix those that could give a user a wrong verdict, a failed run without a clear message, or an untested system (macOS's SDK 11 `dotnet test` after a run, the quiet restore's message, case sensitivity, the `--target-framework` default's warning, Windows ranking tests, `exclude` matching folders, the Windows CI failure's fix); investigate the recurring unexplained ones with a time box (FSharpLint's kill checks, FsToolkit's project loading); defer the rest with their reasons** (recommended) | The release's known limits are written down, not discovered; the time boxes keep M5's size | Some items stay open past v0.1 |
| B. Fix everything listed | Nothing carried | Several items can't arise on the acceptance repositories, and one needs a contrived test; M5 grows past M |
| C. Defer everything not needed for criteria 1–5 | Smallest | Known problems ship unexplained |

### D5. Releasing: how the package is published

| Option | For | Against |
|---|---|---|
| **A. A release workflow in the public repository, run by pushing a `v*` tag: it builds, tests and packs on Linux, checks the version is the tag's, and pushes to nuget.org with NuGet's trusted publishing (a short-lived token from the workflow's identity, no stored key), if nuget.org offers it for this account when T9 starts; otherwise with an API key scoped to the `Instar` package and stored as a repository secret (since 2026-12-26, a secret of the protected environment instead: [T9's safeguards](#t9s-safeguards)). The GitHub release gets the CHANGELOG's section. The first publish is v0.1.0 itself, which also reserves the id (M0 D5)** (recommended) | Repeatable; the package is built from a tagged commit in CI, not a laptop; no long-lived key if trusted publishing is available | A workflow that holds publishing rights: reviewed at high |
| B. `dotnet nuget push` from the laptop with a scoped key | Nothing to build | A laptop build of the release; a key on the laptop |
| C. A placeholder package first to reserve the id, then v0.1.0 | The id is held earlier | M0 D5 said to reserve only on going public; a placeholder is noise on nuget.org |

The package also gains its repository and project URLs and the README as its readme (`PackageReadmeFile`), once the
public repository's URL is known.

### D6. The docs

| Option | For | Against |
|---|---|---|
| **A. The README stays the guide (install, run, configuration, ranking, exit codes), with: a supported-platforms paragraph (systems, SDKs 10 and 11, test frameworks); a `docs/` page each for every `instar.json` setting (checked against `instar.schema.json` by a test, so neither drifts), the MTP migration (§6.4's traps, with `doctor`'s checks), and `ranking.json`'s format; and a CHANGELOG with v0.1.0 and its known limits** (recommended) | One place to start; the reference can't drift from the schema; the CHANGELOG carries D4's deferrals | A test for the docs |
| B. The README only | Least | Every setting and the migration in one long page |
| C. A documentation site | Searchable | A site to build and host for a v0.1 |

### D7. Review levels

| Option | For | Against |
|---|---|---|
| **A. Medium for most tasks and the closing review; high for the history scan before going public (T1), and the release workflow (T9)** (recommended) | High where a mistake publishes something private or hands out publishing rights | — |
| B. Medium throughout | Cheaper | The two irreversible steps get the same review as the rest |

## Tasks

Each task gets a `/code-review` of its diff before it's committed. At its end: `scripts/benchmark.sh`, the full
`dotnet test`, `PAUSE=0 tools/poc-parity/run.sh <work> edgecases edgecasespaket` and `scripts/ci-minutes.sh` (until
the public repository's CI replaces it). M5 ends with a review of the whole milestone. No task calls a model: the
ranking's tests use the fake CLI. VM sessions are the owner's to approve, with their hours and cost, as before.

| # | Task | Needs | Done when |
|---|---|---|---|
| T1 | **The history scan** (D1): every file in `main`'s tree and every commit's message and diff, for machine paths, secrets, tokens, personal details and anything the owner marks private; fixes in new commits (or the owner's call if a commit itself must change) | D1 | A report of what was found and fixed; the owner's go-ahead to publish the history |
| T2 | **The public repository** (D1): created by the owner, `main` pushed, CI and DCO checks required, the always-passing job for docs-only changes, the full matrix with macOS restored, the schedule and the `stryker-latest` job on | T1 | A pull request runs the matrix and the DCO check, and docs-only ones pass; the first nightly, `stryker-latest` included, is green |
| T3 | **Three systems in CI** (criterion 1): Windows' 2026-12-19 failure checked fixed; a fake `claude` that runs on Windows, as an executable (the provider refuses batch files), so the ranking's process tests and `test-install.sh`'s checks run there; anything else Windows and macOS find | T2 | Criterion 1 met on a commit |
| T4 | **The inherited items** (D4): each fixed with a test, or deferred with its reason, as D4 settles | D4 | Criterion 6's list complete |
| T5 | **`instar doctor`** (D3) | D3 | Criterion 3 |
| T6 | **Acceptance on three systems** (D2): `run.fsx` compares a sample's mutants against the expected verdicts; CI jobs for the short repositories and the samples, on demand and before a release; the long runs on the VM after the owner's go-ahead | T2, T3, D2 | Criterion 2 |
| T7 | **The docs** (D6): the README's platforms paragraph, the settings reference with its test, the MTP migration page, `ranking.json`'s format, the mutators reference (`docs/mutators.md`, written 2026-12-26 at 15fe44c: checked against `Mutators.fs` and `Sites.fs` at release), the CHANGELOG | T4, T5 | Criterion 4 |
| T8 | **The name check** (§11): the owner's trademark search, with nuget.org and GitHub checked again; the package metadata (D5). **Moved up** (the owner, 2026-12-26): next after T2's push, ahead of T2's other steps and T3, as M0's *Before going public* had it done before the push | T2's push | The owner's decision recorded; the metadata in the package |
| T9 | **The release workflow** (D5), tried with a pre-release tag against nuget.org's test feed if one is usable, else up to the push, with [T9's safeguards](#t9s-safeguards) | T2, T8 | A dry run produces the package from a tag, with the right version and metadata; every safeguard in place and checked |
| T10 | **Release v0.1.0:** the tag, the workflow, the install from nuget.org on all three systems, the GitHub release | T1–T9 | Criterion 5 |
| T11 | **Close M5:** the whole-milestone review; results here; the product plan's §5, §10 and §11; the README's status | T1–T10 | Exit criteria 1–7 checked and recorded |

### T9's safeguards

The release workflow holds the right to publish, and since 2026-12-26 the repository runs strangers' pull requests
(with the owner's approval). So:

- **Triggers:** `v*` tags only, never a pull request event. A tag ruleset lets only the owner create, move or delete
  them. The tag's form picks the job: a release tag (`v1.2.3`) the publishing job, a pre-release tag (`v1.2.3-rc.1`)
  the dry run's.
- **The tag's commit is on `main`:** checked with `git merge-base --is-ancestor` against `origin/main`, fetched
  explicitly into a full-history checkout (which MinVer needs too). The check fails if `main` can't be read.
- **Approval:** the publishing job runs in a protected environment that waits for the owner and deploys only from
  release tags. If GitHub's tag filter can't exclude pre-releases, a separate job that the publishing job needs
  refuses a tag with a `-`, before any approval or secret. The approval is a pause to confirm, not a second reviewer:
  the owner both tags and approves, so "prevent self-review" stays off. nuget.org's trusted publishing policy is tied
  to that environment.
- **Keys:** if trusted publishing isn't available, D5's fallback API key is a secret of the publishing environment,
  never of the repository. It, and the test feed's key, are scoped to the `Instar` package, push only, and expire.
- **The dry run:** a pre-release tag can't reach nuget.org's credentials. It runs in a separate environment for the
  test feed, which deploys only from pre-release tags and holds that feed's key; without a usable test feed, it
  stops before the push.
- **Least privilege:** `permissions: {}` for the workflow; `id-token: write` only on the publishing job,
  `contents: write` only on the job that makes the GitHub release; checkouts with `persist-credentials: false`.
- **A clean build:** no caches restored, so the package comes from a fresh restore.
- **Pinned actions:** every action in every workflow, GitHub's own included, pinned to a commit hash before GitHub's
  SHA-pinning setting is turned on: the setting fails any workflow that still uses a tag. The pull-request workflows,
  `ci.yml` and `dco.yml`, needn't wait for T9.

## What M5 inherits

| Item | From | Recommendation (D4 A) |
|---|---|---|
| On macOS with SDK 11, the benchmark's plain `dotnet test` after Instar's run fails (since before M6) | M6 | Fix: criterion 5 of M1 (the tree left alone) on the newer SDK |
| FSharpLint's kill checks fail with no mutant active, then settle as killed in a fresh process (M2: 2; the reference session: 11) | M2, M6 | Investigate, time-boxed: a wrong verdict is ruled out (each is checked), so fix only if the cause is found |
| FsToolkit's project loading isn't always the same (M6 T8's pre-check) | M6 | Investigate, time-boxed |
| Argu's project options don't load in `tools/poc-parity` on the macOS laptop (its netstandard2.0 target) | M6 | Defer: a PoC comparison tool, not the product |
| The quiet restore shows only MSB3073 when a restore target's command fails, not that command's message (FSharpx's Paket under SDK 11) | M2 | Fix: the user sees why the restore failed |
| Case sensitivity is assumed from the operating system: a case-sensitive APFS volume is matched as if it ignored case | M1, M2 | Fix: decide per folder |
| `--target-framework` defaults to the first framework of a multi-targeted library | M1, M2 | `doctor` names it (D3), and `run` says which it picked |
| A run stopped early skips D14's last whole-suite run (documented) | M2 | Keep: documented |
| An end-to-end test of the shared record of files moved aside (two test projects sharing one source folder) | M2 | Defer: can't arise on the acceptance repositories; the unit test stays |
| Building with warnings not treated as errors (M6 D5) | M2, M6 | Decided in T4 (the owner, 2026-12-29): the instrumented build treats no warning as an error, and the README says so |
| About one FSharpx run in 17 can miss the estimate's ±30% | M2 | Keep: documented in the README's estimate paragraph |
| The 2026-12-19 nightly's Windows failure (`FirstFailureTests`); its fix 8f927c6 run on Linux only | M6 | T3 |
| Ranking untested on Windows: the fake `claude` is a POSIX script; `%APPDATA%` and a Windows terminal unexercised | M4 | T3 |
| `exclude` and `--mutate` match a plain path only as a file, where `ai.exclude` also names a folder | M4 | Fix: alike, with a test |
| `instar doctor` could check the provider | M4 | D3 |
| Haiku's cost estimate understated (the CLI's own Haiku bills under the same name); repeated rankings within an hour cost about a quarter | M4 | Defer, documented: the caps bound the cost; the estimate is labeled an estimate |
| The cache file only grows | M4 | Defer, documented: deleting it clears it |
| Ranking quality measured on F# real code, not C# | M4 | Defer, documented |
| The `stryker-latest` job's first run | M4 | T2 |

## Not in M5

- Everything in the product plan's §2 "Not in v0.1" and §9 (v0.2 and later): AI-proposed mutants, the declared-mutant
  gate, verdict reuse, a VSTest fallback, `--with-stryker`, PR comments.
- New mutators or engine features. M5 fixes and explains; it doesn't add.
- A documentation site (D6 C).
- Signing the package (nuget.org signs it as a repository signature), and binaries outside NuGet.

## Risks

| Risk | Mitigation |
|---|---|
| Something private published with the history | T1's scan, reviewed at high, and the owner's go-ahead before the push; the private repository unchanged as the record |
| Windows or macOS find failures late, in the engine (process handling, paths, case) | T3 first after T8; the short repositories in CI on all three; a sample of each long one |
| A sample misses a system-specific failure | Samples spread over cost classes; the complete long runs on Linux; the CHANGELOG states what ran where |
| The name can't be used | T8 early, before the metadata and the release workflow depend on it |
| A release workflow with publishing rights is misused | [T9's safeguards](#t9s-safeguards); reviewed at high |
| M5 grows with every finding | D4's split between fixing and deferring with a reason; time boxes for the unexplained items |
| CI minutes before going public | None needed: the work that needs CI comes after T2, when it's free |

## T1's results

The history scan, 2026-12-25 (D1, reviewed at high as D7 sets). It covered everything D1 pushes: `main` at a0776f0,
190 commits and 696 files, and T1's own commits after it.

**How:**

- **`scripts/history-scan.sh`** (new, 52aaee0 and the review's fixes after it) searches the tree (`git grep`) and the
  history (`git log -p main`: each commit's author and committer, message, added lines and file names). Its checks:
  - home and temp folders, and Windows user folders;
  - GitHub, NuGet, Anthropic, OpenAI, AWS, Google and Slack tokens; private and SSH keys; JWTs and bearer tokens;
    assigned passwords, secrets and keys; connection strings and SAS signatures; long opaque tokens, and hex and
    base32 keys;
  - GUIDs, and Azure subscription, tenant and resource details;
  - IPv4 and IPv6 addresses, host names, emails and @handles;
  - private wording, and extra terms from a file kept outside the repository.

  For each check it lists the tree's matches, the commits carrying matches (even where the tree no longer has them),
  and the texts found only in the history. It also lists the commits' time zones, and every absolute path's root, URL
  host and GitHub repository.
- **By hand:**
  - those lists, and every check's matches, read through;
  - the VM scripts, the CI workflows and the `.env` files;
  - the recorded Claude CLI stream (`tests/Instar.Ai.Tests/fixtures/stream-json-2.1.319.jsonl`);
  - every commit's subject, and the first-person sentences in the docs and messages.
- **Coverage:** no binary file was ever committed and `main` has no merges, so the diffs, with each commit's
  identities, times and message, hold every byte that goes public.
- **Not used:** no secret scanner (gitleaks and trufflehog need the owner's go-ahead to install), and no model call.
  Nothing was sent anywhere.

**Fixed in the tree** (52aaee0):

- **Machine paths in recorded logs:** 251 lines in 43 logs named the laptop's checkout, as
  `/Users/<account>/checkout/...`. They now give it as `/work/...`, as the fixtures do. These are the 28 Stryker.NET
  logs under `bench/results/stryker-20261207-*` and the 15 `trial.log` files under `poc/real-world-trial/results/`,
  and nothing reads them.
  - The scripts that wrote them (`bench/run-stryker.sh`, `poc/real-world-trial/trial.sh`) would record such paths
    again if rerun; the scan finds them.

**Left in the history, for the owner to decide:** the same paths, in the commits that added the logs (252 lines, one
changed later). They show the laptop's account name, the owner's first name, and the checkout layout, nothing else.
Rewriting them would change every later commit's hash, which D1 keeps.

| Commit | What it added | Lines |
|---|---|---|
| df6e8c2 | 21 Stryker.NET logs: `bench/results/stryker-20261207-111330-markers-v1`, `-111559-inline-fromlib-failed`, `-111725` | 162 |
| c807fdf | 7 Stryker.NET logs: `bench/results/stryker-20261207-175423` | 60 |
| 7ce25b7, 478cdd3, 34e6d19, a177a65, ae2563b, 10e107d, b6d9822, 534ac24 | 16 trial logs: `poc/real-world-trial/results/<repo>/20261208-*/trial.log`, 2 to 8 lines a commit | 30 |

**Harmless, and why:**

- **The identity:** one name and email, as author and committer, in all 190 commits, and in 162 sign-offs (the first
  28 commits came before M0's DCO). D1 allows them to be published. The name is also in `LICENSE` and
  `Directory.Build.props`.
- **Secrets:** no token, key, password or connection string anywhere.
  - The pattern matches are code (`CancellationToken`, token counts, Microsoft's `PublicKeyToken`) or the trial
    repositories' own source, embedded in their reports.
  - The VM scripts make an SSH key pair and, for Windows, a random password for each session. They admit only the
    caller's IP address and record neither.
- **Azure:** no subscription, tenant or resource ID. The scripts read the subscription at run time, name their
  resource groups `rg-instar-longrun-<time>` and `rg-instar-windows-<time>`, and delete them. The region, sizes and
  prices are public.
- **Addresses and hosts:** no IP address (the matches are four-part versions and a Windows capability's version) and
  no host name. The VMs' addresses were never recorded.
- **Hex strings:** SHA-256 digests (of the evaluation sets' reports and the vendored bundle), Stryker.NET's ids, and
  a public gist's id.
- **GUIDs:** Stryker.NET's test ids in its report fixtures, the solution format's project-type GUID, and the recorded
  stream's session and message ids.
- **The recorded Claude CLI stream** (58dde53): one `claude -p` call, its paths already `/work/...`. It lists the
  CLI's built-in plugins and stock skills, ids, and an encrypted thinking signature. It holds no account, organization
  or email (`apiKeySource: none`).
- **Other emails and handles:** placeholders (`example.com`, `example.invalid`), Claude's co-author address,
  third-party license notices, and credits inside the trial repositories' own source (`@mausch`, `@forki`).
- **`~/` and `/private/var` paths:** documented defaults, and code about macOS's links.
- **URLs:** public projects and documentation only.

**For the owner:**

1. **The history's machine paths** above: leave them (recommended), or have the history rewritten, which D1 ruled out.
   **Settled** (the owner, 2026-12-25): left as they are.
2. **The research repository:** `fsharp-mutate-research` is private, but 7 lines in 5 files name it and link into it:
   `bench/README.md`, `bench/EdgeCasesCSharp/README.md`, `docs/brainstorm.md`, `poc/warm-host/run-all.sh` and
   `tools/compare/compare.fsx` (19 lines across the history). Public readers would see its name, some of its file
   names, and dead links. Options: leave it, add a note that it's private, or publish it too (after its own scan).
   **Settled** (the owner, 2026-12-25): each of the 7 lines now says the repository is private.
3. **The Windows VM's license wording.** **Settled** (the owner, 2026-12-25): the tree now says only what the script
   needs, a dev/test offer; the history stays as it is.
4. **The identity:** confirm that the commits' name and email are the ones meant to be public (D1 A).
   **Settled** (the owner, 2026-12-25): confirmed.
5. **The commits' times:** every author and committer time carries the time zone `-0500`, and together the times
   show when the work was done. They're published with the commits; changing them would rewrite the history.
   **Settled** (the owner, 2026-12-25): published as they are.
6. **Terms only the owner knows:** run `scripts/history-scan.sh --terms <file> main`, with any names to look for in a
   file kept outside the repository.
   **Settled** (the owner, 2026-12-26): run, and nothing found needs changing.
7. **A second opinion,** if wanted: gitleaks or trufflehog, installed with the owner's go-ahead.
   **Settled** (the owner, 2026-12-26): not run; the history is published as it is.

**For T2:** before the push, `scripts/history-scan.sh <T1's last commit>..main` scans whatever came after T1. It
lists every absolute path's root, URL host and GitHub repository to read through, as T1 did. The rest of T1's reading
by hand is for the files changed since: the VM scripts, CI and recorded output.

## Facts checked on 2026-12-23

- **The tests and benchmark:** 888 tests pass (M4's close); `scripts/benchmark.sh` EdgeCases 91.75%, EdgeCasesPaket 3
  of 5.
- **CI:** the `CI` workflow is `disabled_manually`; its `schedule` is commented out; `scripts/ci-minutes.sh` gives about
  1,937 of 2,000 minutes used in December. The last scheduled run, 2026-12-19, failed; the on-demand runs of 2026-12-18
  and 2026-12-19 passed.
- **The acceptance suite** (`acceptance/README.md`, M6's results): four repositories; complete runs on the VM in 2.4,
  5.1, 93 and 138 minutes; `run.fsx`'s `--sample-per-class` runs aren't compared (its header).
- **`instar doctor`:** `CommandLine.fs` parses it as a command planned for M5.
- **Packaging:** `src/Instar.Cli/Instar.Cli.fsproj` (`PackAsTool`, `PackageId` `Instar`, the notices packed) and
  `Directory.Build.props` (authors, copyright, `MIT`, tags; MinVer); `git tag` lists none.
- **nuget.org:** the registration index for `instar` and `instar.mutantcontrol` returns 404, and a search for
  `packageid:Instar` finds nothing.
- **M0's Before going public** (`m0-foundations.md`) and M1's and M2's restatements of it.

## Progress

| Task | Status | Notes |
|---|---|---|
| Decisions | D1–D7 settled 2026-12-25 | Proposed 2026-12-23 (7938048). D1: the owner chose A, a fresh public repository with `main`'s history; the commits' email may be published as it is (ca28ef3). D2–D7, the exit criteria and the review levels: every recommendation accepted the same day |
| T1 | Done 2026-12-26, with the owner's go-ahead to publish `main`'s history as it is | The scan, `scripts/history-scan.sh`, and the tree's fixes (52aaee0); the results and the scan's review fixes (2d86569, 42f9cdb); the owner's items settled (e62d710, f3ce55b, 3b786b9, 33b2708, aa36fcb, and this row). [T1's results](#t1s-results): no secret, token, key, account ID, address or host in the tree or any commit; 251 machine paths in 43 recorded logs now `/work/...`, still in ten old commits, left there by the owner's choice; no second scanner; no model calls |
| T2 | Done 2026-12-29: `main` public 2026-12-26; checks required 2026-12-28; the first nightly green | This repository renamed `instar-private` and kept private as the record; a fresh public `nathanfox/instar`, its wiki off, with `main` pushed as it is (b2b9d9c) and nothing else. Before the push, `scripts/history-scan.sh` covered every commit after T1 (cbdf8a3..b2b9d9c, in three runs), with the changed VM script, the new scripts and the recorded results read by hand: only the identity, public URLs and documented defaults. That push started no CI run (the cause unconfirmed: probably the path filter on a push of the whole history). The next push's run (8fcc1d7) failed the consent process tests on Linux, for two faults in the tests themselves: the terminal driver's Ctrl-D, sent the instant the question appears, is lost before .NET's console starts reading, so it's now sent again until the command ends; and the fake `claude` claimed each call's number with `mkdir`, which on the runner's Ubuntu 26.04 (uutils coreutils 0.10.0) can let two calls both make one folder, so the claim is now an exclusive create (bfdf538, 7e06247, 52a5ec1). CI green on 52a5ec1: 888 tests, 11 skipped. The workflow changes came as PR #1, merged 2026-12-27 (d74dec6; `main`'s push run 52102490546 green): the full matrix on pull requests and nightly, macOS restored, the `changes` job, and one required check, "CI result". On 2026-12-28 a ruleset on `main` (30701737) made "CI result" and the DCO check ("Every commit signed off") required and blocked deleting `main` or force-pushing to it. The admin role may bypass it, so small docs changes can still go straight to `main`. A docs-only pull request passes: PR #3's run (52295966348) skipped the build and benchmark jobs, and "CI result" and the DCO check passed. The first nightly (run 52316656402, on 28248d5) started at 14:35 UTC on 2026-12-28, nine hours after its 05:23 slot, and passed on every job, `stryker-latest` included |
| T3 | Done 2026-12-29: criterion 1 met on cff7e5e; PRs #2, #4, #6 and #12 | The fake `claude` is now a .NET program (`tests/Instar.FakeClaude`, `claude.exe` on Windows) on every system, in place of the POSIX script. The tests copy its build output, and `scripts/test-install.sh` and `bench/stryker-latest.sh` build it. The ranking's process tests and `test-install.sh`'s ranking checks now run on Windows, with the consent store under `%APPDATA%`. `Dotnet.run` reads the output on threads of its own, not the thread pool, and says when the output didn't end (`OutputEnded`); a project list cut short is an error. The other failures were timings a loaded Windows runner overran: the ranking's four-at-a-time test, FollowTests' waits, the host's clock test, StallTests, FirstFailureTests (see PR #6 below), and the fake's kill and linger tests. An interrupted run took 12.3 s to stop against 10 (run 52115180209). A Windows 11 VM (Standard_D4as_v6, about 2 h, 2026-12-27) passed the full suite (888 tests, 7 skipped) but didn't reproduce the slow stop, idle, under CPU load or beside other suites (13 to 450 ms). The cause is taken to be the 10-s wait for a clean exit by a server with no mutant left, which didn't watch the stop; it now does (1b9f3e2), and the log says where a slow stop's time goes. The runs that found the failures: 52104948154, 52107980361, 52110945387, 52115180209, 52139154496 and 52142330319. Run 52145852837 on 11c4720 was green on all three systems: Windows twice (attempts 1 and 3), and macOS on attempt 6, after five cancels for lack of a runner. Locally on 9ccd822 (the commits after it change only tests): the full `dotnet test` 888 passed, `scripts/benchmark.sh` PASS, poc-parity the same. The pipeline tests in CI: an on-demand full-matrix run (52313319421, on 28248d5) failed two Host tests on Windows under their load. FirstFailureTests had 6 of 7 tests finish before the cancel took effect, and StallTests' look came after a 4-s test had ended, so no stall was recorded. PR #6 (1c2d3c5) gave them room: the bound is 6 of 7, the slow tests sleep 2 s, the hang test's stall limit is 10 s, and the stall test sleeps 8 s. It changes tests only; recording from the updates a stall a late look misses was tried and dropped. PR #6 was merged with the admin bypass, the owner's decision, as the macOS benchmark got no runner in four attempts; every other check had passed. The next full-matrix run (52348526080, on 1c2d3c5) passed on Windows (888 tests, 6 skipped) and Linux, but failed as a whole: both macOS jobs got no runner. On macOS the pipeline tests first ran in the first nightly (52316656402, on 28248d5, before PR #6): 888 tests, none skipped; PR #6's own run passed macOS's other tests. The first commit green on all three systems with the pipeline tests is cff7e5e, in the nightly of 2026-12-29 (52533624286): 920 tests, 6 of them skipped on Windows and none elsewhere. Its macOS test job passed on attempt 2: attempt 1 failed on `RankCacheTests`' `a write waits for another process's hold on the file`, which timed the wait from when it saw the hold, and saw it over 100 ms late (264 ms against 300). PR #12 (4d72e58) has that test go by order, not by the clock: woken 150 ms late, the old one fails and the new one passes. The tests Windows skips: 7 at first, 4 of them on Unix file modes, which Windows lacks, and 3 counted against "none skipped for want of a tool". The held-output test used `sleep`; it now holds the output with the fake `claude`'s linger mode and runs on Windows (PR #4, 53f10fe, 2026-12-28). The 2 left drive a terminal through python3's `pty`, which is POSIX only. The owner decided (2026-12-28) not to write a ConPTY driver for now, so they stay a Windows limit, with that reason. Also open: the slow stop's cause, unconfirmed (again on 2026-12-29, run 52529081326, attempt 1: 11.7 s against 10, but the run stopped 63 ms after the interrupt was seen, so the time went before that, between the test's 500-ms timer and the interrupt; attempt 2 passed); `Dotnet.run`'s reader threads, which stay blocked, with their pipes, while a build node that `dotnet` started holds them (up to its idle timeout); and in `--stalls check`, a look that comes late misses a stall that ended before it |
| T4 | Done 2026-12-29: eight fixes, two investigations and the CHANGELOG's known limits (PRs #5 and #7 to #11, #13 to #15) | **macOS SDK 11's plain `dotnet test` after a run** (PR #5, 9b737e4): not Instar's. The developer-style build before the run already left the test projects' `deps.json` without their project references: `mktemp`'s folder is under `/var`, a link to `/private/var`, and SDK 11's restore took each project under both paths for two. That is also the "... already exists" restore failure some runs had. `scripts/benchmark.sh` and `acceptance/run.fsx` now build under the folder's physical path (not on Windows), and the SDK 11 benchmark passes on macOS (three runs). **`exclude` and `--mutate` take a folder** (PR #7, a5b7de0): `Glob.isFileOrFolderMatch`, the rule `ai.exclude` had, is used by all three; `.` is the base folder and nothing outside it. **Case sensitivity per folder** (PR #8, 5e0075b): `Glob.ignoresCase` asks the solution's folder, once per run, with the operating system's default left for when nothing can say. On a case-sensitive APFS disk image, a wrong-case `exclude` no longer leaves out a folder; `ai.exclude` ignores case on every system, its safe side. Known limit: one rule per run, so a path on another volume gets the folder's rule. **The restore's message** (PR #9, ca0cccf): a restore that fails with MSB3073 runs again, once, at normal verbosity on one node, and the failing command's own lines are shown under the error (EdgeCasesPaket with a broken `paket.lock`: Paket's "out of sync" and "Could not download"). The command runs a second time. **The `--target-framework` default** (PR #10, cff7e5e): before the builds, a run and an estimate say, for each project to mutate that lists several frameworks, which one it's analyzed for, and that `--target-framework` picks another. Discovery's one evaluation per project reads the frameworks too, so it costs nothing. The default isn't always the first, as this doc had it: a project that also sets `TargetFramework` (EdgeCases.Multi, through its suite's `Directory.Build.props`) is built for that one only. It's now always analyzed for that one, whatever the option names, and the note says so; before, the option could have it analyzed for a framework the build never compiles. An empty or padded first entry (`;net8.0;net10.0`), which stopped the run, now loads. Test projects need no note: without the option all their frameworks run, each named. Checked: unit tests, the full `dotnet test` (920 passed), `scripts/benchmark.sh` (it expects the note on EdgeCases, none on EdgeCasesPaket), poc-parity the same, and runs on EdgeCases copies with three framework lists. `Run.analysisFramework` is there for T5's `doctor`. **FsToolkit's project loading** (investigated 2026-12-29): stable, no loader bug found. 60 loads of a scratch copy with `tools/poc-parity` on macOS, 30 with `--tfm net10.0` and 30 without, each gave the same sites as the others of its kind. Without the option, each library is loaded for its first framework (netstandard2.1, 2.0 and 2.0), with 213 type errors, and the result has what M6 T8's odd pre-check had: 32 reference mutants missing, `Result.FSharpCore11.fs` in and `CancellableTaskValidationCE.fs` out. So that run most likely lacked the option; its command wasn't recorded. With net10.0, no error and no reference mutant missing. Ionide.ProjInfo's source has nothing that varies either: it loads projects one after another, one entry per path. Found on the way: a run says that the analysis had type errors only with `--verbose`, though mutants go missing with them. **Type errors in the analysis** (PR #11, 60b4c16): now a note on the console, in a run and an estimate, with the project, the framework and the number of errors, and `--target-framework` where that can pick another. Checked: a unit test, the full `dotnet test` (921 passed), `scripts/benchmark.sh` (it now fails if a suite's analysis has type errors), poc-parity the same, and a copy of EdgeCases with a line that doesn't compile for net8.0. **FSharpLint's kill checks** (investigated 2026-12-29 from the logs and reports of M2's and M6's reference sessions): two causes, no wrong verdict. *4 of the 20 failed:* FSharpLint's rules keep state in module-level mutable values, and its test helper resets them only when the rule didn't throw, so a mutant that makes `NestedStatements` or `CyclomaticComplexity` throw, or resets them wrongly, leaves the next run in the process a dirty start. M2's #762 failed again as M6's #998; M2's #1193 is M6's #1531, whose check ran out of time there; and #1550 is M6's own. A small program doing what #1193 and #1550 do gives the wrong result once and the right one after that; `CyclomaticComplexity` was only read. The fresh process that settles such a kill is the right answer. *16 of the 20 ran out of time:* the check of a short test has the least limit, 3 s. It takes about 0.17 s, but this suite's runs pause for seconds at times (51 of 1,784 warm runs were silent for over 3 s, the longest 19.7 s; a test process takes up to 8.9 GB, so collections are the likely cause, not confirmed). **The gap it shows:** a mutant's own run has the same least limit, and a timeout isn't checked as a kill is, so such a pause could report a survivor as a Timeout. No case found: the 2,206 mutants both sessions share have the same verdicts, and the short timeouts on FsToolkit and FSharpx that both sessions ran are timeouts in both. M2's #1625 came close: 3.04 s for a test of 0.19 s, with a limit of 3.69 s. **The least time limit** (PR #13, 51504cf): a third of `extraSeconds`, so 10 s by default, and always between 3 and 30 s. The upper bound keeps a large `extraSeconds` from making each hang of a short test expensive. On the reference sessions' logs it costs at most 42 s of extra test time per run. A restart test that relied on the 3 s now sets its own. Checked: unit tests, the full `dotnet test` (926 passed), `scripts/benchmark.sh`, and poc-parity the same. **Warnings as errors** (PR #14, 278b1c4; the owner's decision, M6 D5 now B): the instrumented build treats no warning as an error, in any project; the plain build, which comes first, keeps the user's settings. No mutant was ever lost to a warning on Argu, FSharpx.Collections or FsToolkit, which treat warnings as errors in Debug too, but FSharpLint's instrumented build failed altogether in Release: 23 errors, all FS3569 (a `[<TailCall>]` function that isn't tail-recursive), 22 of them on recursive calls that name no mutant. It now builds with all 2,894 mutants. Only the build was run, not FSharpLint's tests in Release, and with `NuGetAudit=false`, as its own Release restore fails on NuGet's vulnerability warnings. The properties go on the command line, as `Directory.Build.targets` is read after Instar's file; `--warnaserror+` in `OtherFlags` is undone just before compiling. Codes listed in `OtherFlags` and `-warnaserror` in a `Directory.Build.rsp` still hold (README). The wrapping keeps tail calls: eight recursive functions behave the same with and without it in Release, up to 3 million calls deep. *Known limit, not new:* in Debug, a function that isn't really tail-recursive overflows the stack at a shallower depth once instrumented (one at 50,000 calls, where the original overflowed at 100,000). Checked: unit tests, the full `dotnet test` (926 passed), `scripts/benchmark.sh`, and poc-parity the same. **The deferred items** (PR #15, d731c63): `CHANGELOG.md` has v0.1.0's known limits, each with its reason; T7 adds the release's contents. *An exception to criterion 6, the owner's decision:* two deferred items don't affect users, so their reasons stay in [What M5 inherits](#what-m5-inherits) only: Argu's project options in `tools/poc-parity`, and the end-to-end test of the shared record of moved files |
| T5 | Done 2026-12-30: three PRs (#16, 90d26a6; #17, e6ef59f; #18, bd12dd0) | The plan and D3's details settled 2026-12-29. **A wrong result found while planning, fixed first** (PR #16, 0e6b3e4): a test project with several frameworks was evaluated as a whole, where a VSTest-only one (YoloDev.Expecto.TestSdk 0.15.3) calls itself a Microsoft.Testing.Platform application. It ran no test, and the run ended with every mutant NoCoverage, 0% and exit 0. Each framework is now asked, which `doctor` needs too (FsToolkit's 12 projects take 2 s in all). A run and an estimate also name the test projects they leave out because they aren't on Microsoft.Testing.Platform, no longer mutate a project marked as a test project unless `mutate` names it, and check `--target-framework` against the test projects before building. Checked: unit tests, runs on small solutions, the full `dotnet test` (932 passed), `scripts/benchmark.sh`, and poc-parity the same; CI green on all three systems (run 52666936720, macOS on attempt 2, as the first got no runner). **`instar doctor`** (PR #17, ba4b20c): the checks of the SDK, the solution, `instar.json`, the restore, each test project's platform and its framework's version, with exit 4 for a problem that would stop `instar run` and 0 otherwise. It reads MSBuild's evaluation and the restore's own record (`project.assets.json`), and never builds, restores or sends anything. Beyond D3's list: a restore that failed is a warning, as `run` restores again, so `doctor` can exit 0 when the next restore will fail too; a malformed `global.json` and errors in a `Directory.Build.rsp` are reported; and `exclude`, `mutate` and `tests` entries that match nothing are named. Checked: unit tests, the full `dotnet test` (993 passed), `scripts/benchmark.sh`, and poc-parity the same; on copies of the four acceptance repositories, with their acceptance runs' options, it finds nothing, and on the unmigrated FsToolkit, FSharpLint and FSharpx.Collections it names the problem and the steps, with exit 4 and no file changed; CI green on all three systems (run 52783785172). *Known gaps:* an old Paket restore can look current while a repository upgrades its Paket targets; a package that a target adds during the restore can look like a change; and in `Directory.Build.rsp`, a switch MSBuild rejects isn't reported, and a quote left open or ended by a backslash can be misread. **What often stops a run** (PR #18, 6525a46): an F# project's own `[<EntryPoint>]` beside the generated one, or not in the last file, found by parsing what the project compiles; `GenerateProgramFile`; a missing `.paket/Paket.Restore.targets`, and a Paket too old for the frameworks (`net8.0` needs 8.0.0, `net9.0` 9.0.0, `net10.0` 10.0.1, `net11.0` 12.0.0, each tried); a library that would be mutated for a framework the tests don't use, with a `--target-framework` only where that's no worse for the others; Stryker.NET; and `ai.command`, stricter than first settled (D3). The README has a section, and the CHANGELOG the known limits. **Criterion 3 is met:** each check has tests, passing and failing; `doctor` finds nothing wrong, and changes no file, on the four acceptance repositories with their runs' options (`run.fsx --doctor only`) and on both benchmark suites (`scripts/benchmark.sh`, now in CI too); and on the repositories as cloned it names the problem and the fix, with exit 4: FsToolkit is VSTest-only, FSharpLint is on NUnit 3, and FSharpx.Collections lacks Paket's file. Checked: the full `dotnet test` (1,036 passed), `scripts/benchmark.sh`, and poc-parity the same; CI green on all three systems (run 52840158847, Windows and macOS on attempt 2: macOS got no runner, and on Windows `An_interrupted_run_keeps_its_verdicts_and_the_rest_are_not_run` took 12.1 s of its 10 s, as a loaded runner delivered the interrupt some 6 s late). The last review's two cases are fixed in #19 (96147f6, 2026-12-31): `Microsoft.NET.Test.Sdk` that only comes through another project no longer counts as generating an entry point; and the advice for a project with its own entry point is now to set `GenerateProgramFile` to `false`, as that package sets it to `true` where it's unset |
| T6 | Done 2027-01-01: criterion 2 met (PRs #20 to #23) | The samples' size and Argu's console mutants settled 2026-12-31 (D2). **A flaky Windows test, looked into first** (PR #20, f804497): .NET 10 reads a child's redirected output on Windows with blocking reads, which hold two thread-pool threads per idle test process, so Instar now raises the pool's minimum while they run. On a runner the first warm server was ready in 1.9 s instead of 3.7; the failing test's longer delay wasn't reproduced, so the cure is likely, not proven. **Samples compared** (PR #21, 5e90485): `run.fsx --sample <n> --seed <s>` checks that every expected mutant is there, and the verdicts of those in the sample. **The workflow** (PR #22, efe3823): `acceptance.yml`, started by hand, runs the installed tool in ten jobs; FSharpLint's sample projects are now restored first, as its functional tests fail on a fresh Windows clone without that. **The first full run** (53130347579, on efe3823; two macOS jobs got no runner and ran again as 53132053249 and 53132055804), all with SDK 10.0.405: Argu complete on Linux, Windows and macOS (6.6, 8.8 and 5.0 min), FsToolkit complete on the three (17.7, 19.6 and 43.3 min), FSharpx.Collections' 300 on Windows and macOS (38.7 and 70.7 min), and FSharpLint's 300 on macOS (102.2 min) pass, with no mutant missing or extra and no class change. FSharpLint's 300 on Windows (88.2 min) had one class change, which is FSharpLint's: `Lint.fs` 525:59 is in a branch only the other systems run. The report's coverage of all 2,895 mutants shows three such mutants, and a run of that file's mutants on Windows (53143072662) gave their verdicts there; they're in its new `variable.tsv` (PR #23, 3923328), with which the same report passes. *Known limit:* `variable.tsv` allows the same statuses on every system, so a loss of coverage at those three wouldn't show on Linux or macOS. **The complete Linux runs** of the long two (one VM session on `Standard_D16as_v6`, at 3923328, SDK 10.0.405, about 4½ h and $3.30; the VM is deleted): FSharpx.Collections' 4,396 mutants in 82.5 min and FSharpLint's 2,895 in 167.8 min, none missing or extra and no class change. FSharpLint took 138.4 min in the reference session of 2026-12-20. Most likely the sample projects' restore costs the difference: the functional tests, which run one process at a time, take 1.5 to 2 s longer for each mutant and reach five more, with no verdict changed. That leaves 12 min under M2 D12's 3 hours. **Criterion 2 is met:** every run D2 asks for was compared with its expected verdicts, and the one difference is explained; FSharpLint's Windows job itself wasn't run again after PR #23, its report was compared again. Checked at the end, on macOS: the full `dotnet test` (1,036 passed), `scripts/benchmark.sh`, and poc-parity the same |
| T7 | Done 2027-01-02: criterion 4 met (PRs #25 to #27) | **The nightly's Stryker.NET job, fixed first** (PR #24, c426cd4): Stryker.NET 5.3.0 refuses `--project` with `--solution`, so the benchmark's fixture scripts now name a small solution of their own. Instar reads 5.3.0's reports, with 5.2.0's counts; the pin stays 5.2.0. **Every setting** (PR #25, 60dd531): `docs/configuration.md`, which a test compares with `instar.schema.json`; the schema now has `parallel`'s maximum, 1024. **Moving tests, and `ranking.json`** (PR #26, b2af06a): `docs/testing-platform.md`, tried on three small VSTest projects (xUnit 2, NUnit 3, Expecto 10), whose tests passed after the move as before (MSTest's steps not tried this way); `docs/ranking-json.md`, whose fields and types a test compares with a file the code writes. CI counts both tested pages as code. **The README, the CHANGELOG and the mutators** (PR #27, cccd14c): the README opens for new users, with the platforms, the report's statuses and what ranking needs; its steps were followed from a fresh clone (pack, install to a folder, `doctor`, a run on a branch, `rank --dry-run`). The CHANGELOG says what v0.1.0 has. `docs/mutators.md` was checked against `Mutators.fs`, `Sites.fs` and the mutants of about 100 example lines. *Found by that:* Conditional leaves any condition that starts with `not` alone, so `if not found then` gets no mutant on it. The owner's decision (2027-01-02): fixed after v0.1.0, as it changes the acceptance repositories' expected verdicts; until then it's in the CHANGELOG's known limits and in `docs/mutator-candidates.md`. Checked on cccd14c's content: the full `dotnet test` (1,042 passed), `scripts/benchmark.sh` PASS, poc-parity the same; CI green on all three systems, two macOS jobs on a rerun as they got no runner. *Left for T10:* the README's install paragraph and status, and the CHANGELOG's "not released yet" |
| T8 | Done 2027-01-02: the owner keeps the name Instar | Checked again 2026-12-26. nuget.org: `Instar`, `Instar.MutantControl`, `Instar.Cli`, `Instar.Tool` and `dotnet-instar` are free (no registration), and a search for `instar` finds no package. GitHub: no other .NET or mutation testing project is called Instar; the name is used by a Clojure library (`boxed/instar`), a TypeScript tool for Claude Code agents (`JKHeadley/instar`), a Rust game and a Lean project (`instar-lang`). The package's metadata (D5): the project and repository URLs, the commit from the SDK's Source Link, and the README as the package's readme: the build writes a copy whose relative links point at the package's commit on GitHub, as nuget.org can't follow relative links, and the repository's README keeps its own; `scripts/test-install.sh` checks all three. The `Instar.MutantControl` id won't be reserved (the owner, 2027-01-02): the runtime switch ships inside the tool, and only `Instar` is published |
| T9 | | |
| T10 | | |
| T11 | | |
