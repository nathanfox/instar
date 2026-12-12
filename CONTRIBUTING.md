# Contributing to Instar

Thanks for your interest. Instar is a mutation testing tool for F#, which also merges Stryker.NET's reports for C#
and ranks surviving mutants with AI. The [product plan](docs/product-plan.md) describes where it's going. Each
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
| `tests/` | One test project per `src/` project, in the same language |
| `scripts/` | The install check, the benchmark with the installed tool (M1's exit criteria), and the DCO check |
| `tools/` | Development checks: `compare/` scores a benchmark run; `poc-parity/` shows the generator's output is exactly PoC 2's; `build-check/` runs the build pipeline on a repository and checks it changed nothing outside `.instar` |
| `bench/` | Benchmark suites with expected mutation verdicts |
| `poc/` | The proofs of concept and the real-world trial. **Frozen:** they're the record behind the plan, so they aren't changed. Product code is copied into `src/` and improved there |
| `spikes/` | Short experiments that settled a question for a milestone. Frozen, like `poc/` |
| `docs/` | Synthesis, product plan, milestones |

`poc/`, `bench/` and `spikes/` each contain empty `Directory.Build.props` and `Directory.Packages.props` files. They
stop the root build settings from reaching those projects, so they build exactly as they were recorded.

Third-party files kept in the repository sit in a `vendor/` folder (the HTML report's viewer, in
`src/Instar.Report/vendor/`) or, for tests only, beside their tests. Each comes with its licence and a README giving its
source and how to update it, and stays byte-for-byte as published.

## Conventions

- **Languages.** The CLI, configuration, generator and reports are F#. The test host and `MutantControl` are C#, for
  technical reasons:
  - `MutantControl` is compiled into users' mutated builds and loaded into their test processes. It must have no
    dependencies, and every F# assembly references FSharp.Core, which could clash with the version the user's
    project uses. It's also on the hot path, since every mutation site calls it, and it reads its control file
    through a raw pointer.
  - The host uses the Microsoft.Testing.Platform server-mode client, which ships only as C# source files.
- **Tests.** xUnit v3 on Microsoft.Testing.Platform, for both languages. `MutantControl` reads its settings once per
  process, so its tests drive it in a child process (`tests/Instar.MutantControl.Probe`).
- **Build settings.** Warnings are errors. Package versions are set only in `Directory.Packages.props`. Each project
  states its own `TargetFramework`. The root `Directory.Build.props` holds the shared settings.
- **Formatting.** Fantomas for F#, `dotnet format` for C#, both following `.editorconfig`. Text files use LF line
  endings (`.gitattributes`).
- **Exit codes** are part of the command-line contract and live in `src/Instar.Cli/ExitCode.fs`. Don't change an
  existing code's meaning.

## Continuous integration

| When | What runs |
|---|---|
| Every push | Build, format checks, tests and the install check, on Linux |
| Pull requests to `main` | The same on Linux, Windows and macOS, plus the DCO check |
| Nightly | The full matrix, if `main` changed in the last day |
| On demand | `gh workflow run ci.yml -f full_matrix=true` |

Changes to Markdown files and `docs/` alone skip the build (the DCO check still runs).

## Pull requests

Keep each pull request to one purpose, with tests for behaviour changes. Explain the why in the commit message: the
diff shows what changed.
