# PoC 3: il-lab

Throwaway proof of concept for mechanisms M2 and M3 in [docs/brainstorm.md](../../docs/brainstorm.md). It
mutates compiled IL with Mono.Cecil, maps mutants back to source through PDB sequence points, and checks for
equivalent and duplicate mutants by comparing compiled output (trivial compiler equivalence, TCE) at IL and JIT
level. It also makes the C# decision: is IL mutation close enough to Stryker.NET to serve C#?

## What's here

| Path | Purpose |
|---|---|
| `IlLab/` | The tool (C#, Mono.Cecil 0.11.6). Commands: `instrument` (IL schemata and manifest), `tce` (IL and JIT comparison), `jit` (the JIT helper `tce` runs), and `dump` (a method's IL with its sequence points) |
| `make-fixtures.sh` | Copies F# EdgeCases and the C# benchmark into `fixtures/` unchanged and builds them in Debug |
| `run.sh` | Per fixture: TCE on the original assemblies, IL instrumentation, instrumented assemblies copied over the originals in every test bin folder, every test project through the PoC 1 warm host, then `compare.fsx` over **all** markers |
| `results/<run>/` | Scorecards (committed); `raw/` holds the manifest, TCE results, logs and reports (not committed) |

## How it works

### Choosing sites from IL

The mutators:

- **Opcode swaps:** arithmetic (`add`↔`sub`, `mul`↔`div`, `rem`→`mul`, checked variants included), bitwise, and
  unary `neg`/`not` removed.
- **Comparisons:** in value form (`clt`, `cgt`, `ceq`, and the negated `cgt; ldc 0; ceq` form) and branch form
  (`blt`, `bge`…). Each comparison gets a boundary mutant and a negation mutant.
- **Calls:**
  - `op_*` methods: decimal and user operators, only where the type defines the target.
  - F#'s generic comparison intrinsics.
  - F# collection modules, LINQ, `Math` and string methods.
- **Literals and conditions:** `ldstr` (string literal), `Some`→`None`, and `brtrue`↔`brfalse` (negated condition).

Each candidate maps to the nearest preceding sequence point, and is junk if:

- its method is `[CompilerGenerated]` (F#'s generated equality and comparison, C# records and auto-properties)
- it has no sequence point, or a hidden one
- its document is outside the source tree (code inlined from FSharp.Core)
- the point belongs to a different try/handler region (a generated `finally`)
- it's a C# lambda-cache null check
- it builds a C# expression tree

### Running mutants: IL schemata, not per-mutant DLLs

The brainstorm planned one DLL per mutant, run one process each. Since PoC 1's warm host exists, the switches go
straight into the IL instead. The mutated instruction becomes `ldc id; call MutantControl.On; brfalse …`, with the
alternatives inline. One instrumented assembly then serves every mutant, and the warm host runs them.

The rewrite adds a reference to `Instar.MutantControl` that the test apps' `deps.json` doesn't list, so the runtime
wouldn't find it. A startup hook (`DOTNET_STARTUP_HOOKS`) loads it first; `MutantControl` now has a no-op
`StartupHook` class for this. No test project is touched.

### TCE: one process, one assembly, raw machine code

`tce` writes a variant of each assembly. For every method with mutants, the variant holds the original plus one
clone per mutant in the same type, with `DebuggableAttribute` removed so the JIT optimises. One child process
JIT-compiles all of them with `DOTNET_TieredCompilation=0` and `DOTNET_JitDisasm`, and the bodies are compared.

This design comes from two checks made in this PoC:

- **`DOTNET_JitDisasm` and `JitStdOutFile` work on the shipped release runtime**, which the brainstorm had not
  verified.
- **Comparing across processes can't work.**
  - Addresses change on every run (ASLR), and arm64 code builds them from `movz`/`movk` immediates with no symbol
    names.
  - The JIT's own `JitDisasmDiffable` replaces every address with one placeholder. `"hello"` and `"world"` then
    compile identically, and so would any two calls the JIT doesn't inline: false equivalences.
  - Within one process and one assembly, the original and its clones use the same tokens and so the same
    addresses. Raw bodies can be compared, normalising only label names.

One refinement: an interface call goes through a per-call-site dispatch cell, so a clone never matches its original
raw. Within a method the JIT allocates cells in IL call order, so for mutants that only change an opcode, each
cell is replaced by its rank. Mutants that change a call target, a string or an option still have to match exactly.

There is also an IL-level comparison, after a small simplifier that drops `nop`s, `+0`, `-0` and `*1`.

## Results (run `20261207-182230`, Apple Silicon, .NET 10.0.12)

This run uses Instar's benchmark copies after the three gaps this PoC found were fixed (see
[the benchmark findings](#the-wrong-verdicts) and [bench/README.md](../../bench/README.md)). Before the fixes the
same mutants gave 5 (F#) and 7 (C#) wrong verdicts.

| | F# EdgeCases (4 libraries, 5 test projects) | C# benchmark (3 libraries, 5 test projects) |
|---|---|---|
| Candidates found | 710 | 347 |
| Filtered as junk | 439 (61.8%), of which 424 in compiler-generated methods | 152 (43.8%) |
| Mutants kept and run | 271 | 195 |
| Sites that should get a mutant | 162 | 132 |
| ...that got one | **133 (82.1%)** | **110 (83.3%)**; Stryker.NET reached 128 (97.0%) |
| Correct verdicts | 218, plus 11 equivalent | 177, plus 7 equivalent |
| Wrong verdicts | 4 | 4; Stryker.NET had 0 |
| Mutants on unmarked lines | 38 | 7 |
| Time | instrument 0.21 s, TCE 0.61 s, warm runs 15 s | warm runs 25 s |

### Against the success criteria

- **Coverage of at least 70% of marked sites:** met, with 82.1% for F# and 83.3% for C#. PoC 2's source schemata
  reached 92% on the same F# suite.
- **Junk at most 20%:** met after filtering.
  - **Before filtering**, junk is 61.8% (F#) and 43.8% (C#) of raw candidates, mostly compiler-generated members.
    The filters remove it before anything runs, so it costs nothing.
  - **After filtering**, an upper bound on residual junk is the mutants on unmarked lines plus the unrealistic ones:
    41 of 271 (15%) for F# and 9 of 195 (5%) for C#.
  - **What the F# residue is:**
    - about 33 mutants in pattern-match decision code: branches on `match … with` lines, and the `sub` in compiled
      `match` tables for strings and chars
    - 3 in loop code the compiler introduced for ranges
    - the rest are real code on lines without a marker
- **Unrealistic mutants:** 5 in all.
  - F#: `*`→`/` on two unit-of-measure expressions, which compile in IL because units are erased. The tests kill
    `w * h`, which the benchmark marks `*=dropped`.
  - F#: the string behind a `[<Literal>]` pattern, `match s with Greeting`.
  - C#: `nameof(Rare)`, and a list-pattern length check.
- **Equivalent and duplicate mutants, with zero false equivalents:** met.
  - **Of the 10 marked `equiv` sites per language:** TCE recognised 1 in F#, `v + 0`, at IL and JIT level. It
    recognised none in C#. All the others are semantic: boundary swaps where no input sits on the boundary, and
    module swaps that agree on the test data. The brainstorm expected this.
  - **What TCE found beyond the markers:**
    - **Duplicates:** 8 in F# (negating a branch duplicates negating the comparison that feeds it) and 1 in C#.
    - **Equivalents:** 5 C# pattern-matching branches the JIT proved dead.
    - **One equivalence is junk:** skipping `Dispose` on F#'s list enumerator, whose `Dispose` is empty. It was
      found before the region filter excluded that code.
  - **Zero false equivalents:** every mutant TCE called equivalent survived its tests. Every duplicate got the
    same verdict as the mutant it duplicates.
- **Decision rule (F#):** coverage ≥ 70% and junk ≤ 20%, so **IL stays as the fallback front end (U2)**. It isn't
  the primary one: on F# the source schemata of PoC 2 cover more (92% against 82%) with no wrong verdicts.
- **C# check:** **not met.** IL coverage is 13.7 points below Stryker.NET (83.3% against 97.0%), with 4 wrong
  verdicts against Stryker's 0. So IL should not be Instar's C# front end. Whether Instar does C# at all is a
  separate decision, left until after PoC 4. The options are:
  - a Roslyn source front end on the PoC 1 host, which PoC 2's results on F# favour
  - building on Stryker.NET's reports, adding the host, TCE and AI judging
  - F# only

### The wrong verdicts

| Cause | F# | C# |
|---|---|---|
| **One sequence point for a whole expression.** A multi-line ternary or LINQ chain has one point, so a mutant on line 26 or 9 is scored against line 24 or 7 | – | 2 |
| **Compiler-introduced code.** A range loop's bounds check or increment has no source operator | 3 | – |
| **Unrealistic.** `*`→`/` on units of measure (killed where `*=dropped`); `nameof`; list-pattern internals | 1 | 2 |

All four kinds are inherent to working from IL. The first run also had 1 (F#) and 3 (C#) wrong verdicts from
gaps in the benchmark, since fixed. They are findings in their own right, because a second tool is the real
check on the markers:

- **Removing `abs`/`Math.Abs` survives in both suites:** the tests use only positive coordinates. Neither PoC 2 nor
  Stryker generates that mutant.
- **`words.Count(w => w.Length > 3)` with `["a"; "abc"; "abcd"; "hello"]`:** two words fall on each side of the
  test, so the true negation `<= 3` survives. Stryker's `>`→`<` doesn't, which is why the baseline was clean.
- **`xs.First()` is marked `modulefn=survived` for Stryker's `First`→`FirstOrDefault`:** IL's `First`→`Last` is a
  different `modulefn` mutant, and the tests kill it. A marker couldn't tell two mutants of the same kind apart;
  `compare.fsx` now accepts a narrower `kind(text)` key.

### Other observations

- **F# `inline` functions:**
  - `clampTo`'s inlined copies keep their sequence points in `Helpers.fs` (statement-level `if`/`elif`). `square`'s
    `x * x` has none of its own, so its copies map to the calling line.
  - That makes 3 of 4 `Helpers.fs` sites, against 4 of 4 for PoC 2's source schemata.
- **Inline FSharp.Core functions** such as `List.sum` are inlined loops, not calls, so nothing in the call table
  matches them.
- **IL has no counterpart for some source mutants:** `Result` cases (`Ok`↔`Error` have different type arguments),
  `None`→`Some` (no value to build), statement removal, and constant-folded expressions such as `10 * 5`.

## Changes after code review (2026-12-07)

A high-effort review of `IlLab` led to ten fixes. The rerun (`20261207-182230`) gives the same scorecards, the same
TCE equivalents and duplicates, and still zero false equivalents, so the results above stand. TCE now compares 258
F# and 194 C# mutants (253 and 182 before). The candidate count drops from 723 to 710, because null checks now get
one mutant instead of two.

- **IL simplifier.**
  - A `ldc 0; add` pair is no longer dropped when either instruction is a join point another path reaches. That
    could have made `x + (if c then 5 else 0)` look equivalent under `add`→`sub`.
  - Additive identities now count only for integers. For floats, `-0.0 + 0.0` is `+0.0`, so `x + 0.0` isn't `x`.
- **TCE comparison.** Each method is compared through an unmutated base clone with a unique name. Before, methods
  were keyed by name, so overloads could overwrite each other's machine code. Clones also drop `Final` and the other
  virtual-only flags, which could stop a type from loading.
- **Null checks.** `ldnull; cgt.un` (`x != null`) now gets only the equality negation, not unsigned-relational
  mutants on references.
- **More junk recognised.** C# 11 method-group caches (`<>O` classes) are filtered like lambda caches.
- **Manifest text.**
  - A mutant's replacement is empty, and `compare.fsx` classifies empty-replacement mutants by name only; before,
    the source text could steer the classification.
  - The original text is cut only at a `//@` marker, not at any `//` (which may sit inside a string).
- **Robustness.**
  - A trailing slash on `--root` no longer filters every site out.
  - A failing JIT helper fails `tce`, and a failing `tce` fails `run.sh`.
  - Missing arguments print a usage message.

## Limits of this PoC

- **Comparison semantics:** a mutated comparison assumes signed integers unless the original used an unsigned or
  unordered opcode. For floats the alternatives can differ from source semantics only on NaN.
- **TCE scope:** arm64 only (the dispatch-cell pattern is arm64's). Generic methods, methods in generic types and
  constructors aren't compared.
- **Ranked-cell normalisation** rests on the observed IL-order allocation of dispatch cells, not on a documented
  guarantee; it's restricted to mutants that don't change a call.
- **Junk filtering is per compiler:** the rules were written against these F# and C# compilers and need checking
  against others.
