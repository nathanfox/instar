# EdgeCasesCSharp

The C# counterpart to the F# EdgeCases suite in `../fsharp-mutate-research/samples/EdgeCases` (a private
repository). It's C# code covering the constructs that are hard for mutation tools, with the expected verdict for
every mutation site written next to it. Tests are deliberately strong in most places and deliberately weak in a few
marked places ("planted gaps").

It exists so Instar's "universal" claims can be measured on more than one language. Unlike F#, C# already has a
maintained mutation tool, Stryker.NET, whose scorecard is the baseline (see [Baseline](#baseline-strykernet-520)).

## Layout

| Project | Contents | Tested by |
|---|---|---|
| `src/EdgeCases.Core` | Most constructs, one file per category | All five test projects, each testing a different slice |
| `src/EdgeCases.Inline` | `[MethodImpl(AggressiveInlining)]` helpers, reached only through Core | MSTest, through Core only |
| `src/EdgeCases.Multi` | Multi-targeted `net8.0;net10.0` | MSTest |
| `src/EdgeCases.Generator` | A source generator that writes half of `Core/Tables.cs` | (build-time only) |
| `tests/EdgeCases.Tests.XunitV3` | Arithmetic, Patterns, Nullability, Layout | |
| `tests/EdgeCases.Tests.NUnit` | Arithmetic, Async, Loops, Rare, Tables (plus `InternalsVisibleTo`) | |
| `tests/EdgeCases.Tests.MSTest` | Arithmetic, Init, Objects, CrossInline, Multi | |
| `tests/EdgeCases.Tests.TUnit` | Arithmetic, Operators, Constants, Linq | |
| `tests/EdgeCases.Tests.CsCheck` | Arithmetic and Properties, as property-based tests (CsCheck on xUnit v3) | |

`Arithmetic.cs` is tested strongly by every framework, as a cross-check that each runner works.

All test projects use Microsoft.Testing.Platform (`global.json` opts in). Packages are pinned centrally in
`Directory.Packages.props`. Run the tests with `dotnet test --solution EdgeCasesCSharp.slnx` (157 tests, all
passing at baseline).

## Categories

The categories map onto the F# suite's 12:

| # | F# category | C# file and constructs |
|---|---|---|
| 1 | Operators and inference | `Operators.cs`: long/double/decimal, bitwise, `checked`, unary, `++`, `+=`, string `+`, a user-defined operator |
| 2 | Pattern matching | `Patterns.cs`: switch expressions, relational, `and`/`or`, property and list patterns, `when` guards |
| 3 | Constants | `Constants.cs`: `const`, default parameter values, attribute arguments, enum values, `case` labels |
| 4 | Computation expressions | `Async.cs`: `async`/`await`, iterators (`yield return`/`yield break`), `IAsyncEnumerable` |
| 5 | Option, Result, unions | `Nullability.cs`: `??`, `??=`, `?.`, nullable values, a `Result<T>` record |
| 6 | Collection functions | `Linq.cs`: LINQ method swaps, lambdas inside query chains |
| 7 | Recursion and loops | `Loops.cs`: recursion, mutual recursion, `while`, `do`/`while`, `for`; several mutants never terminate |
| 8 | Code that runs once per process | `Init.cs`: static readonly fields, a static constructor, `Lazy<T>`, mutable static state |
| 9 | Object-oriented code | `Objects.cs`: interfaces, primary constructors, abstract/override, indexers, events, structs, custom equality |
| 10 | Layout stress | `Layout.cs`: multi-line query chains, lambdas with bodies, raw and verbatim strings, nested conditionals, `switch` |
| 11 | Rare features | `Rare.cs`: `#if DEBUG`, expression trees (the counterpart to quotations), local functions, `[GeneratedRegex]`, regex, `internal`, untested code. `Tables.cs`: source-generated half (the counterpart to `.fsi` files) |
| 12 | Inlining across projects | `CrossInline.cs` calling `EdgeCases.Inline`. C# has no compile-time `inline`, so this mostly matters for IL and runtime-patching tools, and for tools that can't reach a library tested only indirectly |

## Expected-verdict markers

Same format as the F# suite: `//@ kind=status|status; *=status` at the end of a line. See the F# suite's README
for the full table. A narrower key `kind(text)` applies only to mutants of that kind whose description contains
`text`; for example `modulefn(FirstOrDefault)=survived; *=killed` (see `../README.md`). Kinds added or used differently for C#:

| Kind | Meaning |
|---|---|
| `statement` | a statement removed (`return x;`, `i++;`, `await Task.Yield();`) |
| `checked` | `checked(...)` removed |
| `cond` | also covers conditional expressions forced to `true ?`/`false ?` and `!` added or removed |
| `negate` | also covers `is` <-> `is not` |
| `logic` | also covers pattern `and` <-> `or` and `^` -> `==` |
| `modulefn` | LINQ and `Math` method swaps |
| `regex` | regular-expression mutants (not scored here) |

Mutants that are compile errors in C# are marked `dropped`:

- removing `return value;` from a non-void method or a `switch` section
- a forced `true ?`/`false ?` that skips the `out var` or pattern assigning a variable the branch uses
- pattern mutants that overlap a later arm or can never match

Markers assume the default Debug build.

Score a report with `tools/compare/compare.fsx` (Instar's copy, extended for C#):

```bash
dotnet fsi tools/compare/compare.fsx --source bench/EdgeCasesCSharp --stryker <report.json> [--stryker <another.json>] --out scorecard.md
```

## Baseline: Stryker.NET 5.2.0

Run with `bench/run-stryker.sh`: one Stryker run per (test project, library) pair, using the preview MTP runner
(`--test-runner mtp`). Results are in `bench/results/stryker-20261207-111725/`.

Rerun after the benchmark fixes found by PoC 3 (`bench/README.md`): `bench/results/stryker-20261207-175423/` gives
the same scorecard, 232 correct, 10 equivalent and 0 wrong verdicts.

| Metric | Result |
|---|---|
| Wrong verdicts | **0** |
| Correct verdicts | 232, plus 10 equivalent mutants surviving as expected |
| Sites with no mutant (of 132 that should get one) | 4 (3%) |
| Mutants where none were expected | 2 |
| `Arithmetic.cs` per framework | 13 killed + 2 equivalent under each of xUnit v3, NUnit, MSTest, TUnit, CsCheck |
| Wall time | 63 s for 7 runs, on the host (Apple Silicon), not the sandbox. Not comparable with the F# sandbox timings |

Stryker.NET is open source, so it was run on the host rather than in the sandbox.

What Stryker didn't do:

- **Libraries reached only through another project.** Run from the test project, or from the library with
  `--test-project` (the documented route), Stryker fails with "Could not find an assembly reference to a mutable
  assembly ... No project found". Only solution mode (`--solution`) mutates `EdgeCases.Inline`. This is the same
  gap the Stryker F# PR showed. Since 5.3.0, Stryker.NET refuses `--project` in solution mode, so
  `EdgeCases.Inline.slnx` holds only that library and the MSTest project that tests it.
- **Missed sites:** `return 1;`/`return 2;`/`return 0;` in `Constants.Code` (Stryker has no numeric-literal
  mutator), and `(await reader.ReadToEndAsync()).Trim()` in `Async.cs` (no string-method mutant generated).
- **Unexpected mutants:** it mutates `case "a":` labels, which must be constants; both mutants fail to compile
  and are dropped.

### How the markers were checked

The first run (`stryker-20261207-111330-markers-v1`) reported 12 wrong verdicts. On inspection:

- **None of the 12 were Stryker errors.**
- **Nine were marker mistakes** (7 in `Nullability.cs`, 2 in `Patterns.cs`): mutants that are compile errors in C#
  (listed above) but were marked `killed`.
  Each was confirmed against the C# rules (definite assignment, pattern subsumption) before the marker changed.
- **One was a test mistake:** `Rect.ToString` was never called, so "no coverage" was the right verdict. The test
  now calls it without checking the text, which makes it a real planted gap.
- **Two were scorer limitations,** fixed in `compare.fsx`:
  - A mutant in a multi-line query chain is reported at the chain's start line, so it's now scored on the line
    where the text actually changes.
  - "Logical mutation" wasn't recognized as `logic`.

  Neither change alters the F# suite's scorecards: they were rerun on the research repo's Mutato and Stryker PR
  reports, and the only difference is that block-removal mutants on unmarked lines are labeled `block` instead
  of `other`.

A benchmark checked mainly against one tool's output risks being shaped to fit that tool. The marker changes above
follow from C# compile rules, not from Stryker's verdicts, but the first run of a second tool (Instar's PoCs) is the
real check.
