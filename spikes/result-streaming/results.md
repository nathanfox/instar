# Results as tests finish: results

- **Date:** 2026-12-15
- **Question:** for M2 decision D3 (stall detection), does each framework report each test's result as it finishes
  through Microsoft.Testing.Platform's server mode, or only at the end of the run?
- **Run:** `dotnet run --project spikes/result-streaming -- <test assemblies>` (and `--hang`), on macOS arm64, 10 cores,
  16 GB; the five small suites in `suites/` (build each first), and four real ones built plainly

## Answer

Yes, for every framework. Updates arrive in batches, about 0.2 s after a test finishes. A test still running when a
batch goes out is reported as `in-progress`; a faster one is reported only when it's done.

Six tests of one second each, one at a time, the second of two runs in one server:

| Suite | Total | First result | Longest silence between results | `in-progress` reported |
|---|---|---|---|---|
| Expecto | 6,019 ms | 1,207 ms | 1,207 ms | 6 |
| FsCheck (xUnit v3) | 6,021 ms | 1,207 ms | 1,207 ms | 6 |
| MSTest | 6,015 ms | 1,206 ms | 1,206 ms | 6 |
| NUnit 5 | 6,020 ms | 1,209 ms | 1,209 ms | 6 |
| xUnit v3 | 6,015 ms | 1,206 ms | 1,206 ms | 6 |

With one test spinning for ever (`--hang`), every framework had reported the tests that finished before it, then the
hanging one as `in-progress`, then nothing. xUnit v3 (and FsCheck on it) orders tests at random, so fewer had run.

Whole suites, both runs in one server:

| Suite | Framework | Tests | Run | Total | Longest silence | Slowest test |
|---|---|---|---|---|---|---|
| Argu.Tests | xUnit v3 | 141 | 2nd | 117 ms | 117 ms (one batch) | 4 ms |
| FsToolkit.ErrorHandling.Tests | Expecto | 2,293 | 2nd | 2.7 s | 0.28 s | 0.23 s |
| FSharpx.Collections.Tests | Expecto | 1,007 | 2nd | 38 s | 2.5 s | 36 s |
| FSharpLint.Core.Tests | NUnit 5 | 1,027 | 1st | 72 s | 13 s | 18 s |
| FSharpLint.Core.Tests | NUnit 5 | 1,027 | 2nd | **345 s** | **181 s** | 186 s |

## For T4

- **Silence is measured between updates of any kind,** a test's start included.
- **The limit comes from the slowest test, not the longest silence alone.** FSharpx's 36 s test runs beside others that
  keep reporting; under a mutant that ends those early it runs alone, and 36 s of silence is healthy. The longest
  silence counts too: it holds what no test is charged for (start-up, fixtures).
- **A healthy run can be silent for minutes when the machine is short of memory.** FSharpLint's Core.Tests peaks at
  about 10 GB; its second run in one process took 4 to 5 times its first here, twice (the second time with sleep
  prevented), while swap grew from 9.9 to 14.6 GB. No multiple worth having allows for that; today's time limit for
  that suite (3 times plus 30 s, 247 s) would have stopped it as well.
