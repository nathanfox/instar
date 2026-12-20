# Contributing to Instar

Thanks for your interest. Instar is a mutation testing tool for F#. It will also rank surviving mutants with AI: its
own, and those in Stryker.NET's reports for C#. The [product plan](docs/product-plan.md) describes where it's going. Each
milestone's document in [docs/milestones/](docs/milestones/) holds its decisions and progress.

## Sign your commits (DCO)

Instar is [MIT-licensed](LICENSE). Contributions are accepted under the
[Developer Certificate of Origin](https://developercertificate.org/) (DCO), with no contributor licence agreement.
Signing off a commit certifies that you wrote the change, or otherwise have the right to submit it under the
project's licence.

Sign off every commit with `-s`:

```sh
git commit -s -m "Describe the change"
```

This adds a trailer with the name and email from your git configuration:

```
Signed-off-by: Your Name <you@example.com>
```

The email must match the commit's author email. A check on every pull request (`.github/workflows/dco.yml`) fails if
any commit lacks a matching sign-off. Run the same check locally before you push:

```sh
scripts/check-dco.sh origin/main HEAD
```

To sign off commits you've already made on your branch:

```sh
git rebase --signoff origin/main
git push --force-with-lease
```

## Build and test

You need the .NET 10 SDK, 10.0.400 or later (see `global.json`), and a full clone. Versions come from git tags via
[MinVer](https://github.com/adamralph/minver), which needs the history, so avoid shallow clones.

```sh
dotnet tool restore                 # Fantomas, from dotnet-tools.json
dotnet build Instar.slnx
dotnet test                         # Microsoft.Testing.Platform, selected in global.json
```

Before you open a pull request, also run what CI runs:

```sh
dotnet fantomas src tests           # format F# (CI runs it with --check)
dotnet format Instar.slnx           # format C# (CI runs it with --verify-no-changes)
scripts/test-install.sh             # pack, install the tool from a local feed, and run it
scripts/benchmark.sh                # install it, run it on both bench/ suites, score them, check it changed nothing else
```

## Repository layout

| Path | What it holds |
|---|---|
| `src/` | The product: the CLI and its libraries (one project per layer, see the [plan](docs/product-plan.md#4-architecture)) |
| `tests/` | One test project per `src/` project, in the same language; `Instar.Benchmark.Tests`, the pipeline on the benchmark suites; and `Instar.MutantControl.Probe`, a child process for `MutantControl`'s tests |
| `scripts/` | The install check, the benchmark with the installed tool (M1's exit criteria), the DCO check, and the long runs on a VM (`vm-run.sh` on your machine, `vm-session.sh` on the VM) |
| `tools/` | Development checks: `compare/` scores a benchmark run; `poc-parity/` shows the generator's output is exactly PoC 2's; `build-check/` runs the build pipeline on a repository and checks it changed nothing outside `.instar`; `compare-reports/` compares two reports mutant by mutant; `cost-profile/` gives a report's time per cost class; `estimate-check/` replays a report to see how often `instar estimate` would be within 30% |
| `bench/` | Benchmark suites with expected mutation verdicts |
| `acceptance/` | Real repositories, pinned, with their expected verdicts, and `run.fsx`, which runs the installed tool on one and compares; also the survivor audit's scripts (see its [README](acceptance/README.md)). The runs are long: on a VM (below), or one at a time on your machine |
| `poc/` | The proofs of concept and the real-world trial. **Frozen:** they're the record behind the plan, so they aren't changed. Product code is copied into `src/` and improved there |
| `spikes/` | Short experiments that settled a question for a milestone. Frozen, like `poc/` |
| `docs/` | Synthesis, product plan, milestones |

`poc/`, `bench/` and `spikes/` each contain empty `Directory.Build.props` and `Directory.Packages.props` files. They
stop the root build settings from reaching those projects, so they build exactly as they were recorded.

Third-party files kept in the repository sit in a `vendor/` folder (the HTML report's viewer, in
`src/Instar.Report/vendor/`) or, for tests only, beside their tests. Each comes with its licence and a README giving its
source and how to update it, and stays byte-for-byte as published.

## Long runs on a VM

The acceptance repositories take from 2 minutes (Argu) to over an hour (FSharpLint, FSharpx.Collections) on 16 vCPUs.
[`scripts/vm-run.sh`](scripts/vm-run.sh) runs them on an Azure VM it creates for the session and deletes afterwards:
`scripts/vm-run.sh --hours 1 argu fstoolkit:11.0.101`. It needs the Azure CLI, signed in, and 16 vCPUs of quota in the
region. Before creating anything it checks those, shows what it will create and the expected cost (about $0.73 an hour
for the default `Standard_D16as_v6` in East US 2), and asks. The VM's auto-shutdown, an hour after the expected end, is a
backstop; `--cleanup` deletes a session's resource group left behind. Results land in `.vm-runs/<time>/`. Run it from a
terminal that stays open, or detached, as it copies the results back and deletes the VM only when the runs are done. The
[acceptance README](acceptance/README.md#how-m1-and-m2-will-run-the-suite) lists the run specs.

## Conventions

- **Languages.** The CLI, configuration, generator and reports are F#. The test host and `MutantControl` are C#, for
  technical reasons:
  - `MutantControl` is compiled into users' mutated builds and loaded into their test processes. It must have no
    dependencies, and every F# assembly references FSharp.Core, which could clash with the version the user's
    project uses. It's also on the hot path, since every mutation site calls it, and it reads its control file
    through a raw pointer.
  - The host uses the Microsoft.Testing.Platform server-mode client, which ships only as C# source files.
- **F# style.** Functional idioms: records and unions in modules; module functions rather than members on records; a
  record of functions rather than an interface; no `class` or `interface` without an interop or language reason.
  Expected failures are `Result` (`instar run`'s stops go through the `result { }` builder in `Run.fs`). Local
  mutation only where it's justified, with a comment saying why. Recursion that replaces a loop must be
  tail-recursive. Tests make temporary folders through `withTempDir` and similar helpers, which delete them
  afterwards.
- **Tests.** xUnit v3 on Microsoft.Testing.Platform, for both languages. `MutantControl` reads its settings once per
  process, so its tests drive it in a child process (`tests/Instar.MutantControl.Probe`). The pipeline tests in
  `Instar.Benchmark.Tests` build and run the benchmark suites, about a minute in all; `INSTAR_SKIP_PIPELINE_TESTS=1`
  skips them, as CI's build job does on pushes, where the benchmark job covers them.
- **Build settings.** Warnings are errors. Package versions are set only in `Directory.Packages.props`. Each project
  states its own `TargetFramework`. The root `Directory.Build.props` holds the shared settings.
- **Formatting.** Fantomas for F#, `dotnet format` for C#, both following `.editorconfig`. Text files use LF line
  endings (`.gitattributes`).
- **Exit codes** are part of the command-line contract and live in `src/Instar.Cli/ExitCode.fs`. Don't change an
  existing code's meaning.

## Continuous integration

| When | What runs |
|---|---|
| Every push | On Linux: the build job (format checks, build, tests without the pipeline tests, the install check) and the benchmark job (`scripts/benchmark.sh` with SDK 10) |
| Pull requests to `main` | Both jobs on Linux and Windows, the benchmark also with SDK 11 on Linux, plus the DCO check |
| Nightly | As for pull requests, if `main` changed in the last day. Paused from 2026-12-19 until the included minutes reset on 2027-01-01 |
| On demand | `gh workflow run ci.yml -f full_matrix=true`: also macOS. Linux only without the flag |

While the repository is private, macOS runs only on demand (its minutes count ten times): run
`scripts/benchmark.sh` on a Mac at the end of each piece of work instead.

Changes to Markdown files and `docs/` alone skip the build (the DCO check still runs).

`scripts/ci-minutes.sh` estimates this month's billed Actions minutes from the jobs' durations (Windows counts twice,
macOS ten times), against the 2,000 a private repository on GitHub Free includes.

From 2026-12-20 until the minutes reset on 2027-01-01, the CI workflow is disabled (`gh workflow disable ci.yml`;
`gh workflow enable ci.yml` turns it back on): pushes run nothing. Each piece of work ends with the format checks, the
full `dotnet test` and `scripts/benchmark.sh` on the Mac; a Linux build, when one is needed, runs in a local container.

## Pull requests

Keep each pull request to one purpose, with tests for behaviour changes. Explain the why in the commit message: the
diff shows what changed.
