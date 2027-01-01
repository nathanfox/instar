# Acceptance suite

Four open-source F# repositories, each pinned to a commit, that Instar must handle before a release. They come from
the [real-world trial](../poc/real-world-trial/README.md), where the PoC generator and warm host ran on them. The
benchmark in [`bench/`](../bench/) checks verdicts on synthetic code; this suite checks real builds, real test
frameworks and real run times.

In CI the suite runs only when started by hand, and before each release: [below](#in-ci-on-three-systems). The complete
runs of the two long repositories are on a VM.

## The repositories

| Folder | Repository | Commit | Test framework | Local patch | Expected verdicts | Milestone |
|---|---|---|---|---|---|---|
| [`argu/`](argu/) | [fsprojects/Argu](https://github.com/fsprojects/Argu) | `8dcad5b` | xUnit v3 | none | 559 mutants (2 can vary) | M1 |
| [`fstoolkit/`](fstoolkit/) | [demystifyfp/FsToolkit.ErrorHandling](https://github.com/demystifyfp/FsToolkit.ErrorHandling) | `05df7b8` | Expecto | yes | 609 mutants (44 changed since) | M1 |
| [`fsharpx/`](fsharpx/) | [fsprojects/FSharpx.Collections](https://github.com/fsprojects/FSharpx.Collections) | `679bf64` | Expecto + FsCheck, Paket | yes | 3602 mutants (2 can vary) | M2 |
| [`fsharplint/`](fsharplint/) | [fsprojects/FSharpLint](https://github.com/fsprojects/FSharpLint) | `411401e7` | NUnit | yes | 2200 mutants | M2 |

Each folder holds:

- **`repo.json`:** the repository URL and full commit; the projects to build and mutate; the test assemblies; preparation
  commands; the target framework to analyze when the libraries multi-target; the trial's host settings; the
  reference run; and notes on what the patch changes and why.
- **`local.patch`** (if any): the trial's changes, copied unchanged from `poc/real-world-trial/repos/`. They make the
  repository build and test on .NET 10 under Microsoft.Testing.Platform, for example by upgrading NUnit 3.14, which
  can't serve a warm process. Each applies cleanly to its pinned commit (checked 2026-12-10).
- **`expected-verdicts.tsv`:** one line per mutant from the reference run: the trial's for Argu and FsToolkit, and
  Instar's own first complete run, of 2026-12-17, for FSharpx.Collections and FSharpLint.
- **`additions.tsv`** (Argu, FSharpx.Collections and FSharpLint): mutants the generator gained on purpose since the trial, with the verdicts of the first
  run that had them, in the same format. M1 T11b added 10 to Argu: the code in a class's `let` functions, which PoC 2's
  typed walk skipped; the same change gave FSharpx 21 and FSharpLint 6. They are compared like the trial's and listed apart from them.
- **`changes.tsv`** (FsToolkit): trial verdicts that changed since for a recorded cause, in the same format, each
  replacing the trial's verdict for its key; `run.fsx` marks them in its lists. Each must be a trial mutant. FsToolkit's
  44 changed with the F# compiler (below).
- **`variable.tsv`** (Argu, FSharpx.Collections and FSharpLint): mutants whose verdict can't be the same every time
  or on every system, as the statuses allowed for each, comma-separated in the last column. Each must exist, with one
  of those. Argu's two, in `Utils.fs`, are in `try Console.WindowWidth - 1 with _ -> 80`: with a console the tests
  run the subtraction, and without one, as in the first Windows session, the fallback, so one of the two survives and
  the other isn't covered. FSharpx's two, in `PersistentHashMap.fs`, sit where iterating a map enters a nested node,
  which needs two keys whose hash codes share their low 5 bits. .NET gives strings new hash codes in each process, so
  about 9% of processes get there: usually no test reaches them (NoCoverage), and sometimes a test does once and then
  not again, so the verdict is withheld (Ignored). Rarely, perhaps in 2% of runs, a test does both times and there's
  a real verdict. A comparison then fails on purpose: check the verdict by hand, and add its status to those allowed
  if it's right. FSharpLint's three, in `Lint.fs`, sit in the two branches of an `if` that asks whether the system is
  Windows: Windows runs only the first, and the other systems only the second. Two of them are detected where they
  run, so each status that counts as detected is listed. A sample's report has every mutant's coverage, so these are
  known to be the only ones there that Windows covers differently (2027-01-01).
- **`survivor-audit.md`** and **`probe*.fsx`** (FSharpx.Collections and FSharpLint): 20 random survivors of the reference
  run, each judged by hand, and the scripts that show the real gaps (below).

**Verdicts can depend on the compiler.** For inline and resumable code, the compiler and the build configuration
decide which compiled path the tests run. SDK 10.0.405's compiler moved 44 of FsToolkit's verdicts from SDK
10.0.401's, on the same runtime and with the same mutants: its Debug builds compile the task builders' state machines,
so their dynamic fallback, where those mutants sit, no longer runs (42 became NoCoverage, 2 moved from Timeout to
Survived). The evidence is in [M2's progress notes](../docs/milestones/m2-cost-control.md#progress) (T2), and the
expected verdicts here are all for Debug builds, Instar's default
([M2 decision D13](../docs/milestones/m2-cost-control.md#d13-the-build-configuration-mutation-runs-use)).
So `run.fsx` records the configuration and the SDK it ran with in `comparison.md` (`run.md` has the SDK), and after an
SDK update a failing comparison
is first checked for a compiler cause: if the moved mutants all sit in code the compiler now builds differently,
record them in `changes.tsv` with the cause, in a commit that says why.

## Setting one up by hand

```sh
git clone https://github.com/fsprojects/FSharpLint.git && cd FSharpLint
git checkout --detach 411401e76cf8a2be345161ea4d395f26e2e67dd2
git apply /path/to/instar/acceptance/fsharplint/local.patch
# to build with another SDK (step 5), write it into global.json now: the prepare commands must run with it too
# then the "prepare" commands from repo.json, if any
```

**Never push these clones or the patches upstream, and don't open issues or pull requests from them.** The patches
are local test fixtures, not proposed changes.

## Expected verdicts

`expected-verdicts.tsv` has the columns `file`, `start`, `end` (`line:column`), `mutator`, `replacement` and
`status`. A mutant is identified by everything except its status, not by its id: ids depend on the order in which a
generator numbers mutants, and the product generator may number them differently from the PoC. Every key is unique
in both files.

The files are extracted from the frozen reference reports by [`extract-expected.fsx`](extract-expected.fsx):

```sh
dotnet fsi acceptance/extract-expected.fsx \
  poc/real-world-trial/results/argu/20261208-130939/mutation-report.json acceptance/argu/expected-verdicts.tsv
```

FSharpx's and FSharpLint's come from Instar's own first complete runs instead ([below](#a-first-reference-and-its-audit)).

| Repository | Reference run | Killed | Survived | No coverage | Timeout | Runtime error |
|---|---|---|---|---|---|---|
| Argu | `20261208-130939` (after the final host changes; all four trial runs agree) | 326 | 149 | 71 | 13 | 0 |
| FsToolkit | `20261208-092004` (per-test selection; IcedTasks rechecked after the final host changes, identical) | 415 | 20 | 91 | 49 | 34 |

## How M1 and M2 will run the suite

**M1** (exit criterion: "Argu and FsToolkit: verdicts identical to the trial runs"):

1. Set each repository up as above.
2. Run `instar run` with the projects from `repo.json`.
3. Compare Instar's report with `expected-verdicts.tsv` by mutant key.
4. Pass only if:
   - **The same mutants exist.** No missing or extra keys, unless the generator deliberately changed, and the
     difference is explained and re-baselined.
   - **Every mutant lands in the same class.** The classes are:
     - *detected:* Killed, Timeout, RuntimeError;
     - *undetected:* Survived;
     - *not covered:* NoCoverage.
   - **Exact status differences inside the detected class are reported, not failed.** The trial saw 5 FsToolkit
     mutants move from Killed to Timeout between whole-suite and per-test runs: they hang in task state-machine
     code, and either outcome detects them.
5. Run on SDK 10 and SDK 11 (M0 decision D3): generated code must compile with the user's compiler. *M1 ran SDK 10 only
   (owner's choice, 2026-12-12): SDK 11 is checked on the benchmark in CI (M1 exit criterion 2), and the acceptance
   runs on SDK 11 move to M2, with the long-run hardware. M2 T12 ran them on 2026-12-18: Argu and FsToolkit pass on
   SDK 11.0.101 with no verdict changed by the compiler, and FSharpx.Collections and FSharpLint build instrumented with
   nothing rolled back.*

[`run.fsx`](run.fsx) does steps 1 to 4 with an installed tool (from `scripts/test-install.sh` with `INSTAR_TOOLS` set),
in a fresh clone under the system's temporary folder (outside this repository, whose build settings would otherwise
reach it), and writes the comparison next to the clone:

```sh
INSTAR_TOOLS=/tmp/instar-tool scripts/test-install.sh
dotnet fsi acceptance/run.fsx argu --instar /tmp/instar-tool/instar --from ~/checkout/fsprojects/Argu
dotnet fsi acceptance/run.fsx argu --report <mutation-report.json>   # compare an existing report only
```

`--from` clones from a local clone instead of the URL in `repo.json`; `--sdk` writes an SDK version into the clone's
`global.json` for step 5, before the prepare commands, so that they run with it too: a local tool restored by SDK 10
isn't found by SDK 11 (FSharpx's `dotnet paket`, M2 T12). A `config` object in `repo.json` (FSharpx's longer baseline
limit) is written beside the clone as `instar.json` and passed with `--config`.
`--sample <n>` (with `--seed`, default 1) runs n random mutants and compares them: every expected mutant must still be
there and no other, as Instar generates and builds them all, and those in the sample need the expected verdict (M5
decision D2: the long repositories on Windows and macOS). `--report` compares a sample's report too.
`--sample-per-class <n>` (with `--seed`, default 1) runs at most n mutants
of each cost class in each test project, for M2's cost profile: such a run isn't compared, works without expected
verdicts, and writes `run.md`; [`tools/cost-profile/profile.fsx`](../tools/cost-profile/profile.fsx) turns its report
into time per class. `--sample-class <class,...>` keeps only the cost classes listed (`warm`, `warmWide`, `fresh`).
`--fresh-tests auto|selected|all|both` passes Instar's hidden option of that name: `both` runs each mutant that needs a
fresh process with its selected tests, which give the verdict, and with the whole suite too, and counts where the two
differ (M2 exit criterion 2). `--stalls stop|ignore|check` passes the hidden option of that name: `check` records each
run that goes silent past its stall limit and lets it go on, so one run compares stall detection with the plain time
limits (M2 T4). `--estimate first` runs `instar estimate` before the run and writes how far off it was to `estimate.md`
(M2 exit criterion 4); `--estimate only` stops there, and makes no reference.
`--doctor only` restores the test projects and runs `instar doctor` with the same projects and options, and no build: it
must find nothing wrong and change no file (M5 exit criterion 3). `--change` also goes with `--report`, to compare a
changed-code run's report later. `--budget <time>` checks a run with a
time budget: that it ends in time, and is honest about the mutants it left (M2 exit criterion 5). `--parallel <n>` passes Instar's option of that name; with `--parallel 1` and the same
sample, [`tools/compare-reports/compare.fsx`](../tools/compare-reports/compare.fsx) checks a parallel run's verdicts
against the serial run's, mutant by mutant (M2 T6). The runs are long enough to heat a laptop: one repository at a time, with a pause between.

**M2** (cost control): FSharpx.Collections and FSharpLint's Core.Tests must run end to end on the long-run hardware. The
trial could only sample them: whole-suite runs per mutant projected to many hours (see each `repo.json`'s notes). Their
reference is M2's first complete run of each, on 2026-12-17 (88 min for FSharpLint, 75 for FSharpx.Collections), after a
survivor audit like the trial's: [below](#a-first-reference-and-its-audit).

**Where the long runs happen** (product plan §11; [M2 decision
D1](../docs/milestones/m2-cost-control.md#d1-where-the-long-runs-happen), settled 2026-12-13): on an on-demand Azure VM,
Linux x64 `Standard_D16as_v6` (16 vCPUs, 64 GiB). A script creates it for each session, installs SDK 10 and 11, copies
the packed tool and this folder, clones the pinned repositories from their public URLs, runs `run.fsx`, copies the
results back and deletes the VM, with auto-shutdown as a backstop (M2 T1). The owner approves each session with its
expected hours and cost. Timings from the VM are reported as the VM's, apart from laptop timings. Argu and FsToolkit
regression runs can move there too. Not GitHub Actions minutes, not the AKS cluster, and not a laptop for the multi-hour
ones.

```sh
scripts/vm-run.sh --hours 1 argu                    # checks quota, shows the cost, asks, runs, deletes the VM
scripts/vm-run.sh --hours 1 argu fstoolkit:11.0.101 # several runs in one session; <name>:<sdk> passes --sdk
scripts/vm-run.sh --hours 5 fsharpx/20              # <name>/<n> passes --sample-per-class n, for the cost profile
scripts/vm-run.sh --hours 3 argu+both fsharplint/60,fresh+both # /<n>,<class> samples only that class; +<mode> passes --fresh-tests
scripts/vm-run.sh --hours 1 argu~check fstoolkit~check # ~<mode> passes --stalls
scripts/vm-run.sh --hours 3 fsharplint/20 fsharplint/20%1 # %<n> passes --parallel n: here a parallel and a serial sample
scripts/vm-run.sh --hours 1 argu@change            # @change: a changed-code run on repo.json's "change" (criterion 3)
scripts/vm-run.sh --hours 5 fsharplint^first fsharpx^first # ^first: estimated, then run; without expected verdicts, a first reference
scripts/vm-run.sh --cleanup                         # deletes a session's resource group left behind
```

Results land in `.vm-runs/<time>/` (ignored by git): each run's `comparison.md` (or `reference.md` or `run.md`), `profile.md`, console
output and Instar run folder,
the session's log, and `machine.txt` with the VM's processor, memory and SDKs. The script's header lists its checks,
options and exit codes. Argu's first VM run (M2 T1) passed status for status in 8.4 min, against 5.0 on the laptop.

**On Windows** (M5 D2), `scripts/vm-run-windows.sh` does the same on a Windows VM, with its session in
`scripts/vm-session-windows.ps1`. The VM is Windows 11 Enterprise by default, as developers use. Microsoft allows
Windows client images in Azure for development and testing, by eligible subscribers, on its dev/test offers; check
that the offer's terms cover you. The plan checks the subscription's offer by its quota id (`MSDN_*` or
`MSDNDevTest_*`); any other subscription needs `--windows-server`.
It isn't deployed with `--license-type Windows_Client`, which claims Multitenant Hosting Rights (Windows E3/E5 or VDA
licenses, for production). `--windows-server` gives Windows Server 2025
Datacenter instead, its license included at about twice the rate.

The session installs the SDKs, Git for Windows and the tool. Git for Windows' bash runs repo.json's prepare commands
and the benchmark. It's named by full path in `INSTAR_ACCEPTANCE_BASH`, which `run.fsx` uses for them, as a bare `bash` can
start System32's WSL launcher instead. Besides the acceptance runs, it takes `tests` (the full `dotnet test`) and
`benchmark`. The
repository's tracked files are copied as they are in the working tree.

```sh
scripts/vm-run-windows.sh --plan argu tests        # checks, shows what it would create and the cost; creates nothing
scripts/vm-run-windows.sh --hours 1 argu fstoolkit tests benchmark
scripts/vm-run-windows.sh --hours 3 fsharpx/20 fsharplint/20  # per-class samples, as on Linux (not yet compared)
scripts/vm-run-windows.sh --interactive --hours 2  # the tools installed, then RDP and SSH from here until Enter
scripts/vm-run-windows.sh --windows-server --hours 1 argu
scripts/vm-run-windows.sh --cleanup
```

Results land in `.vm-runs/windows-<time>/`, as above, with `machine.txt` giving the Windows build and whether
Defender's real-time protection was on (it's left on, as on a developer's machine).

## In CI, on three systems

The workflow [`acceptance.yml`](../.github/workflows/acceptance.yml) (M5 decision D2) runs the installed tool with
`run.fsx` on GitHub's runners, in ten jobs:

| Repository | Linux | Windows | macOS |
|---|---|---|---|
| Argu, FsToolkit | complete | complete | complete |
| FSharpx.Collections, FSharpLint | not here: complete on the VM (above) | sample of 300 | sample of 300 |

```sh
gh workflow run acceptance.yml                                        # all ten
gh workflow run acceptance.yml -f repository=argu -f os=windows-latest # one of them
gh workflow run acceptance.yml -f repository=fsharplint -f seed=2     # another sample
```

A job fails if its comparison does. The run's page shows each `comparison.md`, and the artifacts also have the report,
the console output and Instar's log. On Windows the clones keep their line endings (`core.autocrlf false`), as in the
VM's session: Argu has no `.gitattributes`, and the text of a mutant over several lines would differ with CRLF.

## A first reference and its audit

A repository without expected verdicts gets them from its first complete run (M2 T11, exit criterion 1):

1. **Run it**, on the VM: `scripts/vm-run.sh --hours <h> <name>^first`. With nothing to compare, `run.fsx` checks the
   run itself and writes `reference.md`: a `--full` run that ended by itself, built in Debug, every mutant a test
   reaches with a final verdict, within 3 hours. `estimate.md` has exit criterion 4's comparison. The test projects'
   instrumented builds come back in `instrumented/`.
2. **Check the report** against the trial's mutants, on the laptop: none may be missing.

   ```sh
   dotnet fsi acceptance/run.fsx fsharpx --report <mutation-report.json>
   ```
3. **Audit 20 random survivors.** [`sample-survivors.fsx`](sample-survivors.fsx) picks them, the same ones for the same
   report and seed, and writes a worksheet with each one's change in its context and the tests that ran it:

   ```sh
   dotnet fsi acceptance/sample-survivors.fsx <mutation-report.json> --out acceptance/fsharpx/survivor-audit.md
   ```

   Each is judged by hand: a **real gap**, shown through the public API; an **equivalent**, argued from the code; or a
   **tool error**, a bug to fix before the run can be a reference. For the first, write a probe, a script that references
   the instrumented assemblies by name and prints `== <scenario>` before each scenario's output, and run it with each
   mutant active. [`run-probe.sh`](run-probe.sh) says which scenarios change, and whether the probe reaches the mutant at
   all:

   ```sh
   acceptance/run-probe.sh <results>/instrumented/FSharpx.Collections.Tests/debug acceptance/fsharpx/probe.fsx 513 514
   ```
4. **Record it:** `--record` writes `expected-verdicts.tsv`, and `additions.tsv` with the mutants gained since the trial,
   and prints what goes in `repo.json`. From then on the repository's runs are compared.

   ```sh
   dotnet fsi acceptance/run.fsx fsharpx --report <mutation-report.json> --record acceptance/fsharpx
   ```
5. **Check earlier changed-code runs** against it: `run.fsx fsharpx --report <its report> --change repo`.

## New mutators

Mutators added since the references (M6) add mutants to every repository. Their mutants get verdicts, an audit and a
place in `additions.tsv` (M6 decision D4, exit criteria 3 and 4):

1. **Run it**, on the VM, with the new mutators named:

   ```sh
   scripts/vm-run.sh --hours 4 --new-mutators Numeric,Empty,List,Format,StringMethod,OperatorValue \
     argu^first fstoolkit^first fsharpx^first fsharplint^first
   ```

   `run.fsx --new-mutators` compares the references' mutants as always. A reported mutant they don't have is a new one
   if it's of a mutator named, or, for `OperatorValue`, an operator passed as a value (`(+)`, `((<) 0)`): the existing
   operator mutators mutate those since M6, and only the source tells them from infix operators. New mutants are
   listed apart in `comparison.md`, by mutator, with their CompileErrors (M6 D5 revisits a mutator that loses more
   than 10% to them), and written to `new-mutants.tsv`. Each needs a final verdict, but none fails the comparison; any
   other extra mutant still does, and so does a reference's mutant that's missing, even one a new rule removed on
   purpose (since M6, Conditional leaves `if (=) x 0` to Equality): it's explained before the run counts. The four
   references had none on 2026-12-20.
2. **Audit 10 random survivors** of the new mutators, judged as above (real gap, equivalent or tool error). The run
   keeps its instrumented builds in `<results>/instrumented/` for the probes (`run-probe.sh`; since 2026-12-21: the
   2026-12-20 session's were rebuilt on a laptop, from the same commit and Instar, with every mutant's id checked):

   ```sh
   dotnet fsi acceptance/sample-survivors.fsx <mutation-report.json> --count 10 --only <results>/new-mutants.tsv \
     --out acceptance/argu/new-mutators-audit.md
   ```
3. **Record them:** with the same names, `--record` appends them to `additions.tsv`, if the comparison passed. Say in
   `repo.json`'s notes which mutators they come from.

   ```sh
   dotnet fsi acceptance/run.fsx argu --report <mutation-report.json> \
     --new-mutators Numeric,Empty,List,Format,StringMethod,OperatorValue --record acceptance/argu
   ```

## Changing a pin or a reference

Move a pin, change a patch, or re-baseline expected verdicts only on purpose, in a commit that says why. Re-baselining
means a new reference run, a check of the differences against the old one, and regenerating the TSV with
`extract-expected.fsx`. When only some verdicts move for one explained cause, `changes.tsv` records them instead,
so the trial's file stays the trial's.
