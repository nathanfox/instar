# Report fixtures

Reports the reader tests read (M4 T2, decisions D8 and D9). Machine paths are rewritten to `/work/...`.

| Folder | What it is | Made by |
|---|---|---|
| `stryker/5.2.0/` | The C# benchmark's seven reports from the pinned Stryker.NET release, one per (test project, library) pair | `bench/stryker-fixtures.sh` |
| `stryker/4.9.0/` | One report (the MSTest project on EdgeCases.Core) from the oldest release that writes schema `"2"` and runs on the benchmark: 4.0.0 to 4.8.1 crash reading SDK 10's projects | `bench/stryker-fixtures.sh --version 4.9.0 --runner vstest --pairs EdgeCases.Tests.MSTest--EdgeCases.Core` |
| `schema1/stryker-3.json` | A small schema `"1"` report in the shape Stryker.NET 3.x wrote (no `testFiles`): running 2.x or 3.x needs SDKs long out of support | By hand, from 3.6.1's report classes |

Each `stryker/<version>/runs.txt` records the release, runner, SDK and each pair's run. Moving the pin: regenerate with
the script, check the reader tests, and commit both.
