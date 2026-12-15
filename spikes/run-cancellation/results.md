# Stopping a run at its first failure: results

- **Date:** 2026-12-15
- **Question:** for M2 decision D4, does each framework stop a run promptly on `$/cancelRequest`, and is the same
  server fit for the next run afterwards?
- **Run:** `dotnet run --project spikes/run-cancellation -- <test assemblies>` (and `--stop-on-error`), on macOS arm64,
  10 cores; the small suites in `suites/` (build each first) and two real ones built plainly. Each row is three rounds
  in one server: a run stopped, then a whole run compared with the first

## Answer

Yes for Expecto, MSTest and xUnit v3 (and FsCheck on it). No for NUnit, whose process ends; NUnit has a setting of its
own that does the job.

Suites of six one-second tests, one at a time, cancelled at the first result (about 1.2 s in, of 6.1 s):

| Suite | Run ended after the cancel | Results by then | Next whole run |
|---|---|---|---|
| Expecto | 0.8 s | 1 | complete, same results |
| FsCheck (xUnit v3) | 0.8 s | 1 | complete, same results |
| MSTest | 0.8 s | 1 | complete, same results |
| xUnit v3 | 0.8 s | 1 | complete, same results |
| NUnit 5, adapter 6.4 | **the process ended** (exit code 0) | 1 | none |
| NUnit 5 with `StopOnError`, every test failing | ends by itself, 1.0 s in | 1 | complete, same results |

The 0.8 s is the rest of the test that was running. Real suites (Expecto, many tests at once):

| Suite | Whole run | Run ended after the cancel | Next whole run |
|---|---|---|---|
| FsToolkit.ErrorHandling.Tests (2,293 tests) | 3.2 s | 12 to 19 ms | complete, same results |
| FSharpx.Collections.Tests (1,007) | 37 s | 13 to 32 ms | complete, same results |

**Nothing runs on into the next run.** With a quick test beside two that spin for six seconds, Expecto's and xUnit v3's
replies came only when the two had finished (4.8 s after the cancel), as did NUnit's with `StopOnError`; the process
then used next to no processor time. No result arrived after its run's reply.

## For T5

- **Wait for the run's own reply.** The client's `CancellationToken` sends the cancel but gives up on the reply at once,
  so it can't say when the server is free. Send `$/cancelRequest` on the connection instead, with the request's number
  (the connection counts them from 1), and go on waiting. The reply to a cancelled run is an error, as expected.
- **NUnit:** the VSTest bridge reads run settings from the environment variable
  `TESTINGPLATFORM_EXPERIMENTAL_VSTEST_RUNSETTINGS`, and the adapter reads `<NUnit><StopOnError>` from them. The client
  has no way to pass command-line options.
- **The saving is the tests that hadn't started.** A failure in a suite's last seconds, or beside one slow test, saves
  little.
