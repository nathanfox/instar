# M6: Mutators

- **Date:** 2026-12-18
- **Status:** decisions D1–D6 settled 2026-12-19 (every recommendation accepted, with the exit criteria and the review
  levels); T1 done 2026-12-19; T2 done 2026-12-19; T3 done 2026-12-19; the volume VM session done 2026-12-19 (D2 kept by the owner on 2026-12-20; FsToolkit's estimate moved to the reference session); T4, T5, T6 and T7 done 2026-12-20
- **Parent:** [product plan §5](../product-plan.md#5-milestones), milestone M6 (size M), and
  [§6.1](../product-plan.md#61-mutators)
- **Goal:** Instar mutates what the benchmark says it misses. New mutators cover the benchmark's 13 sites that get no
  mutant today, each with expected-verdict markers before it ships. The four acceptance repositories' existing verdicts
  stay as they are, and the mutants the new mutators add get verdicts, an audit and a place in the references, so M4
  ranks the survivors of the final mutator set.
- **Inputs:** product plan §6.1, [M1 decision D1](m1-fsharp-engine.md#d1-new-mutators-in-m1-or-after) (which split the
  mutators out of M1), M2's [To M3 and later list](m2-cost-control.md#to-m3-and-later) (the references, the VM, the
  open warnings question), the benchmark's scorecard, and Stryker.NET 5.2.0's mutators (a local clone, for names and
  what a C# user already knows).

## The 13 missed sites

From the scorecard of `scripts/benchmark.sh` on 2026-12-18 (EdgeCases: 149 of 162 sites, every verdict right). Each
needs a mutator Instar doesn't have, in the six groups of product plan §6.1:

| Group (§6.1) | Site | Code | Marker |
|---|---|---|---|
| 1. Numeric literals | `Expressions.fs:49` | `\| None -> return -1` | `*=killed` |
| | `Patterns.fs:59` | `\| _ -> 0` | `*=killed` |
| 2. `string` results and empty collections | `Loops.fs:37` | `result <- result + string chars.[i]` | `arith=dropped\|killed; *=killed` |
| | `Patterns.fs:39` | `\| _ -> string n` | `*=killed` |
| | `Properties.fs:15` | `\| [] -> acc` | `*=killed` |
| 3. List operators | `Properties.fs:8` | `smaller @ [ x ] @ larger` | `*=killed` |
| | `Properties.fs:16` | `\| h :: t -> go (h :: acc) t` | `*=killed` |
| 4. Format strings | `Patterns.fs:50` | `\| [ x ] -> sprintf "one: %d" x` | `string=dropped\|killed; *=killed` |
| | `Patterns.fs:52` | `\| [ x; y ] -> sprintf "two: %d,%d" x y` | `string=dropped\|killed; *=killed` |
| 5. Operators as values | `Operators.fs:20` | `List.fold (+) Money.Zero xs` | `arith=dropped\|killed; *=killed` (T6: `arith=dropped\|none; *=none\|killed`) |
| 6. Method calls | `Objects.fs:59` | `String.Equals(..., StringComparison.OrdinalIgnoreCase)` | `*=killed` |
| | `Objects.fs:63` | `this.Value.ToUpperInvariant().GetHashCode()` | `modulefn=equiv-given; *=killed` |
| | `EdgeCases.Sig/Text.fs:6` | `s.Split(' ', StringSplitOptions.RemoveEmptyEntries)` | `*=killed` |

## What they would add elsewhere

A rough count of candidate places in the code the acceptance repositories mutate (lexical, on 2026-12-18: comments and
strings removed, nothing typed). It's an upper bound for each group, as the scope rules (D2) and the typed tree remove
many. Beside it, the mutants each repository has today:

| | Mutants now | Numeric literals | `string x` | `@` | `::` | Operators as values | String methods and enum arguments | `sprintf` family | Interpolated strings |
|---|---|---|---|---|---|---|---|---|---|
| Argu | 569 | 137 | 62 | 0 | 13 | 1 | 8 | 32 | 6 |
| FsToolkit | 609 | 30 | 0 | 33 | 17 | 0 | 0 | 35 | 8 |
| FSharpx.Collections | 3,623 | 1,452 | 5 | 5 | 352 | 6 | 0 | 9 | 0 |
| FSharpLint | 2,206 | 466 | 48 | 42 | 243 | 7 | 80 | 12 | 72 |
| EdgeCases (benchmark) | 231 | 88 | 11 | 3 | 5 | 2 | 5 | 4 | 2 |

Numeric literals are the one group that could change a run's cost. FSharpx's 1,452 are mostly `0` (612) and `1`
(637): counters, `n - 1`, `i < 0`, where Arithmetic and Comparison already put a mutant. D2 is about that.

## Exit criteria

From the product plan's M6 row ("each new mutator has benchmark markers and scores them correctly; the benchmark's 13
missed sites are covered; acceptance verdicts change only where a new mutator adds mutants"), made checkable:

1. **The benchmark, complete.** `scripts/benchmark.sh`: EdgeCases gets a mutant at all 162 sites that should get one
   (149 today) and EdgeCasesPaket at its 3, with no false kills or survivors and every marker rule met; no mutant
   where a `none` marker says there must be none.
2. **Each new mutator marked.** Each has markers for its kind at 3 or more sites, at least one of them a place it must
   leave alone (a pattern, an attribute, a `[<Literal>]`, a `none`), and every mutant it adds to the benchmark is on a
   marked line, judged by a marker written for it.
3. **Acceptance verdicts move only by addition.** On the long-run VM, `--full` on all four repositories: every mutant
   of the references (trial verdicts, `changes.tsv`, `additions.tsv`, `variable.tsv`) in the same class; every mutant
   beyond them from a new mutator, with a final verdict; each run within D12's 3 hours.
4. **The new survivors audited.** 10 random survivors of the new mutators per repository (fewer if there are fewer),
   each proved a real gap through the public API or argued equivalent, with no tool errors; each mutator's share of
   equivalent survivors recorded (D3 uses it). The new mutants are then recorded in each repository's `additions.tsv`.
5. **The cost recorded.** For each repository: the mutants added per mutator, the run time before and after, and
   `instar estimate` against the run, still within ±30% (M2's criterion 4).
6. **Nothing lost elsewhere.** The benchmark still meets M1's criteria 2 and 5 (both SDKs in CI; the tree left alone);
   `tools/poc-parity` still matches PoC 2 with the new mutators off.

## Decisions

**Settled by the owner on 2026-12-19: every decision takes the recommended option,** along with the exit criteria and
the review levels under [Tasks](#tasks). The options considered are kept below as the record.

### D1. The new mutators and their names

`instar.json`'s `mutators` object switches mutators by name, and the name is the report's `mutatorName`. The existing
eleven are PoC 2's: Arithmetic, Bitwise, Boolean, Comparison, Conditional, Equality, Logical, ModuleFunction, Option,
Result and String.

| Option | For | Against |
|---|---|---|
| **A. Five new names, and operators used as values under the existing operator mutators** (recommended): **Numeric** (a numeric literal, D2), **Empty** (`string x` to `""`; a list, array or sequence returned from a branch or match arm to empty, as `acc` to `[]`), **List** (`a @ b` to `a` and to `b`; `h :: t` to `t`), **Format** (a format string's literal text removed with its placeholders kept in order, `"one: %d"` to `"%d"`; interpolated strings likewise), **StringMethod** (Stryker.NET's string method swaps, as `ToUpper` and `ToLower`, `TrimStart` and `TrimEnd`, `StartsWith` and `EndsWith`; case and trim calls removed, as `s.ToUpperInvariant()` to `s`; and a short table of enum arguments: `StringComparison`'s ignore-case values and their case-sensitive ones, `StringSplitOptions.RemoveEmptyEntries` and `None`). `(+)` passed as a value is mutated by Arithmetic with its table, `(<)` by Comparison, and so on | One switch per kind of change; switching off Arithmetic switches off `(+)` too, as a user would expect; StringMethod is the name a C# user knows from Stryker.NET | Enum arguments sit under StringMethod, though they're arguments, not methods |
| B. A name per §6.1 group, `OperatorValue` among them | Mirrors the plan | Arithmetic off would leave `(+)` mutated |
| C. Finer names (EnumArgument apart from StringMethod, StringConversion apart from EmptyCollection) | More control | More switches for little gain; the benchmark has one or two sites each |

### D2. Numeric literals: where and how

The plan has `0` to `1` and `n` to `n + 1`, with units of measure kept. The question is where.

| Option | For | Against |
|---|---|---|
| **A. Literals in value positions only:** a binding's value, a branch or match arm's result, a function or method argument, a record or union field, a collection element. Not an operand of an operator that Arithmetic, Comparison or Bitwise already mutates (`n - 1`, `i < 0`), and never where a literal must stay a constant (patterns, attributes, `[<Literal>]` values and what uses them, enum case values, type arguments, measure annotations). One mutant per literal: `0` to `1`, any other `n` to `n + 1` (`1.5` to `2.5`, `1<m>` to `2<m>`), the literal's type kept (recommended) | Covers the benchmark's two sites; skips the counters and offsets where an operator mutant already tests the same thing; one mutant a literal keeps the count down | Misses a literal whose operator mutant survives for another reason |
| B. Every literal that can change | Most thorough | FSharpx's 1,452 candidates are mostly `0` and `1` beside an operator that's already mutated: a large rise in run time for mutants that mostly repeat what Arithmetic tests |
| C. Two mutants a literal (`n` to `0` and to `n + 1`) | Catches more | Doubles the volume; `0` to `0` isn't a mutant, so the rule needs exceptions |

T1 counts what A gives on the four repositories with the typed tree before T2 builds it.

### D3. On by default, or opt-in

Stryker.NET puts its mutators in levels (Basic, Standard, Advanced, Complete), with string methods at Advanced, off by
default. Instar has no levels: every mutator is on unless `instar.json` switches it off.

| Option | For | Against |
|---|---|---|
| **A. Every new mutator on by default, with its off switch, unless the audit (criterion 4) finds more than half of its sampled survivors equivalent: such a mutator ships off, named in the README** (recommended) | What the benchmark measures is what users get; the default changed-code runs keep the extra cost small; a mutator that mostly produces equivalent mutants doesn't waste users' time | The defaults depend on 10 survivors a repository, a small sample |
| B. New mutators opt-in, as a level | Existing users' runs don't change | Few users ever change defaults, so the benchmark's gains wouldn't reach them; a levels setting to design |
| C. All on, whatever the audit says | Simplest | An equivalent-heavy mutator costs every user's time and trust |

### D4. How the references move

The references are complete runs (M2 T11, Debug, SDK 10.0.405). New mutators add mutants to them, and these need
verdicts, an audit and a place in `additions.tsv`. Each session is approved by the owner with its hours and cost.

| Option | For | Against |
|---|---|---|
| **A. Two VM sessions. After T3 (Numeric and Empty, the largest groups): `^only` on all four (the mutant counts and estimates, no runs; about 1 hour, about $0.75), to check D2's volume before the rest. After T7: `--full` with `^first` on all four (about 4 hours, about $3), checked against criterion 3, then the audit and the new additions** (recommended) | Volume problems show early and cheaply; the references move once, with the final mutator set; the run also gives M2's closing fixes their first VM run | A problem in a late mutator shows only at the end |
| B. A session per mutator | Each mutator's effect alone | Six long sessions; the references move six times |
| C. Argu and FsToolkit only, the large two sampled | Cheaper | FSharpx's and FSharpLint's references fall behind the mutator set M4 ranks |

`acceptance/run.fsx` gets an option naming the new mutators: their mutants beyond the reference are listed apart, not
failed, and `--record` adds them to `additions.tsv` after the audit.

### D5. Warnings from new mutants

A mutant can make the compiler warn (an unused value, an incomplete match). Where a project treats warnings as errors,
the instrumented build rolls that mutant back as a CompileError, out of the score, with the cause in `statusReason`
(M2 T7). M2 left open building with warnings not treated as errors. The references have no CompileError today
(FSharpLint's 2,206 and FSharpx's 3,623 mutants all have verdicts).

| Option | For | Against |
|---|---|---|
| **A. Keep the projects' own warning settings; count each new mutator's rollbacks in the reference session; revisit if a mutator loses more than 10% of its mutants to warnings** (recommended) | The build that's tested is the one the user has; decided on data | A mutator could lose some mutants to warnings |
| B. Build instrumented with warnings not treated as errors | More mutants tested | Ignores the user's setting in the build that's tested; moves the references for every mutator, not only the new ones |

### D6. The benchmark's markers

The benchmark has a marker on most lines. Its `*=` rules were written for the eleven mutators, and the new ones will add
mutants on lines whose rule never thought of them: about 88 numeric literals alone.

| Option | For | Against |
|---|---|---|
| **A. Every line where a new mutator adds a mutant gets a marker for that kind, checked by hand against the code and its tests (as PoC 3 and the C# benchmark's markers were); new `none` sites for the places each mutator must leave alone; `tools/compare/compare.fsx` learns the new kinds** (recommended) | Every new verdict judged by a rule written for it; a wrong marker is found, not counted as Instar's error | Hand work proportional to the new mutants: perhaps 100 to 150 lines |
| B. Markers only at the 13 missed sites; the existing `*=` rules judge the rest | Little work | Rules written before the mutator existed judge it: wrong expectations show up as false kills or survivors, and would need the same review anyway |

## Tasks

Each task gets a `/code-review` of its diff before it's committed, and `scripts/benchmark.sh` locally on macOS at its
end; M6 ends with a review of the whole milestone. Every VM session needs the owner's go-ahead first, with its hours
and cost.

Review levels (settled 2026-12-19): **medium** for most tasks and the closing review; **high for T6** (operators as
values), where generated code can change behaviour with no mutant active: PoC 2 found that an operator spliced under
`open Checked` drops overflow checking, and an inline operator resolved differently changes what the code does.

| # | Task | Needs | Done when |
|---|---|---|---|
| T1 | **Spikes and counts:** operators as values in inline and generic code; a switched format literal (checked in fsi on 2026-12-18: `sprintf (if on 1 then "%d" else "one: %d") x` type-checks, as does a switched `(+)` at a concrete type); empty results by type; string methods with overloads; D2's count with the typed tree on the four repositories | D1, D2 | Each question answered in a spike under `spikes/`; the count recorded here, with D2 revisited if it's far from the estimate |
| T2 | **Numeric** (D2) | T1 | Unit tests for each rule, each place left alone included; markers (D6); the two sites covered; the benchmark with no wrong verdicts |
| T3 | **Empty** | T1 | As T2, three sites |
| — | **VM session: volume** (D4 A) | T3 | Mutant counts and estimates on all four recorded here; D2 kept or narrowed |
| T4 | **List** | T1 | As T2, two sites |
| T5 | **Format** | T1 | As T2, two sites; interpolated strings included |
| T6 | **Operators as values** | T1 | As T2, one site; behaviour with no mutant active unchanged, tested under `open Checked` and in inline functions |
| T7 | **StringMethod** | T1 | As T2, three sites; Stryker.NET's swaps where F# has the methods |
| T8 | **The references** (D4, D5): `run.fsx`'s option for new mutators, the VM session, the audits, the additions | T2–T7 | Exit criteria 3, 4 and 5 |
| T9 | **Close M6:** whole-milestone review; this document's results and what M4 inherits; README (the mutators, their switches); product plan §5 and §6.1 | T1–T8 | Exit criteria 1–6 checked and recorded |

## What M6 inherits from M2

| M2's item ([To M3 and later](m2-cost-control.md#to-m3-and-later)) | Where it goes |
|---|---|
| The references (Debug, SDK 10.0.405, FsToolkit's `changes.tsv`, FSharpx's `variable.tsv`, two mutants near their time limits) | Criterion 3 compares against all of them; the class rule absorbs the two near the limits |
| The closing review's fixes, not yet run on the VM, and their effect on run times and criterion 4's margins | D4's sessions; criterion 5 records it |
| Building with warnings not treated as errors | D5 |
| About one FSharpx estimate in 17 missing ±30% | Criterion 5 records the estimates; a miss is explained, as in M2 |
| 2 of FSharpLint's kill checks failing with no mutant active (#762, #1193), not explained | Looked at if they recur in the reference session |
| M5's items, before going public | Not M6's |

## Not in M6

- Statement removal (v0.2, product plan §6.1) and changes to the eleven existing mutators' tables.
- Mutation levels (D3 chose every new mutator on by default, with its off switch).
- AI-proposed mutants (v0.2) and AI ranking (M4, which follows).
- Regex mutators (Stryker.NET has them for C#; F# code with regexes is rare in the references).

## Risks

| Risk | Mitigation |
|---|---|
| Numeric literals multiply run time (FSharpx: up to 1,452 candidates against 3,623 mutants) | D2's scope; T1's typed count; the volume session (D4) before the rest |
| A new mutator mostly makes equivalent mutants | The audit (criterion 4); D3 ships such a mutator off |
| Generated code changes behaviour with no mutant active (operators under `open Checked`, inline resolution) | T6's high review and its tests; the benchmark's baseline and the acceptance runs, where any such change fails tests with no mutant active |
| New mutants roll back on warnings | D5: counted, revisited past 10% |
| Benchmark markers wrong for the new kinds | D6: each new line checked by hand, as before |
| FCS's typed tree treats format strings and operators as values specially | T1's spikes; rollback catches what doesn't compile |
| The references move for a reason other than a new mutator (an SDK update, as in M2) | Criterion 3 compares the existing mutants first; any other change is explained before it counts |

## Facts checked on 2026-12-18

- **The benchmark:** `scripts/benchmark.sh` at e9897d5: EdgeCases 149 of 162 sites, 231 mutants, 215 correct, 10
  equivalent, no wrong verdicts; the 13 missed sites and their markers as listed above.
- **Instar's mutators:** the eleven in `src/Instar.FSharp.Generator/Mutators.fs`, switched by name in `instar.json`'s
  `mutators`.
- **Stryker.NET 5.2.0's C# mutators** (the local clone): string method swaps (`StringMethodMutator.cs`: EndsWith and
  StartsWith, TrimStart and TrimEnd, ToUpper and ToLower, their Invariant forms, PadLeft and PadRight, IndexOf and
  LastIndexOf) and string methods to constants (`Trim`, `Substring` to `""`), both at level Advanced; no numeric
  literal mutator. Its levels: Basic, Standard, Advanced, Complete, with Standard the default
  (`MutationLevelInput.cs`), so its Advanced mutators run only when asked for.
- **F# checks in fsi** (SDK 10.0.405): a format string literal switched by a condition in the format position
  type-checks and prints the chosen text; so do the whole call duplicated, an interpolated string switched, and
  `if c then (-) else (+)` passed to `List.fold` at `int`.
- **The references** (M2 T11 and D14): no CompileError among FSharpLint's 2,206 or FSharpx's 3,623 mutants.
- **The counts above** are lexical, from the local clones of the four repositories at their pins and the benchmark.

## Progress

| Task | Status | Notes |
|---|---|---|
| Decisions | Settled 2026-12-19 | Proposed 2026-12-18; the owner accepted every recommendation, the exit criteria and the review levels |
| T1 | Done 2026-12-19 | **Spikes** in [`spikes/new-mutators`](../../spikes/new-mutators/results.md): a count from the syntax tree of the four repositories and the benchmark, a typed probe, and 40 shapes instrumented by hand. **The count** (D2's rule; the syntax tree decides it, so it wasn't run on the typed tree, which can only lower it): literals in value positions number 394 on FSharpx.Collections (of 1,452 lexical candidates; 993 are operands of operators already mutated), 249 on FSharpLint, 55 on Argu, 14 on FsToolkit and 25 on the benchmark: about 11% more mutants, 2% on FsToolkit. **D2 holds.** But 143 of FSharpLint's run once per process, each a mutant in a fresh process: 97 rule identifiers (`let TupleCommaSpacing = identifier 1`) and 39 operator precedences in `HintParser.fs`'s module-level `do`, code M2 already found expensive. The volume session after T3 measures their cost. Empty's count needs types (469 of FSharpx's match arms end in a bare name, an upper bound); the other groups are small (`::` 158 on FSharpx, interpolated strings 60 and string method names 74 on FSharpLint, operators as values 0 to 8). For T4, chained `::` needs the renderer to render sites inside a replacement, which it doesn't yet. **The typed tree** records an operator used as a value as a call at the operator's own range, with its operand types and its resolution (`Money.op_Addition`, `Operators.Checked.op_Addition`), so T6 reuses the operator splice and filters (*corrected in T6:* at the operator's range only when it isn't applied; applied, as `(<) 0`, the call sits at the application); string methods by their declaring type; and each result's type for Empty. **Review** (medium): 4 findings, all fixed: operands of operators no mutator changes weren't counted, computation expressions at module level counted as once per process and module-level `do` didn't, `fprintfn` and the like weren't counted, and the results said the renderer already nests sites inside a replacement. **The shapes:** all 40 compile in Debug with warnings as errors and behave with no mutant and with each mutant active, from another assembly too: switched format literals stay formats (interpolated and typed ones too), `@` works as a generated operator with its precedence, operators as values keep overflow checking under `open Checked`, and switched enum arguments still pick their overload. **Found:** a literal in a module-level value is computed once, when the module initialises, so T2 must mark such literals once per process, as M2 D2 does for other mutators, or their mutants would survive falsely. *Corrected in T2:* nothing needs marking. `MutantControl` records at run time a site reached from a static initialiser, and the host runs its mutants in a fresh process, as for every mutator (a string literal in a module-level value is the same case); the spike's own checks switched mutants within one process, which is what failed. **Benchmark** (`scripts/benchmark.sh` on macOS; no product code changed): unchanged, EdgeCases 91.59%, Paket 3 of 3. |
| T2 | Done 2026-12-19 | **Numeric** (D2) in [`Sites.fs`](../../src/Instar.FSharp.Generator/Sites.fs): a numeric literal where a value goes is increased by one, `0` to `1`, `-1` to `0`, `1.5` to `2.5`, `1.0<m>` to `2.0<m>`, as a literal of its type (`1L`, `2uy`, `0x1F` to `32`, `2.0e3` to `2001.0`); none where it can't grow in its type (`255uy`, `Int32.MaxValue`, `1e300`) or isn't a primitive (`1I`). It's confirmed by the typed tree's constant, as String is, and wrapped in a switch. An operand of an operator that Arithmetic, Comparison or Bitwise changes is left to it (`n - 1`, `i < 0`), unless that mutator is off or the operator gets no site (`2.0 * d` where `d` has a unit, as `*` to `/` would change it); Equality's operands aren't, as `n = 0` to `n <> 0` tests another thing than `n = 1`. Patterns, attributes, enum values, `[<Literal>]` values, quotations and resumable code are never mutated, as for every mutator. `Mutators.classic` names PoC 2's eleven: `tools/poc-parity` uses them, and still matches PoC 2 site for site and file for file on the benchmark's two suites; the tests that check other mutators' exact sites use them too, and Numeric's own turn every mutator on. **Tests:** each value position, each literal type, the literals left alone, operands with Arithmetic on and off, rendering; every literal type compiles in the instrumented code with no rollback. **The benchmark** (D6): Numeric adds 34 mutants on 31 lines, each now with a `numlit` marker written for it, and `numlit=none` on four places it must leave alone (a `[<Literal>]`, two enum values, a quotation), all left alone. 30 are detected; 2 survive, both real gaps, checked against the code and tests (`lazy [\| for i in 0..10 -> i * i \|]` to `0..11`, where `squareOf 11` would answer instead of failing; a module-level counter's start, which the tests reset before reading); 1 is equivalent (`Task.Delay 1` to `2`); 1 has no coverage (`oldApi`, never called). Its two missed sites are covered. EdgeCases now has 183 marked lines, 174 sites, 163 with a mutant, 265 mutants, 248 correct, 11 equivalent and no wrong verdict (`scripts/benchmark.sh`, its expected counts and the in-process benchmark test updated), and a score of 91.12% (91.59% before, as Numeric adds two survivors); the Paket suite is unchanged (its one literal is an operand of `*`). **Review** (medium): 1 finding, fixed: an operand was left to its operator whenever that operator's mutator was on, even when the operator got no site (refused by its operand types, its resolution or a missing typed call), so the literal got no mutant at all; `infix`'s decision is now a function both use, which gave the benchmark's `2.0 * (w + h)` on centimetres its mutant. |
| T3 | Done 2026-12-19 | **Empty** in [`Sites.fs`](../../src/Instar.FSharp.Generator/Sites.fs): `string x` becomes `""` where the typed tree shows a call of FSharp.Core's `string` (a user's own `string` is refused). A name returned from a match arm (a `try ... with` handler's too) or from an `if` branch that has an `else`, directly, in parentheses, or last in a sequence or a `let` body there, becomes the empty value of the type the typed tree gives it: `[]` for a list, `[\|\|]` for a one-dimensional array, `Seq.empty` for a sequence, `""` for a string. Local values count, and so do module-level values and a class's `let` values and constructor parameters: the typed tree shows the first as a call of its getter and the others as a field read from `this`, so a fact for values alone missed them. `TypedIndex` records both new facts, a name's type and a call of `string`. Left alone: names of other types (options, `ResizeArray`, `Set`, `Map`, two-dimensional arrays, generic values, functions), names in other positions (a function's body, an `if` without `else`, an argument), `string` passed as a value (`n \|> string`, `string <\| x`), calls' results, literals and quotations. **Tests:** each rule and each place left alone, Empty switched off, the rendering, and Empty's mutants in the sample that every mutator compiles in. **The benchmark** (D6): Empty adds 3 mutants, at exactly the 3 missed sites (`Loops.fs:37` and `Patterns.fs:39` `string`, `Properties.fs:15` `acc`), each with an `empty=killed` marker checked against the tests that kill it (`reverseString "abc"`, `fizz 7`, the FsCheck property `reverse matches List.rev`); all 3 are killed. `empty=none` marks two places it must leave alone, both left alone: `string <\| n * 3` (`string` as a value) and `clamp`'s `then lo` (an `int`). EdgeCases now has 183 marked lines, 174 sites, 166 with a mutant (8 missed, for T4 to T7), 268 mutants, 251 correct, 11 equivalent and no wrong verdict, and a score of 91.22% (91.12% before); the Paket suite is unchanged (`scripts/benchmark.sh`, its expected counts and the in-process benchmark test updated). Empty's count on the four repositories, for which T1 had only an untyped upper bound, is the volume session's. `tools/poc-parity` still matches PoC 2 site for site and file for file on both suites, and the full `dotnet test` passed (557 tests). **Review** (medium): 1 finding, fixed: `tools/compare/compare.fsx` classified a mutant by its text before its mutator's name, so a `Seq.empty` replacement, a dotted name, would have been scored as `modulefn`; Instar's Empty now goes by its name. The benchmark has no sequence site, and its report re-scored with the fix gave the same scorecard. |
| Volume session | Done 2026-12-19 | **The session** (D4 A, `^only` on all four, at 31d3a63): about 35 minutes of VM, about $0.45, the resource group deleted. **Mutants** Numeric and Empty add: Argu 569 to 667 (76 Numeric, 22 Empty), FsToolkit 609 to 629 (20, 0), FSharpx.Collections 3,623 to 4,221 (567, 31), FSharpLint 2,206 to 2,526 (274, 46), so 17%, 3%, 16% and 15% more. Numeric is above T1's count (55, 14, 394, 249), as T2's rule also mutates Equality's operands and those of operators that get no site. **Estimates** of a full run: Argu 2.1 minutes, FSharpx 82 minutes (55 to 108; M2's reference run took 63), FSharpLint 135 minutes (109 to 162; M2's took 88), all within D12's 3 hours. FSharpLint's rise is mostly literals run once per process: 97 Numeric mutants in `Rules/Identifiers.fs` and 44 in `Framework/HintParser.fs`; each of its test projects now runs 441 to 447 mutants in fresh processes. **Three generator bugs found, fixed after the session.** (1) FsToolkit got no estimate: its instrumented tests failed with no mutant active, with `InvalidProgramException` in `Async.FSharpCore11.fs`. The cause is a bug in F#'s compiler (SDK 10.0.405, Debug and Release), found with a sample: `raise` of a branching expression whose value is used (a CE's `return`, a call's or a union case's argument) compiles to invalid IL, with or without Instar. Numeric had wrapped the index in `return raise e.InnerExceptions[0]`, in an async handler, and every site's rendering branches. Now no site of any kind goes inside such a `raise`'s argument (refusal `InUsedRaise`); a `raise` that is a statement or a function's result keeps its sites, as the 28 String mutants in the messages FSharpx raises always worked. FSharp.Core's `failwith` and `invalidOp` don't hit the bug. (2) Empty put `""` in an interpolated string's hole (`$"AstNode: {string actual}"` in FSharpLint, FS3373, rolled back): there its empty string is now `System.String.Empty`. (3) Empty took a compiler-generated value's type for a name (`xs \|> if d <= n then List.cons b else id` in FSharpx's `BKTree.fs`: `id` to `[]`, a type error, rolled back): such values are skipped now. With the fixes, the generator's sites on the four repositories differ from the session's at those four mutants alone: Argu 667, FsToolkit 627, FSharpx 4,220, FSharpLint 2,526 (`tools/poc-parity`'s port with every mutator on). **Review** (medium) of the fixes: 3 findings, all fixed: `Operators.raise` and `raise<_>` weren't recognised, a local `let`'s value in a used position wasn't, and a loop's condition, bounds and sequence counted as statements. They changed nothing on the four repositories. With the fixes, `scripts/benchmark.sh` gave the same scorecard (EdgeCases 91.22%, no wrong verdict), `tools/poc-parity` still matches PoC 2 on both suites, and the full `dotnet test` passed (561 tests). **D2 kept** (the owner, 2026-12-20): every estimate is within 3 hours, default runs mutate changed code only, and the audit (criterion 4) shows whether the once-per-process literals mostly survive as equivalent. **FsToolkit's estimate** moves to the reference session after T7 (the owner, 2026-12-20). |
| T4 | Done 2026-12-20 | **List** in [`Sites.fs`](../../src/Instar.FSharp.Generator/Sites.fs): `a @ b` becomes `a` and `b`, through a generated operator (`@.%`) that keeps `@`'s precedence and associativity, where the typed tree shows FSharp.Core's `@` (a user's own `@` is refused); `h :: t` becomes `t`, wrapped in a switch, where the typed tree shows the list's cons case, on one line only, as the tail is written into the switch (in parentheses, so a tail that's a `match` can't take the `else`). Each mutant spans the whole expression, so a report shows `smaller @ [ x ] @ larger` to `smaller`. Patterns are never visited. **Found:** FCS parses `h :: t` as one infix application of `::` to a tuple, not as the two nested applications of `a @ b`. T1's concern about chains didn't hold: the outer `::`'s replacement holds the inner site as plain text, but only one mutant is active at a time, so the inner site is needed only in the original's rendering, where it is. **Tests:** each rule, chains of both, generic lists, the places left alone (patterns, a user's `@`, a cons over two lines, list literals), List switched off, the rendering, and List's mutants in the sample that every mutator compiles in, a `match` tail included. **The benchmark** (D6): List adds 8 mutants on 4 marked lines, each now with a `list=killed` marker checked against the tests that kill it (`makeArea 0 0` expects both errors; `validateAll [ 1; 2; 3 ]`; FsCheck's `insertSorted` and `reverse` properties); all 8 are killed. `list=none` marks a cons pattern (`\| x :: _ :: _ as all`), left alone. Its two missed sites (`Properties.fs:8` and `:16`) are covered. EdgeCases now has 183 marked lines, 174 sites, 168 with a mutant (6 missed, for T5 to T7), 276 mutants, 259 correct, 11 equivalent and no wrong verdict, and a score of 91.48% (91.22% before); the Paket suite is unchanged. `tools/poc-parity` still matches PoC 2 on both suites; the full `dotnet test` passed (565 tests). **Review** (medium): 1 finding, fixed: a one-line tail that's a `match` or `let` would have taken the switch's `else`, so the instrumented build would have rolled the site back; the tail is now rendered in parentheses. CI is disabled until 2027-01-01 (the owner's decision, 2026-12-20; CONTRIBUTING.md says so), so nothing ran on push. |
| T5 | Done 2026-12-20 | **Format** in [`Sites.fs`](../../src/Instar.FSharp.Generator/Sites.fs): a format string, where the typed tree shows a `PrintfFormat`, keeps its placeholders in order and loses its text: `"one: %d"` to `"%d"`, `"two: %d,%d"` to `"%d%d"`, `"done"` to `""`, with flags, widths and precisions kept (`%-8.2f`, `%*d`) and `%%` counted as text. The literal is switched in place, where F# still types it as a format; String still never touches a format string. An interpolated string on one line keeps its delimiters and its holes as written (alignment and format clauses, and a typed placeholder before a hole, included) and loses the text between them: `$"one: {x}!"` to `$"{x}"`, `$"%d{n} items"` to `$"%d{n}"`, `$$"""x {{y}} z"""` to `$$"""{{y}}"""`. That mutant is built from the source, as FCS's string parts span the delimiters and braces too. No mutant where nothing would change (`"%d"`, `$"{x}"`, `""`). Left alone: .NET format strings (`String.Format`'s, which are String's), quotations, `[<Literal>]` values and strings over several lines. **Tests:** each rule, the placeholder forms, each kind of interpolated string, escaped quotes and percents, the places left alone, Format switched off (String still refuses the format string), the rendering, and Format's mutants in the sample that every mutator compiles in. **The benchmark** (D6): Format adds 6 mutants on 6 marked lines (`describeList`'s three `sprintf`s, an error message, two interpolated strings), each with a `format=killed` marker checked against tests that compare the exact text; all 6 are killed. `format=none` marks a `[<Literal>]` string and a plain string, both left alone. Its two missed sites (`Patterns.fs:50` and `:52`) are covered. EdgeCases now has 183 marked lines, 174 sites, 170 with a mutant (4 missed, for T6 and T7), 282 mutants, 265 correct, 11 equivalent and no wrong verdict, and a score of 91.67% (91.48% before); the Paket suite is unchanged. `tools/poc-parity` still matches PoC 2 on both suites; the full `dotnet test` passed (571 tests). **Review** (medium): 3 findings, all fixed, each a mutant that wouldn't have compiled: a final escaped quote (`$"\"{x}\""`) was taken for the closing delimiter, an empty interpolated string got a mutant, and an escaped `%%d` before a hole was kept as a typed placeholder. The delimiter's quotes are now counted from the opening one, a placeholder is kept only when its `%` isn't escaped, and none in `$$` strings (an untyped hole takes any type). |
| T6 | Done 2026-12-20 | **Operators as values** (D1 A) in [`Sites.fs`](../../src/Instar.FSharp.Generator/Sites.fs): an operator of the infix table passed as a value (`(+)`, `( * )`, `((<) 0)`, `(+) a b`) gets its operator's mutants from that operator's mutator (Arithmetic, Bitwise, Comparison or Equality). It goes through the same generated operator, `( +.% )`, and the same filters as an infix site: operand types, resolution (a user's own operator is refused), generic operands, and `open Checked`, where the generated operator calls the checked ones. There is no new mutator name, so switching Arithmetic off switches `(+)` off. **Found:** FCS parses `(+)` as a one-ident long name `op_Addition` over the `+` alone, with the parentheses as trivia (T1 said a bare ident), and `( * )` as a slice's `*` in parentheses, as `(*` opens a comment. The typed call sits at the operator only when the operator is passed unapplied (the compiler wraps it in a lambda); applied, it sits at the application (`(<) 0`, `(+) a b`), so the generator looks at both. Left alone: `op_Addition` written as a name, a qualified `Operators.(+)`, operators outside the table (`(&&)`, `(~-)`, `(@)`), definitions and quotations. A literal operand of an applied operator value, the `0` of `((<) 0)`, is left to the operator, as D2 leaves the `0` of `0 < x`. `Sites.Options.OperatorValues` (internal, not a mutator name) is off only in `tools/poc-parity` and in the tests' PoC 2 options, as PoC 2 never placed such sites. **Tests:** each form and operator, the filters, `open Checked`, the places left alone, the switches, Numeric's operands, the rendering, operator values in the sample that every mutator compiles in, and a new check that runs code. That check compiles the instrumented sample in Debug and in Release with warnings as errors, calls it from a second assembly, and runs it with no mutant active and with each mutant active. With none active it returns what the original returns: overflow is still checked under `open Checked`, and the inline generic function, inlined into the caller, works at `int` and `float`. Each mutant changes what it should, and a replacement under `open Checked` is checked too. The check failed, as it should, when the generated operators were made to skip the checked ones. **The missed site** (`Operators.fs:20`, `List.fold (+) Money.Zero xs`): Money defines only `+`, so the filter refuses `(-)` there, as it does for `a + b` on Money. The owner chose (2026-12-20) to re-mark it `arith=dropped\|none; *=none\|killed`, so it no longer counts as a site that should get a mutant and stays as a place operators as values must leave alone. **The benchmark** (D6, four lines added with the owner's agreement): `List.fold (+) 0 xs`, `List.filter ((<) 0)` and `List.filter ((=) x)` on `int`, and `List.fold (+) 0 xs` in `Safe`, under `open Checked`, with Expecto tests, one of them for overflow, which the run's baseline checks. Each line's markers were checked against its tests. The four lines get 9 mutants: 5 from operators as values, 2 Numeric and 2 ModuleFunction, all killed. `numlit=none` marks the `0` of `((<) 0)`, which is left alone. EdgeCases now has 187 marked lines, 177 sites, 174 with a mutant (3 missed, for T7), 291 mutants, 274 correct, 11 equivalent and no wrong verdict, and a score of 91.93% (91.67% before); the Paket suite is unchanged. `tools/poc-parity` still matches PoC 2 on both suites; the full `dotnet test` passed (582 tests). **Review** (high): 1 finding, fixed: a condition that applies a comparison passed as a value (`if (=) x 0`) got Conditional's negation as well as the comparison's own mutants, which on that condition test the same thing. It's now left to the comparison, as `x = 0` is, except with operators as values off, as PoC 2 had it. |
| T7 | Done 2026-12-20 | **StringMethod** (D1 A) in [`Sites.fs`](../../src/Instar.FSharp.Generator/Sites.fs): a call of a `System.String` instance method, where the typed tree shows that method's call at the application, gets Stryker.NET's swap (`ToUpper` and `ToLower`, `ToUpperInvariant` and `ToLowerInvariant`, `TrimStart` and `TrimEnd`, `StartsWith` and `EndsWith`, `PadLeft` and `PadRight`, `IndexOf` and `LastIndexOf`), kept only where the replacement has an overload with the same parameter types. `IndexOf(char, StringComparison)` has no `LastIndexOf` counterpart, so that swap is refused (`NoMatchingOverload`). A case or trim call (the four case methods, `Trim`, `TrimStart`, `TrimEnd`) is also removed, leaving its receiver as written: `s.ToUpperInvariant()` to `s`, `String.Join(" ", xs).ToLowerInvariant()` to `String.Join(" ", xs)`. A case method so gets two mutants. Each mutant spans the whole call, which must be on one line, as it's written into the switch; in a chain (`s.Trim().ToUpper()`) each call gets its own, and the inner one is rendered in the original only. `s.StartsWith "a"` without parentheses works. An enum value of the table passed to a `System.String` method, instance or static, directly, in the argument tuple or as one flag of `\|\|\|`, is switched in place, so the call still picks its overload: `OrdinalIgnoreCase` and `Ordinal`, `CurrentCultureIgnoreCase` and `CurrentCulture`, `InvariantCultureIgnoreCase` and `InvariantCulture`, `RemoveEmptyEntries` and `None`, each to the other. **Where enum arguments count** (settled here, as it doesn't widen D1): only as a `System.String` method's argument, where D1 puts them, under StringMethod. On the four repositories the wider rule (any call's argument) would add one site, Argu's `AppSettingsSeparatorAttribute([\|string separator\|], StringSplitOptions.None)`; every other use there is a String method's argument, or a tuple's element, which neither rule mutates. `TypedIndex` records one new fact, a call of a method `System.String` declares, with its overload; `TypeFilters.hasMatchingOverload` looks for the replacement's. Left alone: another type's method of the same name (a user's `ToUpper`, `Char.ToLowerInvariant`), String's other methods, a method passed as a value (`List.map s.StartsWith`), `_.Trim()` lambdas (none in the four repositories), a call over several lines, an enum value not passed to a String method (a `let` value, `StringComparer.FromComparison`'s argument), other enum values (`TrimEntries`), and quotations. `tools/compare/compare.fsx` now scores Instar's StringMethod by its name, as it does Empty: by its text, a replacement such as `this.Value` or `StringComparison.Ordinal` would read as `modulefn` and, at `Objects.fs:63`, meet `modulefn=equiv-given`; `classifyByName` already gave the name the kind `stringmethod`. **Tests:** each swap and removal, chains, each enum pair, static and instance calls, a flag of `\|\|\|`, the places left alone, the refused overload, StringMethod switched off, StringMethod's mutants in the sample that every mutator compiles in, and a run-time check (`Check.runInstrumented`, Debug and Release, called from a second assembly) of a chain, an `IndexOf` whose overload an enum argument picks, a static `String.Equals`, a flag of `\|\|\|`, `StartsWith` without parentheses and `PadLeft`: with no mutant active the code returns what the original returns, and each mutant changes what it should. **The benchmark** (D6): StringMethod adds 6 mutants on 4 marked lines, each with a `stringmethod` marker checked against the code and its tests. `Objects.fs:59`'s `OrdinalIgnoreCase` to `Ordinal` is killed (`custom equality` compares `"ABC"` with `"abc"`). At `Objects.fs:63`, `ToUpperInvariant` to `ToLowerInvariant` in `GetHashCode` is marked `stringmethod(ToLowerInvariant)=equiv-given`, as the comment above it says (equal values still hash alike), and survives; the call's removal is killed, as `"ABC"` and `"abc"` then hash apart. `Text.fs:6`'s `RemoveEmptyEntries` to `None` and `Text.fs:7`'s `ToLowerInvariant`, swapped and removed, are killed by NUnit's `normalize "  Hello   World "`. `stringmethod=none` marks `Char.ToLowerInvariant c` (`Text.fs:10`), left alone. The three missed sites are covered, so EdgeCases now gets a mutant at all 177 sites that should get one (exit criterion 1 for the benchmark), with 297 mutants, 279 correct, 12 equivalent and no wrong verdict, and a score of 91.75% (91.93% before, as the equivalent mutant survives); the Paket suite is unchanged. **The count** (`tools/poc-parity` built with every mutator, the generator alone): StringMethod adds 99 mutants on FSharpLint, none refused, and none on FsToolkit or FSharpx.Collections; Argu's project options didn't load on this laptop (`System.Array` not referenced, its `netstandard2.0` target), and its six calls, counted by hand, give about 9. The reference session has the real figures and any rollbacks (D5). `tools/poc-parity` still matches PoC 2 on both suites; the full `dotnet test` passed (591 tests). **Review** (medium): no findings. |
| T8–T9 | Not started | |
