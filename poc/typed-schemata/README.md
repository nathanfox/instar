# PoC 2: typed-schemata

Throwaway proof of concept for mechanism M1 in [docs/brainstorm.md](../../docs/brainstorm.md): generate mutant
schemata for F# from the compiler's own view of the code. FSharp.Compiler.Service picks the sites; text splicing
writes the switches; one in-place build compiles them all; compile errors roll back individual sites.

## What's here

| Path | Purpose |
|---|---|
| `Generator/` | The generator (F#, FCS 43.13.404, Ionide.ProjInfo 0.76.0). Also maps compile errors back to sites (`--map-errors`) |
| `instar.targets` | Injected into every project with `-p:CustomAfterMicrosoftCommonTargets=...`. Adds the switch reference and imports the generator's per-project glue. No user file is edited |
| `make-fixtures.sh` | Copies EdgeCases and EdgeCasesPaket into `fixtures/` unchanged, restores and builds them |
| `run.sh` | Per fixture: timed plain build, generate, instrumented build with rollback rounds, every test project through the PoC 1 warm host, then `compare.fsx` over **all** markers |
| `results/<run>/` | Scorecards (committed); `raw/` holds the manifest, logs and reports (not committed) |

Tests run on PoC 1's host ([../warm-host](../warm-host)), extended to accept exact positions and generator-set
statuses (`CompileError`) in the manifest.

## How it works

1. **Load.** Ionide.ProjInfo evaluates every project under `src/`. FCS parses each file, and type-checks each
   project with `keepAssemblyContents` so the typed tree is available.
2. **Pick sites from the untyped AST, filter with the typed tree.** The AST gives exact token ranges. The typed
   tree, indexed by range, gives what the AST can't:
   - the operand types of each operator: no `+`→`-` on strings, no `*`↔`/` on units of measure, and no swap to
     an operator that a user type doesn't define
   - which operator the site resolved to, such as checked arithmetic under `open Checked`
   - whether a string literal is a real string or a `sprintf` format
   - whether a literal is an expression at all, rather than an attribute argument or an enum value
   - whether `Some`/`None`/`Ok`/`Error` are really the FSharp.Core union cases
3. **Splice without moving operand text.** Line numbers never change, so errors and stack traces still point at
   the right lines.

   | Site | Original | Instrumented |
   |---|---|---|
   | Operator | `a + b` | `a +.%? b`: a generated `inline` operator. Its leading `+` keeps F#'s precedence and associativity |
   | Literal, union case, module function | `"zero"` | `(if instarOn 12 then "" else "zero")` |
   | `Seq` function | `Seq.filter p` | a lambda that accepts any `seq`, since F# coerces a list to `seq` only for a directly applied function |
   | Condition | `if isVowel c then` | `if (instarOn 231 <> (isVowel c)) then` |

   The operators are defined in a generated `[<AutoOpen>]` module, compiled first in each project:

   ```fsharp
   let inline ( +.%? ) a b = if instarOn 9 then ( - ) a b else ( + ) a b
   let inline ( +.%?%? ) a b = if instarOn 153 then Microsoft.FSharp.Core.Operators.Checked.( - ) a b
                               else Microsoft.FSharp.Core.Operators.Checked.( + ) a b
   ```

4. **Build in place.** A target swaps each instrumented file into `@(Compile)` in place, keeping the order, and
   copies `X.fsi` alongside `X.fs`.
5. **Roll back.** Each compile error maps to a site:
   - by the unique marker nearest the error column: the operator name or `instarOn <id>`
   - by the definition line, for errors in the ops file
   - for errors in a *caller's* assembly, through the inline function the message names
     (`The type 'string' does not support the operator 'addGeneric'`)

   Those sites are dropped and reported as `CompileError`, the files are regenerated, and the build runs again.

Mutators: arithmetic, bitwise, comparison (boundary and negation), equality, logical, condition negation, string
and boolean literals, `Some`/`None`, `Ok`/`Error`, and module-function swaps (`List.min`↔`max`, `head`↔`last`,
`sort`↔`sortDescending`, `exists`↔`forall`, `rev`/`distinct`→`id`, `filter` removed, and others).

## Results (run `20261207-151627`, Apple Silicon, .NET SDK 10.0.401)

| Fixture | Mutants | Correct | Equivalent (survived, as expected) | False kills | False survivors | Sites missed |
|---|---|---|---|---|---|---|
| EdgeCases (5 test projects) | 231 (1 dropped by rollback) | 215 | 10 | 0 | 0 | 13 of 162 |
| EdgeCasesPaket (2 test projects) | 5 | 3 | 1 | 0 | 0 | 0 of 3 |

### Against the success criteria

- **At least 80% of sites that should get a mutant get one:** met, with **92%** (149 of 162). Mutato reached
  79%, Sabota 59% and the Stryker PR 31%. The 13 misses are all outside this PoC's mutator list:
  - numeric literals (`| _ -> 0`, `return -1`)
  - list operators (`@`, `::`)
  - method calls (`ToUpperInvariant()`, `String.Equals`)
  - `string n`, and a char literal
  - `sprintf` lines, whose only candidates are the format strings
  - `List.fold (+)`, an operator used as a value
- **No mutant at any `none` site:** met. The skipped sites are `[<Literal>]` values, attribute arguments, enum
  values, the quotation, and the `#if` branch that isn't compiled.
- **Every `dropped` marker dropped, and no valid mutant on the same line lost:** met.
  - **The type filter dropped:** string `+` (5 lines), unit-of-measure `*` and `/` (2 lines) and 4 format strings.
  - **Rollback dropped:** one site, the `+` in `addGeneric`.
  - **The tests killed:** the `Ok`/`Error` mutants on `result=dropped|killed` lines.
  - **Nothing valid lost:** the other mutants on those lines were kept, for example `+`→`-` inside `2.0 * (w + h)`.
- **All 4 `Helpers.fs` inline sites mutated and scored correctly:** met (Mutato managed 1 of 4). The switches are
  inlined into `EdgeCases.Core` and toggled there. Two are killed, and the two boundary mutants in `clampTo`
  survive, as their `equiv` markers expect.
- **Zero wrong verdicts from `compare.fsx`:** met on both fixtures.
- **Works in place on EdgeCases and EdgeCasesPaket:** met. That covers central package management,
  `Directory.Build.props`, a multi-targeted project (`net8.0;net10.0`, both built from the instrumented file), a
  signature file, and Paket. No project file was edited.
- **Instrumented compile no more than 2× a plain build:** met. EdgeCases took 3.2 s against 2.9 s (1.1×), and
  Paket 1.6 s against 1.5 s, both full rebuilds. Generation adds 2.4 s (EdgeCases) and 1.6 s (Paket): project
  loading plus type-checking.
- **Hypothesis: one in-place build with at most one rollback round:** met. EdgeCases needed one round, Paket none.

Running the mutants: 282 warm runs over 7 test projects took 14 s. That includes four stack-overflow crashes and
one infinite loop, each recovered by a restart.

### What the PoC found

Each of these broke an early run. Each is a trap for any F# schemata generator:

- **Shadowed operators.** `Safe.add` sits under `open Microsoft.FSharp.Core.Operators.Checked`. A generated
  operator that calls plain `+` silently drops overflow checking, with no mutant active, and the Expecto baseline
  failed. The typed tree records which `+` each site resolved to, and the generated operator now calls exactly
  that one. Operators redefined in user modules are skipped.
- **Signature files pair by path.** Since F# 9, graph-based type checking matches `X.fsi` with `X.fs` by path, not
  by module name. An instrumented `X.fs` in another folder loses its signature unless `X.fsi` is copied alongside.
- **FCS names an implementation file with a signature after the signature** (`Text.fsi`), so a filter on `.fs`
  skipped the whole project at first.
- **Coercion only happens at direct application.** `(if c then Seq.max else Seq.min) xs` doesn't type-check
  when `xs` is a list. `Seq` swaps therefore go through a lambda that converts to `seq` with `box`/`unbox`
  (a `#seq<_>` annotation would raise warning FS0064).
- **Inline mutants fail in the caller.** Mutating `+` in a public `inline` function over `^T` adds a subtraction
  constraint. The error appears in a test assembly that calls it with strings, where there is no marker to map it
  by, so rollback maps it through the inline function's name.

## Changes after code review (2026-12-07)

A high-effort review of the generator led to the fixes below. None of the cases occurs in EdgeCases or
EdgeCasesPaket, and a rerun gave the same 231 mutants, the same rollback and the same scorecards. Each fix was
checked on a small synthetic project built to trigger it.

- **Operators.** An operator site now needs a typed fact showing that it resolved to FSharp.Core's default or
  Checked operators (or an SRTP trait call); otherwise it's skipped. Before this, a local `let (+) a b = a * b`
  would have been replaced by FSharp.Core's `+`, changing behaviour with no mutant active. Named arguments
  (`Box(Size = 3)`), which parse as infix `=`, are skipped for the same reason.
- **Checked scope.** Under `open Checked`, replacement operators are the checked ones too: `/` (which Checked
  doesn't define) now mutates to `Checked.( * )`.
- **Inline functions.** Every site inside an `inline` function can be mapped back from a caller's compile error,
  not just operators with generic operands (`List.sum` → `List.max` adds a comparison constraint).
- **Narrower site selection.**
  - Nothing inside a `[<Literal>]` value is mutated.
  - `Some`/`None`/`Ok`/`Error` must be FSharp.Core's union cases, not a user union's.
  - A parenthesised condition such as `if (s |> isGood)` is no longer mistaken for a comparison.
- **Robust output.**
  - A file compiled into two projects gets one instrumented copy per project.
  - Site ids no longer depend on project load order.
  - `run.sh` scores every mode in `MODES`, and exits non-zero when a fixture or host fails.

## Limits of this PoC

- **Fewer mutators than a real tool:** no numeric literals, list operators, method-call swaps or statement removal.
- **Rollback mapping is a heuristic:** nearest marker on the error line, or an inline function named in the message.
  It mapped every error here, but EdgeCases is small.
- **One framework per multi-targeted project.** Ionide.ProjInfo loaded `EdgeCases.Multi` for `net10.0` only. A
  site in code compiled only for another framework (an `#if NET8_0` branch) would be missed.
- **The generated operators are public.** `inline` code can't call internal ones, so they are visible to referencing
  assemblies in the instrumented build only.
- **The switch is checked on every evaluation.** `instarOn` reads the memory-mapped file each time it runs; this
  hasn't been benchmarked on hot loops.
