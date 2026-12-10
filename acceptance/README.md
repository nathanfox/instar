# Acceptance suite

Four open-source F# repositories, each pinned to a commit, that Instar must handle before a release. They come from
the [real-world trial](../poc/real-world-trial/README.md), where the PoC generator and warm host ran on them. The
benchmark in [`bench/`](../bench/) checks verdicts on synthetic code; this suite checks real builds, real test
frameworks and real run times.

Nothing here runs in CI yet, and M0 runs none of it. M1 and M2 add the runs (below).

## The repositories

| Folder | Repository | Commit | Test framework | Local patch | Expected verdicts | Milestone |
|---|---|---|---|---|---|---|
| [`argu/`](argu/) | [fsprojects/Argu](https://github.com/fsprojects/Argu) | `8dcad5b` | xUnit v3 | none | 559 mutants | M1 |
| [`fstoolkit/`](fstoolkit/) | [demystifyfp/FsToolkit.ErrorHandling](https://github.com/demystifyfp/FsToolkit.ErrorHandling) | `05df7b8` | Expecto | yes | 609 mutants | M1 |
| [`fsharpx/`](fsharpx/) | [fsprojects/FSharpx.Collections](https://github.com/fsprojects/FSharpx.Collections) | `679bf64` | Expecto + FsCheck, Paket | yes | none (sampled only) | M2 |
| [`fsharplint/`](fsharplint/) | [fsprojects/FSharpLint](https://github.com/fsprojects/FSharpLint) | `411401e7` | NUnit | yes | none (sampled only) | M2 |

Each folder holds:

- **`repo.json`:** the repository URL and full commit; the projects to build and mutate; the test assemblies; preparation
  commands; the target framework to analyse when the libraries multi-target; the trial's host settings; the
  reference run; and notes on what the patch changes and why.
- **`local.patch`** (if any): the trial's changes, copied unchanged from `poc/real-world-trial/repos/`. They make the
  repository build and test on .NET 10 under Microsoft.Testing.Platform, for example by upgrading NUnit 3.14, which
  can't serve a warm process. Each applies cleanly to its pinned commit (checked 2026-12-10).
- **`expected-verdicts.tsv`** (Argu and FsToolkit): one line per mutant from the trial's reference run.

## Setting one up by hand

```sh
git clone https://github.com/fsprojects/FSharpLint.git && cd FSharpLint
git checkout --detach 411401e76cf8a2be345161ea4d395f26e2e67dd2
git apply /path/to/instar/acceptance/fsharplint/local.patch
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
5. Run on SDK 10 and SDK 11 (M0 decision D3): generated code must compile with the user's compiler.

**M2** (cost control): FSharpx.Collections and FSharpLint's Core.Tests must run end to end on CI hardware. The trial
could only sample them: whole-suite runs per mutant projected to many hours (see each `repo.json`'s notes). They have
no expected verdicts yet. M2's first complete runs become their reference, after a survivor audit like the trial's.

**Where the long runs happen** is open (product plan §11): the AKS cluster or an on-demand cloud VM, decided at M1. Not
GitHub Actions minutes, and not a laptop for the multi-hour ones.

## Changing a pin or a reference

Move a pin, change a patch, or re-baseline expected verdicts only on purpose, in a commit that says why. Re-baselining
means a new reference run, a check of the differences against the old one, and regenerating the TSV with
`extract-expected.fsx`.
