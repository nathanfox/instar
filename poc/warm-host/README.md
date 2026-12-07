# PoC 1: warm-host

Throwaway proof of concept for mechanism M5 in [docs/brainstorm.md](../../docs/brainstorm.md): keep the user's own
Microsoft.Testing.Platform (MTP) test process warm across mutants, by driving it in server mode
(`--server jsonrpc`), and switch the active mutant at runtime through a memory-mapped file.

## What's here

| Path | Purpose |
|---|---|
| `MutantControl/` | `Instar.MutantControl` (netstandard2.0, no dependencies): the switch that instrumented code calls, `MutantControl.On(id)`. Reads the active id from a memory-mapped file (`INSTAR_MUTANT_FILE`, warm) or an environment variable (`INSTAR_ACTIVE`, cold). Records coverage and once-per-process hits (`INSTAR_COVERAGE_FILE`). |
| `instrumented/` | Hand-written mutant schemata: F# `Arithmetic.fs`, `Init.fs`, `Loops.fs` (EdgeCases), `Stock.fs` (EdgeCasesPaket), C# `Arithmetic.cs` (EdgeCasesCSharp), plus a manifest per fixture |
| `make-fixtures.sh` | Copies the three benchmark solutions into `fixtures/`, overlays the instrumented files, references the switch from the mutated project only, and builds |
| `Host/` | The driver. For each test project: a cold coverage pass, then every covered mutant warm (one MTP server, many `runTests` requests) and cold (one process per mutant). Writes Stryker-schema JSON reports |
| `run-all.sh` | Runs all 12 test projects with the research repo's LoadTracer startup hook, then scores the reports with `tools/compare/compare.fsx` |
| `results/<run>/` | Scorecards (committed); `raw/` holds reports, logs, summaries and load traces (not committed) |

PoC 2 extended the host: a manifest may give exact positions (`line`, `column`, `endLine`, `endColumn`) and a
status set by the generator (`CompileError` for mutants removed by rollback). PoC 1 manifests work unchanged.

The host uses Microsoft's client, `Microsoft.Testing.Platform.ServerMode.Client.Sources` 2.5.3.

## How the host decides a verdict

- **Warm:** it writes the mutant id into the mapped file, then sends `runTests`. Any failed, error or timed-out
  test means Killed, and fewer results than the baseline means RuntimeError. A request that outlives
  20 × baseline (at least 3 s) gets a Timeout verdict, and the server is restarted. If the server dies mid-run
  (stack overflow), the verdict is RuntimeError and the server is restarted.
- **Once-per-process code:** in the coverage pass, `MutantControl` records a mutant as "once" when the call stack shows
  it running inside a static initialiser (`.cctor`) or `Lazy` of the mutated assembly. Those mutants
  skip the warm server and run in a fresh process.
- **Cold:** `dotnet <test dll>` with `INSTAR_ACTIVE=<id>`. Exit 0 means Survived, exit 1 or 2 means Killed,
  and anything else means RuntimeError. Timeout is 5 × baseline (at least 15 s).

## Results (run `20261207-144451`, Apple Silicon, .NET 10.0.12)

12 test projects: F# EdgeCases under Expecto, xUnit v3, NUnit, MSTest and FsCheck; EdgeCasesPaket under Expecto
and NUnit; and C# EdgeCasesCSharp under xUnit v3, NUnit, MSTest, TUnit and CsCheck. 136 warm mutant runs in all.

| Scorecard | Correct | Equivalent (survived as expected) | False kills | False survivors |
|---|---|---|---|---|
| F# warm | 26 | 3 | 0 | 0 |
| F# cold | 26 | 3 | 0 | 0 |
| Paket warm | 3 | 1 | 0 | 0 |
| Paket cold | 3 | 1 | 0 | 0 |
| C# warm | 9 | 2 | 0 | 0 |
| C# cold | 9 | 2 | 0 | 0 |

Scorecards count marked sites, so the same site tested by five frameworks counts once. Only the instrumented files are scored.

### Against the success criteria

- **`Arithmetic` verdicts identical and correct under every framework:** met.
  - All 11 F# mutants give the same verdicts under all five F# frameworks: 9 killed, plus 2 equivalent mutants that survive as expected.
  - The same holds for all 11 C# mutants under all five C# frameworks.
  - Paket's `Stock.fs` is correct under both Expecto and NUnit.
  - No false survivors; the Stryker F# PR had 25.
