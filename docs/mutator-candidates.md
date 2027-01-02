# Mutator candidates

- **Date:** 2026-12-26
- **Status:** research, the input to v0.2's mutators (product plan [§6.1](product-plan.md#61-mutators) and
  [§9](product-plan.md#9-after-v01)). Nothing here is decided.
- **Question:** which mutators should Instar add after v0.1, in what order, and what would each cost?
- **Inputs:** the comparison with other tools in [mutators.md](mutators.md#how-this-compares-with-other-tools), a
  count of candidate sites in the four acceptance repositories and the benchmark
  ([spikes/mutator-candidates](../spikes/mutator-candidates/results.md)), and the sources below.

## Summary

Instar's sixteen mutators change operators, conditions, literals and values. What every other tool also has, and
Instar doesn't, is the coarse kind: removing a statement, or replacing a function's whole body with a value of its
type. The count says how much each would add:

| Candidate | Sites (Argu, FsToolkit, FSharpx, FSharpLint) | Against today's mutants | Suggested |
|---|---|---|---|
| [Statement removal](#statement-removal) | 118, 232, 393, 145 | 15%, 33%, 9%, 5% | v0.2, on by default, with an ignore list |
| [Exception handler removal](#exception-handler-removal) | 22, 32, 0, 9 | 0% to 5% | v0.2 |
| [Defaulting](#defaulting) | 23, 17, 2, 19 | under 3% | v0.2 |
| [Core math](#core-math) | 2, 1, 28, 0 | under 1% | v0.2 |
| [Record update fields](#record-update-fields) | 0, 0, 7, 15 | under 1% | v0.2 |
| [Body replacement](#body-replacement) | 234, 1,237, 2,131, 461 bodies | 16% to 176% | a spike with typed counts first; then opt-in |
| [Match arm removal](#match-arm-removal) | 79, 40, 302, 639 | 6% to 22% | a spike and an audit first |
| [Non-empty collections to empty](#non-empty-collections-to-empty) | 101, 24, 99, 100 | 2% to 13% | later |
| [`not` removal](#not-removal) | 42, 35, 15, 61 | under 6% | later, outside conditions only |
| [Range and loop bounds](#range-and-loop-bounds) | 6, 1, 59, 3 | under 2% | later |
| Unary minus, `incr`, `decr` | 1, 0, 0, 2 | 0% | no |

Every count is from the syntax tree, an upper bound (see [the counts](#the-counts)). The v0.2 group adds about 21% to
Argu, 10% to FSharpx.Collections and 7% to FSharpLint (FsToolkit's 40% is inflated by its state machines). Body
replacement is the most valuable addition and the one that needs a spike first: its volume depends on return types
that the syntax doesn't show.

Two things come before any of them: an **ignore list** for calls whose removal tests nothing (logging above all), and
**benchmark markers** for each new mutator, as for every mutator so far.

## What other tools do

From [mutators.md](mutators.md#what-other-tools-do-that-instar-doesnt-yet), with what the research adds:

- **Google's mutation testing** has five operators in every language, one of them statement block removal: "For each
  language, the service implements five mutation operators: AOR ..., LCR ..., ROR ..., UOI ..., and SBR (Statement
  block removal)". It makes at most one mutant a line. Its "arid node" rules, which suppress mutants in code whose
  change tests nothing, took the share of mutants developers found productive "from 15% to 89%", with later
  refinements; the logging rule "marks any function call arid if the function name starts with the prefix log or the
  object on which the function is invoked is called logger" ([Petrović et al.](#sources)).
- **Stryker.NET** removes blocks and statements. Block removal is in its Basic level, so in its default (Standard).
  Its `ignore-methods` setting skips mutations inside calls to the methods named (`"*Log"`, `"Console.Write*"`), not
  their declarations.
- **PIT** removes calls to `void` methods by default, and its Descartes engine does "extreme mutation": a `void`
  method's body emptied, any other's replaced by a value of its type (`true` and `false`, `0` and `1`, `""` and `"A"`,
  `null`, an empty array), skipping `hashCode`, simple getters and setters, deprecated methods and methods that return
  a constant. A method the tests cover whose body can be replaced with no test failing is "pseudo-tested". Across 21
  projects, 9% of the methods analyzed were (2,540 of 28,808; from 1% to 46% a project), and of 101 shown to
  developers, they judged 30 "worth spending time improving the test suite" ([Vera-Pérez et al.](#sources)).
- **cargo-mutants**' main kind of mutant replaces a function's body with values of its return type (`0`, `1`, `-1`,
  `true`, `false`, `""`, `"xyzzy"`, `None`, empty collections, `Default::default()`). It also deletes match arms when a
  wildcard arm is present, replaces match guards with `true` and `false`, and deletes fields from a struct literal
  that has a base (`..Default::default()`).

## The counts

From [spikes/mutator-candidates](../spikes/mutator-candidates/results.md), which walks the code the acceptance runs
mutate as the generator does (quotations, `[<Literal>]` values and resumable code skipped):

| Candidate sites | Argu | FsToolkit | FSharpx | FSharpLint | EdgeCases |
|---|---|---|---|---|---|
| *Mutants now (M6's reference session)* | *792* | *703* | *4,396* | *2,895* | |
| Statement removal, outside computation expressions | 118 | 232 | 393 | 145 | 7 |
|   of which assignments | 24 | 143 | 151 | 16 | 2 |
|   of which guards (`if c then failwith ...`) | 5 | 10 | 34 | 2 | 1 |
|   of which printing or logging | 1 | 0 | 0 | 7 | 0 |
| Statement removal, inside computation expressions | 39 | 39 | 15 | 5 | 2 |
| Body replacement: functions and members, not trivial | 234 | 1,237 | 2,131 | 461 | 111 |
|   of which annotated bool, number, string, option, collection or unit | 29 | 60 | 57 | 15 | 0 |
| Match arms removable (a catch-all arm follows) | 79 | 40 | 302 | 639 | 22 |
| Exception handlers (`with` cases) | 22 | 32 | 0 | 9 | 0 |
| Record update fields | 0 | 0 | 7 | 15 | 0 |
| Collection literals, not empty | 101 | 24 | 99 | 100 | 7 |
| `not x` | 42 | 35 | 15 | 61 | 0 |
| Defaulting (`defaultArg`, `Option.defaultValue`) | 23 | 17 | 2 | 19 | 2 |
| Ranges and loop bounds | 6 | 1 | 59 | 3 | 5 |
| Core math (`min`, `max`, `abs`, ...) | 2 | 1 | 28 | 0 | 3 |
| Unary minus, `incr`, `decr` | 1 | 0 | 0 | 2 | 0 |

Three limits on what they say:

- **Upper bounds.** The syntax can't check a type or a function's origin; the typed rules a mutator would use can only
  lower each count. FsToolkit's are the highest bounds: much of its code is state-machine builders, which the
  resumable rule only partly skips.
- **Libraries only.** All four repositories are libraries, with almost no logging (8 statements in all) and few
  record updates. Application code, an MVU `update` function or a service that logs, would have far more of both.
- **The benchmark has almost none.** EdgeCases has 7 statements and no exception handlers, so each new mutator needs
  marked lines added before it ships.

## The candidates

Each mutant would be rendered as today's are, wrapped in a switch the test run turns on: `(if instarOn n then
<mutant> else <original>)`, or, where an expression can't be wrapped, a guard.

### Statement removal

**What it changes.** A unit expression in a sequence becomes `()`: an assignment (`x <- v`, `a.[i] <- v`,
`o.P <- v`), a loop, an `if` without `else`, a call whose result is ignored, a guard's `failwith`. The typed tree
confirms the unit type. The product plan has it for v0.2.

**Why.** It's the change a test misses when it checks a function's result but not its effects: the array copied, the
cache written, the error raised for a bad argument (2 to 34 guards a repository).

**What it costs.** 5% to 15% more mutants on three repositories (FsToolkit's 33% is mostly state machines). F# has
fewer statements than C#, as most code is expressions. FSharpLint's module-level `do` holds about 38 of its statements
(`addInfixOperator ":=" 3 Associativity.Right`), each once per process, the dearest kind of mutant (M2 D2).

**Risks.** Logging, tracing, timing and caching calls are the classic equivalent and unproductive mutants: an ignore
list must ship with it, with logging-like names in its defaults (`log*`, a `logger` receiver, `printf` family,
`Console.Write*`, `Debug.*`, `Trace.*`), as Google's arid rules and Stryker.NET's `ignore-methods` do. Inside
computation expressions, `do! x` needs its own rendering (`if not (instarOn n) then do! x`), and resumable code stays
out, as for every mutator.

**Found in the count.** `ParsedInput.fold`, which the generator walks the tree with, didn't call the folder for one
`Sequential` whose first expression is a `for` loop, though it visited the loop with the `Sequential` on its path. The
mutator must find statements from the child's side, as the spike does, or walk the tree another way.

### Exception handler removal

**What it changes.** A `try ... with` case gets a guard that skips it while the mutant is on: `| :? IOException as e
when not (instarOn n) -> ...` (combined with an existing `when`). The exception then reaches the caller.

**Why.** It tests that the error path is tested: that some test makes the exception happen and checks what the
handler does. No other tool has it as such (Stryker.NET's statement removal takes out `throw` statements in C#), and
the guard makes it cheap in F#.

**What it costs.** 0 to 32 sites a repository. A `finally` block (5 in FsToolkit) can go with statement removal.

### Defaulting

**What it changes.** `defaultArg o d`, `Option.defaultValue d o`, `Option.defaultWith f o` and their `ValueOption` and
`Result` forms become the default alone, as if the option were always `None`; `Option.orElse` likewise.

**Why.** It tests the `Some` path: a test that only ever passes `None` survives it. It's F#'s form of Stryker's
null-coalescing mutator (`a ?? b` to `b`).

**What it costs.** 2 to 23 sites a repository. Confirmed as FSharp.Core's by the typed tree, as Option is today.

### Core math

**What it changes.** FSharp.Core's `min` and `max` swapped, `ceil` and `floor` swapped, `abs x` to `x`, `round` to
`truncate`; `Math`'s methods likewise. A table, as ModuleFunction's is, confirmed by the typed tree.

**Why.** Stryker.NET's Math mutator does the same for C#. `min` and `max` unqualified are untouched today:
ModuleFunction swaps `List.min` and `List.max`, not the operators.

**What it costs.** Under 30 sites a repository, almost all in FSharpx.Collections.

### Record update fields

**What it changes.** One field of a copy-and-update expression is dropped: `{ r with F = v }` to `r`'s own `F`,
rendered as `{ r with F = (if instarOn n then r.F else v) }` when `r` is a name.

**Why.** It tests that each field an update sets matters, as cargo-mutants' struct field deletion does. MVU `update`
functions are made of these, and today only the literals inside them are mutated (`Loading = true`), not a field set
from a value (`Items = items`).

**What it costs.** 0 to 15 sites in these libraries; many more in application code.

### Body replacement

**What it changes.** A function's or member's whole body becomes a value of its return type: `true` and `false`; `0`
and `1`; `""` and a non-empty string; `None`; an empty list, array or sequence; `()` for unit. Types with no natural
value (records, unions, classes) are skipped rather than given `null`, which would only make the tests crash. Trivial
bodies, `ToString`, `Equals`, `GetHashCode` and property getters are skipped, as Descartes skips them.

**Why.** It finds pseudo-tested functions: called by the tests, but with no test that checks what they return. Every
finer mutant in such a function survives too, so one body mutant says what dozens would. That makes it a candidate
for cost control as well, a first pass whose survivors' finer mutants needn't run. Whether that holds on F# code is
a question for the spike.

**What it costs.** 234 to 2,131 bodies (16% to 176% of today's mutants), and one or two mutants each. The syntax can't
say how many have a natural value: only 29 to 60 a repository are annotated with such a type, and most return types
aren't annotated at all. It overlaps with Empty, Boolean, Option and Result, which already change a function's result
where it's a literal or a name.

**Next.** A spike with the typed tree: bodies by return type on the four repositories, the mutants each would give,
and, from a run, how many survive and whether their functions' finer mutants survive too. Then a choice between on by
default, a mutation level, or a separate first-pass mode.

### Match arm removal

**What it changes.** An arm of a `match` whose last arm is a catch-all gets a guard that skips it, `| Some x when not
(instarOn n) -> ...`, so the value falls to the later arms, as cargo-mutants deletes an arm.

**Why.** It tests that a case handled apart is tested apart.

**What it costs.** 40 to 639 arms (6% to 22%; FSharpLint's rule code is made of matches). Arms of a match without a
catch-all (201 to 1,357) are left out, as skipping one would warn FS0025 and fail with `MatchFailureException`.

**Risks.** An arm that returns what the catch-all would (`| None -> [] | _ -> []`) makes an equivalent mutant. An audit
of a sample, as M6 did for its mutators, says how many.

### Non-empty collections to empty

**What it changes.** `[a; b]`, `[| ... |]`, a list or array comprehension and `seq { }` become empty, as Stryker's
collection initializer and collection expression mutators do. Empty already does this for names returned from a
branch.

**What it costs.** 24 to 101 a repository, many of them test data and constant tables. Later.

### `not` removal

**What it changes.** `not x` becomes `x`, as Stryker's NotRemoval does. In a condition it would add nothing if
Conditional negated every condition, so only `not` in values counts here (`let b = not x`, `List.filter (not << p)`).

**A gap in Conditional, to fix first.** It doesn't negate every condition: it skips those that start with `not`, as if
another mutator covered them (`isComparisonOrLogic` in `SyntaxContext.fs`). So `if not found then` and
`if not (isValid x) then` get no mutant (found 2027-01-02, in M5 T7). The fix, after v0.1.0, is to skip one only when
what's inside the `not` is a comparison or logic. It adds mutants, so the benchmark's markers and the four acceptance
repositories' expected verdicts must be redone with it.

**What it costs.** 15 to 61 a repository before the conditions are taken out. Later.

### Range and loop bounds

**What it changes.** `a .. b` and `for i = a to b` lose one at either end (`a + 1`, `b - 1`), for integers. Numeric
changes a literal bound (`0 .. 10`) but not `0 .. n`, the usual off-by-one site. No other tool has it as such.

**What it costs.** Under 60 a repository, 59 of them in FSharpx.Collections. Later.

### Not counted, not recommended now

- **Logical connector replacement** as Google's (`a && b` to `a`, `b`, `true`, `false`) would multiply Logical's
  mutants by four; Instar's swap tests the same connector.
- **Union case swaps** (`Red` to `Green` for cases without fields) are type-safe but make many equivalents.
- **Argument swaps** of the same type (`f a b` to `f b a`) are in no tool's defaults.

## What has to come first

- **The ignore list.** A setting naming functions and methods whose calls aren't removed (and, for body
  replacement, whose bodies aren't replaced), with logging-like defaults. Statement removal on application code is
  unusable without it.
- **Benchmark markers.** EdgeCases has 7 statements, no exception handlers and no record updates: each new mutator
  gets marked lines first, with expected verdicts, as M6 did.
- **An application-shaped sample.** The acceptance repositories are libraries. A small application with logging,
  MVU updates and error handling, in the benchmark or as a fifth repository, would show statement removal's and
  record updates' real volume and equivalents.
- **Typed counts** for body replacement and match arm removal, before either is sized.

## Suggested order

0. Conditional's gap with [`not`](#not-removal): a fix, not a new mutator.
1. Statement removal with the ignore list, and exception handler removal: one milestone, as both test effects and
   errors and share the ignore list.
2. Defaulting, core math and record update fields: small tables and one rendering each.
3. A body replacement spike with the typed tree and one run, then its mutator in the form the spike supports.
4. Match arm removal, after an audit of its survivors.
5. The rest when a user asks.

## Sources

- Petrović, Ivanković, Fraser and Just, "Practical Mutation Testing at Scale: A view from Google", IEEE TSE, 2021:
  [arXiv 2102.11378](https://ar5iv.labs.arxiv.org/html/2102.11378). Section 2.2 for the operators, 3 for arid nodes,
  1 for the share of productive mutants. Also Petrović and Ivanković,
  [State of Mutation Testing at Google](https://research.google/pubs/state-of-mutation-testing-at-google/), ICSE SEIP
  2018.
- Vera-Pérez, Danglot, Monperrus and Baudry, "A comprehensive study of pseudo-tested methods", Empirical Software
  Engineering 24, 2019: [arXiv 1807.05030](https://ar5iv.arxiv.org/html/1807.05030). Table 3 for the share of
  pseudo-tested methods, the introduction for the developer study. Descartes:
  [STAMP-project/pitest-descartes](https://github.com/STAMP-project/pitest-descartes).
- Stryker.NET: [configuration](https://stryker-mutator.io/docs/stryker-net/configuration/) (`mutation-level`,
  `ignore-methods`), [ignore mutations](https://stryker-mutator.io/docs/stryker-net/ignore-mutations) and
  [mutations](https://stryker-mutator.io/docs/stryker-net/mutations/).
- cargo-mutants: [mutation patterns](https://github.com/sourcefrog/cargo-mutants/blob/main/book/src/mutants.md).
- PIT: [mutators](https://pitest.org/quickstart/mutators/).

All read on 2026-12-26.
