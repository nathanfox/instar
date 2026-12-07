# Benchmarks

| Suite | Language | Origin |
|---|---|---|
| `EdgeCases/` | F#, five test frameworks | Copied from `fsharp-mutate-research/samples/EdgeCases` (2026-12-07) |
| `EdgeCasesPaket/` | F#, Paket | Copied from `fsharp-mutate-research/samples/EdgeCasesPaket` (2026-12-07) |
| `EdgeCasesCSharp/` | C#, five test frameworks | Written for Instar (PoC 0); see its README |

Each marked source line carries the expected verdict for every mutant on it (`//@` markers), and
`tools/compare/compare.fsx` scores a tool's report against them. The research repo keeps the original F# suites
unchanged, as the record of its own results; Instar's PoCs use these copies.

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