- **`Init.fs` once-per-process mutants:** met.
  - The coverage pass flagged the `lazy` table (#20) and the module-level value (#21), and both ran in a fresh process and were killed.
  - All 4 sites, with 5 mutants, are correct.
- **`Loops.fs` infinite loops and crashes:** met.
  - Under NUnit, four mutants recurse without limit and overflow the stack (exit 134). Each crashes the server, which restarts in about 110 ms.
  - The infinite loop (#38) gets a Timeout verdict after 3.7 s, warm, against 15 s cold.
  - The host carries on through all of them.
- **Exactly one FSharp.Core, from the test's bin folder, in every test process:** met.
  - Checked in all 102 traced F# and Paket processes; no C# process loaded FSharp.Core.
  - Expecto's runner loads the test assembly itself into its own `Assembly.LoadFile` context. Everything it references (FSharp.Core, Expecto, the mutated library, the switch) resolves to the default context, one copy each.
- **Per-mutant overhead:** median milliseconds per Killed or Survived mutant.

  | Project | Warm | Cold |
  |---|---|---|
  | F# Expecto | 46 | 514 |
  | F# xUnit v3 | 4 | 154 |
  | F# NUnit | 9 | 572 |
  | F# MSTest | 2 | 462 |
  | F# FsCheck | 8 | 245 |
  | Paket Expecto | 12 | 234 |
  | Paket NUnit | 4 | 212 |
  | C# xUnit v3 | 5 | 161 |
  | C# NUnit | 8 | 499 |
  | C# MSTest | 2 | 443 |
  | C# TUnit | 3 | 430 |
  | C# CsCheck | 3 | 163 |

  Every warm median is under the 100 ms target. The whole matrix took 12.7 s of mutant time warm against 67.8 s
  cold, and most of the warm time is the one timeout and the two fresh-process mutants.
- **C# check (same host, unchanged):** met, under all five C# frameworks rather than the two required.
- **Kill criterion (repeated `runTests` unreliable for any framework):** not triggered. Every server advertises
  `multiRequestSupport: false`, but repeated sequential `runTests` requests on one connection worked under all
  seven framework setups. The flag seems to be about concurrent requests.

### The intermittent hang, and its cause

Earlier runs stopped dead after a crashing mutant: the host sat idle and `dotnet-stack` couldn't attach. It was in
state `T`, stopped, as were its parent shell and every other process in its group. The cause was a race in the host's own
restart code:

1. After a crash, it checked `MtpServerProcess.ExitCode` (still null), then read `ProcessId`.
2. `ProcessId` returns **0** once the process has exited, and the crashing server could exit between the two reads.
3. `Process.GetProcessById(0)` succeeds on macOS (pid 0 is `kernel_task`). `Kill(entireProcessTree: true)` then
   starts by sending `SIGSTOP` to the pid, and `kill(0, SIGSTOP)` means *every process in the caller's process group*.

The fix was to stop killing by pid and let `MtpServerProcess.Dispose()` kill through its own `Process` handle. A
lesson for the real tool: never resolve a process from an id that can be 0, and keep the `Process` handle you launched.

## Limits of this PoC

- The instrumentation is hand-written, and one marked `Loops.fs` site (line 37) has no mutant. Generating schemata is PoC 2.
- Once-per-process detection is only as good as the coverage pass: it sees what the tests reach on a cold run.
- Tests run in full for every mutant. Choosing only the tests that cover each mutant is a later optimisation.
- macOS only. The `SIGSTOP` trap is specific to Unix.

## Changes after code review (2026-12-07)

A high-effort review of the host and `MutantControl` led to these fixes. Rerunning PoC 1 and PoC 2 afterwards
gave the same scorecards and the same once-per-process sets, so the results above stand.

- **Restarts.** After a crash or timeout, the host clears the active mutant *before* restarting, then runs one
  baseline in the new process before the next mutant. Before this, that mutant was the new process's first run, so
  static initialisers and lazy values (and Expecto's test lists, built at discovery) could be computed under it.
- **Once-per-process detection.**
  - Static initialisers anywhere on the stack count, not just in the mutated assembly. That includes a test
    executable's module value (`let expected = add 2 3`), which F# initialises in a `.cctor` of
    `<StartupCode$…>`.
  - A `Lazy` counts only when its factory is user code: FsCheck runs properties inside `Lazy` factories of its own.
  - Every hit is checked, up to 1,000 per id, not just the first.
  - The coverage file records which frame made each mutant once-per-process (`why <id> …`).
- **No lost runs.** A failed restart no longer aborts the run: the remaining mutants run one process per mutant.
- **Smaller fixes.**
  - Skipped tests don't count as failures.
  - The manifest is validated before any test runs.
  - A stale coverage file is deleted before the coverage run.
  - `--modes` is validated.
  - The per-mutant mean counts only Killed and Survived runs.
  - The run scripts report host failures instead of hiding them.
