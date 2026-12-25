# Benchmarks

| Suite | Language | Origin |
|---|---|---|
| `EdgeCases/` | F#, five test frameworks | Copied from `fsharp-mutate-research/samples/EdgeCases` (private; 2026-12-07) |
| `EdgeCasesPaket/` | F#, Paket | Copied from `fsharp-mutate-research/samples/EdgeCasesPaket` (private; 2026-12-07) |
| `EdgeCasesCSharp/` | C#, five test frameworks | Written for Instar (PoC 0); see its README |

Each marked source line carries the expected verdict for every mutant on it (`//@` markers), and
`tools/compare/compare.fsx` scores a tool's report against them. The research repo keeps the original F# suites
unchanged, as the record of its own results; Instar's PoCs use these copies.

Stryker.NET runs on `EdgeCasesCSharp/` through three scripts, with the same seven (test project, library) pairs:

- `run-stryker.sh` runs the pinned release and scores it, writing a folder under `results/` (the baseline is
  `results/stryker-20261207-175423`).
- `stryker-fixtures.sh` runs the pinned release, or `--version` another, and keeps the JSON reports as the reader's
  test fixtures in `tests/Instar.Report.Tests/fixtures/stryker/<version>/`, with machine paths rewritten (M4 D9).
- `stryker-latest.sh` runs the latest Stryker.NET release on nuget.org (stable and listed), or `--version` another,
  through `stryker-fixtures.sh`, ranks the reports with the fake `claude` CLI (no model call) and checks that
  every survivor is ranked or listed with a reason. It reports any count that differs from 5.2.0's, and fails only
  when Instar can't read, combine or rank the reports (M4 D9, T7). CI's nightly `stryker-latest` job runs it.

All three suites' `global.json` select the repository's SDK, so a newer SDK installed beside it isn't picked up.

## Changes since the copy

PoC 3 (IL mutation) was the first tool to generate some mutants, and it exposed three gaps in the benchmarks.
Each fix makes the tests or markers say what was intended, without moving any marked line.

- **Removing `abs` survived** in both languages (`EdgeCases` `Objects.fs:50`, `EdgeCasesCSharp` `Objects.cs:52`).
  Each test point had one negative coordinate, so removing the other `abs` changed nothing. The tests now also
  check a point with the other coordinate negative.
- **`words.Count(w => w.Length > 3)`** was tested with two words on each side of the comparison, so the true
  negation `<= 3` gave the same count. The test now has three long words and two short ones.
- **A marker couldn't single out one mutant of a kind.** `xs.First()` plants a gap for Stryker's
  `First`→`FirstOrDefault`, but `modulefn=survived` also covered IL's `First`→`Last`, which the tests kill.
  `compare.fsx` now accepts a narrower key, `kind(text)`, applied only to mutants whose description contains
  `text`, so the marker reads `modulefn(FirstOrDefault)=survived; *=killed`.

All committed scorecards were rescored with the extended `compare.fsx`: none changed.

PoC 4 (the AI judge and mutant proposals) found two more kinds of problem:

- **`equiv` markers that hold only under a precondition the code doesn't enforce.** The judges found an input
  that kills each of them, and running the inputs confirmed it:

  | Site | Precondition | Counterexample |
  |---|---|---|
  | F# `clamp` and C# `Clamp`, the `n < lo` mutant | `lo <= hi` | `clamp 5 3 5` |
  | F# generic `clampTo`, both boundary mutants | no signed zeros | `clampTo 0.0 1.0 -0.0` |
  | F# `insertSorted` | sorted input | `insertSorted 1 [1; 0]` |
  | F# `findById` | unique IDs | duplicate IDs |
  | F# `GetHashCode` swap | only the equality contract is observed | `{ Value = "a" }.GetHashCode()` |

  These sites are now marked `equiv-given`, with the precondition in the comment above. `compare.fsx` scores
  `equiv-given` like `equiv`, because the tests respect the precondition. The marker still records that a test
  breaking the precondition would kill the mutant.

  On the same reasoning, the C# `await Task.Yield();` removals are `equiv-given` too: without the yield, the task
  can complete synchronously, which a caller could see through `IsCompleted`.
- **Two test-data coincidences.**
  - `circle 2.0` is the one radius where area equals circumference, so area → circumference survived. The test now
    also checks `circle 3.0`.
  - `countWhere (fun x -> x > 2) [1; 2; 3; 4]` has two elements on each side of the predicate, so inverting it
    survived. The data is now `[1; 2; 3; 4; 5]`.

  Rechecked: the checker now reports both proposals killed.

No marked line moved, every committed scorecard rescored identically, and all 146 F# tests pass.
