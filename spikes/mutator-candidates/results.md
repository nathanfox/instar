# Mutator candidates: counts

- **Date:** 2026-12-26
- **Question:** where would the mutators Instar lacks apply in the acceptance repositories, and how many sites would
  each add? The analysis is in [docs/mutator-candidates.md](../../docs/mutator-candidates.md).
- **Run:** `spikes/mutator-candidates/run.sh` (SDK 10.0.405, FCS 43.14.102), on the four acceptance repositories at
  their pins (Argu 8dcad5b, FsToolkit.ErrorHandling 05df7b8, FSharpx.Collections 679bf64, FSharpLint 411401e) and the
  benchmark at e4c1ab3, the same source folders as [M6's count](../new-mutators/results.md).

## How it counts

`Count/` parses each `.fs` file with FCS and walks the syntax tree as the generator does (`ParsedInput.fold`;
quotations, `[<Literal>]` values and bindings that define resumable code skipped, by the generator's rule; attribute
arguments and patterns aren't visited). Syntax only: every count is an upper bound, which a mutator's typed rules can
only lower.

- **A statement** is the first expression of a sequence (`a; b`, or `a` on its own line before `b`), which F#
  requires to be unit, outside a collection's brackets (`[ 1; 2; 3 ]` parses as a sequence too). Counted from the
  child's side, as `ParsedInput.fold` doesn't call the folder for every `Sequential` (see [Found](#found)).
- **A body** is a module-level function's (a `let` with arguments) or a member's, sorted by its return annotation when
  it has one. A body that is only a constant or a name is counted as trivial, as Descartes skips such methods. Local
  functions are counted apart: replacing the outer body covers them.
- **A removable match arm** is any arm but the last of a `match` or `function` whose last arm is a catch-all (`_` or a
  name, with no `when`). Arms of a match without one are counted apart, as removing one would warn FS0025.
- The rest are as named: `with` cases, `{ r with ... }` fields, non-empty `[...]`, `[|...|]` and `seq { }`, ranges in
  `[a .. b]` and `for` loops, and calls of `not`, `defaultArg` and the `Option`, `ValueOption` and `Result` defaulting
  functions, FSharp.Core's `min`, `max`, `abs`, `ceil`, `floor`, `round`, `truncate` and `sign` and `Math`'s, `-x`,
  `incr` and `decr`, by name.

`Sample/Sample.fs` checks the counter: each line's comment says what it should count, and the run prints its counts
first. All match.

## Counts

| Candidate | Argu (13 files) | FsToolkit (82 files) | FSharpx (57 files) | FSharpLint (127 files) | EdgeCases (17 files) |
|---|---|---|---|---|---|
| Body, not trivial, by its return annotation: Async or Task | 0 | 242 | 0 | 0 | 0 |
| Body, not trivial, by its return annotation: a Result | 0 | 91 | 0 | 0 | 3 |
| Body, not trivial, by its return annotation: a collection | 8 | 0 | 30 | 9 | 0 |
| Body, not trivial, by its return annotation: a number | 3 | 0 | 10 | 0 | 0 |
| Body, not trivial, by its return annotation: an option | 7 | 29 | 9 | 3 | 0 |
| Body, not trivial, by its return annotation: another type | 41 | 416 | 172 | 12 | 3 |
| Body, not trivial, by its return annotation: bool | 4 | 30 | 7 | 1 | 0 |
| Body, not trivial, by its return annotation: not annotated | 164 | 428 | 1902 | 434 | 105 |
| Body, not trivial, by its return annotation: string | 5 | 0 | 0 | 0 | 0 |
| Body, not trivial, by its return annotation: unit | 2 | 1 | 1 | 2 | 0 |
| Body: a local function (inside another) | 57 | 30 | 157 | 233 | 1 |
| Body: a member | 222 | 589 | 1301 | 62 | 18 |
| Body: a module-level function | 67 | 675 | 1242 | 411 | 102 |
| Body: trivial (a constant or a name), skipped as Descartes skips them | 55 | 27 | 412 | 12 | 9 |
| Collection literal or comprehension, not empty (`[a; b]`, `[ for ... ]`) | 101 | 24 | 99 | 100 | 7 |
| Core math function (`min`, `max`, `abs`, `ceil`, `floor`, `round`, ...) | 2 | 1 | 28 | 0 | 3 |
| Defaulting (`defaultArg`, `Option.defaultValue`, ...) | 23 | 17 | 2 | 19 | 2 |
| Exception handler (`try ... with` case) | 22 | 32 | 0 | 9 | 0 |
| Guard: `if c then raise ...` (any position) | 7 | 10 | 35 | 2 | 1 |
| Match arm, no catch-all (removal would warn FS0025) | 201 | 461 | 1357 | 808 | 18 |
| Match arm, removable (a catch-all arm follows) | 79 | 40 | 302 | 639 | 22 |
| Range (`[a .. b]`) | 3 | 0 | 2 | 1 | 0 |
| Range (`for i = a to b`) | 3 | 0 | 32 | 2 | 1 |
| Range (`for i in a .. b`) | 0 | 1 | 25 | 0 | 4 |
| Record update field (`{ r with F = v }`) | 0 | 0 | 7 | 15 | 0 |
| Skipped: a binding that defines resumable code | 0 | 169 | 0 | 0 | 0 |
| Statement, in a computation expression: `do! x` | 0 | 7 | 0 | 2 | 1 |
| Statement, in a computation expression: a loop | 7 | 13 | 3 | 1 | 1 |
| Statement, in a computation expression: an `if` without `else` | 14 | 0 | 7 | 0 | 0 |
| Statement, in a computation expression: an assignment (`x <- v`, `a.[i] <- v`, `o.P <- v`) | 0 | 5 | 3 | 0 | 0 |
| Statement, in a computation expression: another call | 0 | 13 | 1 | 2 | 0 |
| Statement, in a computation expression: something else | 18 | 1 | 1 | 0 | 0 |
| Statement: a call whose result is ignored (`\|> ignore`) | 6 | 0 | 2 | 0 | 0 |
| Statement: a guard (`if c then failwith ...`) | 5 | 10 | 34 | 2 | 1 |
| Statement: a loop | 15 | 20 | 81 | 4 | 3 |
| Statement: an `if` without `else` | 25 | 1 | 31 | 6 | 0 |
| Statement: an assignment (`x <- v`, `a.[i] <- v`, `o.P <- v`) | 24 | 143 | 151 | 16 | 2 |
| Statement: another call | 27 | 40 | 85 | 102 | 1 |
| Statement: printing or logging (`printfn`, `log...`, `Write...`, `...Debug...`) | 1 | 0 | 0 | 7 | 0 |
| Statement: something else | 15 | 18 | 9 | 8 | 0 |
| Unary minus on a value (`-x`) | 0 | 0 | 0 | 2 | 0 |
| `finally` block | 0 | 5 | 0 | 0 | 0 |
| `incr` or `decr` | 1 | 0 | 0 | 0 | 0 |
| `not x` | 42 | 35 | 15 | 61 | 0 |

The same, by candidate mutator, beside each repository's mutants in M6's reference session:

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

## What the statements are

With `SPIKE_NAMES=1`, the functions behind the statements counted as "another call" or "something else", most
frequent first: `addInfixOperator` 28 and `addPrefixOperator` 10 (FSharpLint's `Framework/HintParser.fs`, in its
module-level `do`, so once per process), `add` 20, `TryWith` 14, `Match` 14, `IfThenElse` 12,
`sm.Data.ThrowIfCancellationRequested` 12 and `sm.Data.MethodBuilder.Start` 12 (FsToolkit's state machines),
`System.Array.Copy` 12, `Array.blit` 12, `List.revIter` 9, `Array.set` 9, `List.iter` 7, `oks.AddMany` 5,
`Option.iter` 5, and a long tail of `Add`, `Remove`, `Push` and `Stop` calls. Real side effects, nearly all: these are
libraries, with almost no logging (8 statements in all).

## Found

- **`ParsedInput.fold` doesn't call the folder for every `Sequential`.** In the sample, the sequence whose first
  expression is the `for` loop was never passed to the folder, though the loop inside it was, with that `Sequential`
  first on its path. The generator walks the tree with the same fold: statement removal must find statements from the
  child's side, as this counter does, or walk the tree another way.
- **FsToolkit's state machines are only partly skipped.** The resumable rule skips 169 bindings, but members that run
  a state machine without naming the intrinsics (`sm.Data...` calls) are still counted, so FsToolkit's statements,
  assignments and Task bodies are high upper bounds. The generator has the same rule, so they would be candidates there
  too, until a typed rule skips them.
- **Most F# return types aren't annotated** (164 of 234 bodies on Argu, 1,902 of 2,131 on FSharpx), so the syntax
  can't say which bodies have a value to put in. A typed count is needed before body replacement is sized.
