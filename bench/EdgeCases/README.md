# EdgeCases suite

F# code covering the constructs that are hard for mutation tools, with the expected verdict for
every mutation site written next to it. The tests are deliberately strong in most places and
deliberately weak in a few marked places ("planted gaps"). See
[docs/edge-case-plan.md](../../docs/edge-case-plan.md) for the rationale.

## Layout

| Project | Contents | Tested by |
|---|---|---|
| `src/EdgeCases.Core` | Most constructs, one file per category | All five test projects (each tests a different slice) |
| `src/EdgeCases.Inline` | `inline` helpers called from Core (inlining across assemblies) | MSTest, through Core only |
| `src/EdgeCases.Sig` | A `.fsi` signature file and a hidden helper | NUnit |
| `src/EdgeCases.Multi` | Multi-targeted `net8.0;net10.0` | MSTest |
| `tests/EdgeCases.Tests.Expecto` | Arithmetic, Operators, Constants, Collections | |
| `tests/EdgeCases.Tests.XunitV3` | Arithmetic, Patterns, OptionResult, Layout | |
| `tests/EdgeCases.Tests.NUnit` | Arithmetic, Expressions, Loops, Rare, Sig (plus `InternalsVisibleTo`) | |
| `tests/EdgeCases.Tests.MSTest` | Arithmetic, Init, Objects, CrossInline, Multi | |
| `tests/EdgeCases.Tests.FsCheck` | Arithmetic and Properties, as property-based tests only | |

`Arithmetic.fs` is tested strongly by every framework, as a cross-check that each runner works.

All test projects use Microsoft.Testing.Platform (`global.json` opts in), as current .NET 10
projects do. Packages are pinned centrally in `Directory.Packages.props`, including FSharp.Core:
without that pin, FsCheck pulls in FSharp.Core 5.0.2 and three property tests fail at runtime.

Run the tests with `dotnet test EdgeCases.slnx` (146 tests, all passing at baseline).

## Expected-verdict markers

Each line where mutants are expected ends with a marker:

```fsharp
elif score >= 70 then "C" //@ boundary=survived; *=killed
```

That reads: a boundary mutant (`>=` to `>`) should survive, because no test uses exactly 70;
any other mutant on this line should be killed. The format is `kind=status|status`, separated
by `;`, with `*` as the fallback kind.

| Kinds | Meaning |
|---|---|
| `boundary` | `<` and `<=` swapped, or `>` and `>=` |
| `negate` | comparison reversed (`>` to `<=`, `=` to `<>`) |
| `arith` | arithmetic or bitwise operator swapped |
| `logic` | `&&` and `\|\|` swapped |
| `cond` | condition forced to `true`/`false`, or `not` added or removed |
| `string`, `numlit` | literal changed |
| `list` | `a @ b` to `a` or `b`, `h :: t` to `t` |
| `format` | a format string's or interpolated string's text removed, its placeholders kept |
| `empty` | `string x` or a collection or string returned from a branch replaced by its empty value (`""`, `[]`, `[\|\|]`, `Seq.empty`) |
| `modulefn` | module or method function swapped (`List.min` to `List.max`) |
| `option`, `result` | `Some`/`None` or `Ok`/`Error` changed |

| Statuses | Meaning |
|---|---|
| `killed` | a test should fail (timeouts and crashes count as killed) |
| `survived` | a planted gap: the tests should miss this mutant |
| `equiv` | an equivalent mutant: it can't change behaviour, so it survives |
| `equiv-given` | equivalent only under a precondition the code doesn't enforce but every test respects (stated in a comment above, e.g. `lo <= hi`); scored as `equiv` |
| `nocover` | no test runs this code |
| `dropped` | the mutant doesn't compile (or a type-aware tool doesn't generate it) |
| `none` | no mutant should be generated here (constants, quotations, inactive `#if` branches) |
| `any` | not scored |

Score a tool's report with:

```bash
dotnet fsi tools/compare/compare.fsx --source samples/EdgeCases --stryker <report.json> [--stryker <another.json>] --out scorecard.md
dotnet fsi tools/compare/compare.fsx --source samples/EdgeCases --sabota <console.txt> [--sabota ...] --out scorecard.md
```

Repeated reports (one per test project) are merged: a mutant counts as killed if any run killed it.

Markers assume the default Debug build.
