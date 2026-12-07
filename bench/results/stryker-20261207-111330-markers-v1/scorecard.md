# Mutation tool scorecard

- **Source:** `EdgeCasesCSharp`
- **Report:** `mutation-report.json, mutation-report.json, mutation-report.json, mutation-report.json, mutation-report.json, mutation-report.json`
- **Generated:** 2026-12-07 11:14

## Summary

| Metric | Count |
|---|---|
| Marked sites | 144 |
| Sites that should get a mutant | 129 |
| ...of which got none (missed sites) | 9 |
| Mutants reported | 260 |
| Correct verdicts | 213 |
| Equivalent mutants (survived, as expected) | 7 |
| False kills | 0 |
| False survivors | 1 |
| Reported no-coverage, but tests run it | 0 |
| Other unexpected no-coverage | 1 |
| Mutants where none were expected | 2 |
| Dropped (compile error) where a run was expected | 10 |
| Mutants in .fsi files | 0 |
| Mutants on unmarked lines | 26 |

## By file

| File | Sites | Missed | Mutants | Correct | Equiv | False kill | False survivor | Wrong no-cover | Unexpected | Unmarked |
|---|---|---|---|---|---|---|---|---|---|---|
| src/EdgeCases.Core/Arithmetic.cs | 8 | 0 | 15 | 13 | 2 | 0 | 0 | 0 | 0 | 0 |
| src/EdgeCases.Core/Async.cs | 8 | 1 | 25 | 14 | 0 | 0 | 0 | 0 | 0 | 11 |
| src/EdgeCases.Core/Constants.cs | 14 | 3 | 7 | 4 | 0 | 0 | 0 | 0 | 2 | 1 |
| src/EdgeCases.Core/Init.cs | 6 | 0 | 7 | 6 | 0 | 0 | 0 | 0 | 0 | 1 |
| src/EdgeCases.Core/Layout.cs | 14 | 2 | 29 | 26 | 0 | 0 | 1 | 0 | 0 | 2 |
| src/EdgeCases.Core/Linq.cs | 11 | 0 | 22 | 21 | 1 | 0 | 0 | 0 | 0 | 0 |
| src/EdgeCases.Core/Loops.cs | 14 | 0 | 43 | 34 | 1 | 0 | 0 | 0 | 0 | 8 |
| src/EdgeCases.Core/Nullability.cs | 8 | 0 | 17 | 10 | 0 | 0 | 0 | 0 | 7 | 0 |
| src/EdgeCases.Core/Objects.cs | 11 | 0 | 22 | 19 | 1 | 0 | 0 | 0 | 1 | 1 |
| src/EdgeCases.Core/Operators.cs | 14 | 0 | 20 | 18 | 0 | 0 | 0 | 0 | 1 | 1 |
| src/EdgeCases.Core/Patterns.cs | 13 | 0 | 29 | 27 | 0 | 0 | 0 | 0 | 2 | 0 |
| src/EdgeCases.Core/Properties.cs | 5 | 0 | 12 | 10 | 2 | 0 | 0 | 0 | 0 | 0 |
| src/EdgeCases.Core/Rare.cs | 10 | 0 | 9 | 8 | 0 | 0 | 0 | 0 | 0 | 1 |
| src/EdgeCases.Core/Tables.cs | 2 | 0 | 1 | 1 | 0 | 0 | 0 | 0 | 0 | 0 |
| src/EdgeCases.Inline/Helpers.cs | 3 | 3 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| src/EdgeCases.Multi/Platform.cs | 3 | 0 | 2 | 2 | 0 | 0 | 0 | 0 | 0 | 0 |

## Wrong verdicts

- `src/EdgeCases.Core/Layout.cs:7` (FalseSurvivor, kind `modulefn`, status `survived`): Linq method mutation (OrderByDescending() to OrderBy()): `xs.Where(x => x % 2 == 1) //@ *=killed` -> `xs.Where(x => x % 2 == 1) //@ *=killed
          .Select(x => x * 10) //@ *=killed
          .OrderBy`
- `src/EdgeCases.Core/Nullability.cs:7` (DroppedExpectedRun, kind `modulefn`, status `dropped`): Conditional (true) mutation: `int.TryParse(s, out var v) ? v : null` -> `(true?v :null)`
- `src/EdgeCases.Core/Nullability.cs:7` (DroppedExpectedRun, kind `modulefn`, status `dropped`): Conditional (false) mutation: `int.TryParse(s, out var v) ? v : null` -> `(false?v :null)`
- `src/EdgeCases.Core/Nullability.cs:10` (DroppedExpectedRun, kind `cond`, status `dropped`): Conditional (true) mutation: `n is { } x ? $"value {x}" : "none"` -> `(true?$"value {x}" :"none")`
- `src/EdgeCases.Core/Nullability.cs:10` (DroppedExpectedRun, kind `cond`, status `dropped`): Conditional (false) mutation: `n is { } x ? $"value {x}" : "none"` -> `(false?$"value {x}" :"none")`
- `src/EdgeCases.Core/Nullability.cs:10` (DroppedExpectedRun, kind `negate`, status `dropped`): Equality mutation: `n is { } x` -> `n is not { } x`
- `src/EdgeCases.Core/Nullability.cs:15` (DroppedExpectedRun, kind `modulefn`, status `dropped`): Conditional (true) mutation: `int.TryParse(s, out var v) ? Result<int>.Ok(v) : Result<int>.Fail("bad input")` -> `(true?Result<int>.Ok(v) :Result<int>.Fail("bad input"))`
- `src/EdgeCases.Core/Nullability.cs:15` (DroppedExpectedRun, kind `modulefn`, status `dropped`): Conditional (false) mutation: `int.TryParse(s, out var v) ? Result<int>.Ok(v) : Result<int>.Fail("bad input")` -> `(false?Result<int>.Ok(v) :Result<int>.Fail("bad input"))`
- `src/EdgeCases.Core/Objects.cs:14` (UnexpectedNoCover, kind `string`, status `nocover`): String mutation: `$"Rect {width}x{height}"` -> `$""`
- `src/EdgeCases.Core/Operators.cs:13` (DroppedExpectedRun, kind `other`, status `dropped`): Logical mutation: `a ^ b` -> `a == b`
- `src/EdgeCases.Core/Patterns.cs:8` (DroppedExpectedRun, kind `boundary`, status `dropped`): Equality mutation: `< 0` -> `<= 0`
- `src/EdgeCases.Core/Patterns.cs:13` (DroppedExpectedRun, kind `other`, status `dropped`): Logical mutation: `(>= '0' and <= '9') or (>= 'a' and <= 'z')` -> `(>= '0' and <= '9') and (>= 'a' and <= 'z')`

## Mutants where none were expected

- `src/EdgeCases.Core/Constants.cs:28` (UnexpectedMutant, kind `string`, status `dropped`): String mutation: `"a"` -> `""`
- `src/EdgeCases.Core/Constants.cs:30` (UnexpectedMutant, kind `string`, status `dropped`): String mutation: `"b"` -> `""`

## Missed sites (no mutant generated)

- `src/EdgeCases.Inline/Helpers.cs:12`: `public static int Square(int x) => x * x;`
- `src/EdgeCases.Inline/Helpers.cs:16`: `public static bool InRange(int x, int lo, int hi) => x >= lo && x <= hi;`
- `src/EdgeCases.Inline/Helpers.cs:18`: `public static int Twice(int x) => x + x;`
- `src/EdgeCases.Core/Layout.cs:9`: `.OrderByDescending(x => x)`
- `src/EdgeCases.Core/Layout.cs:10`: `.Sum();`
- `src/EdgeCases.Core/Constants.cs:29`: `return 1;`
- `src/EdgeCases.Core/Constants.cs:31`: `return 2;`
- `src/EdgeCases.Core/Constants.cs:33`: `return 0;`
- `src/EdgeCases.Core/Async.cs:49`: `return (await reader.ReadToEndAsync()).Trim();`

## Mutants on unmarked lines (not scored)

- `src/EdgeCases.Core/Async.cs:10` (Unmarked, kind `block`, status `ignored`): Block removal mutation: `{` -> `{}`
- `src/EdgeCases.Core/Async.cs:11` (Unmarked, kind `statement`, status `survived`): Statement mutation: `await Task.Yield();` -> `;`
- `src/EdgeCases.Core/Async.cs:16` (Unmarked, kind `block`, status `ignored`): Block removal mutation: `{` -> `{}`
- `src/EdgeCases.Core/Async.cs:22` (Unmarked, kind `block`, status `ignored`): Block removal mutation: `{` -> `{}`
- `src/EdgeCases.Core/Async.cs:28` (Unmarked, kind `block`, status `ignored`): Block removal mutation: `{` -> `{}`
- `src/EdgeCases.Core/Async.cs:30` (Unmarked, kind `block`, status `ignored`): Block removal mutation: `{` -> `{}`
- `src/EdgeCases.Core/Async.cs:38` (Unmarked, kind `block`, status `ignored`): Block removal mutation: `{` -> `{}`
- `src/EdgeCases.Core/Async.cs:40` (Unmarked, kind `block`, status `ignored`): Block removal mutation: `{` -> `{}`
- `src/EdgeCases.Core/Async.cs:41` (Unmarked, kind `statement`, status `survived`): Statement mutation: `await Task.Yield();` -> `;`
- `src/EdgeCases.Core/Async.cs:42` (Unmarked, kind `statement`, status `killed`): Statement mutation: `yield return i;` -> `;`
- `src/EdgeCases.Core/Async.cs:47` (Unmarked, kind `block`, status `killed`): Block removal mutation: `{` -> `{}`
- `src/EdgeCases.Core/Constants.cs:25` (Unmarked, kind `block`, status `killed`): Block removal mutation: `{` -> `{}`
- `src/EdgeCases.Core/Init.cs:17` (Unmarked, kind `block`, status `ignored`): Block removal mutation: `{` -> `{}`
- `src/EdgeCases.Core/Layout.cs:13` (Unmarked, kind `block`, status `ignored`): Block removal mutation: `{` -> `{}`
- `src/EdgeCases.Core/Layout.cs:30` (Unmarked, kind `block`, status `ignored`): Block removal mutation: `{` -> `{}`
- `src/EdgeCases.Core/Loops.cs:10` (Unmarked, kind `block`, status `ignored`): Block removal mutation: `{` -> `{}`
- `src/EdgeCases.Core/Loops.cs:14` (Unmarked, kind `block`, status `ignored`): Block removal mutation: `{` -> `{}`
- `src/EdgeCases.Core/Loops.cs:22` (Unmarked, kind `block`, status `ignored`): Block removal mutation: `{` -> `{}`
- `src/EdgeCases.Core/Loops.cs:25` (Unmarked, kind `block`, status `ignored`): Block removal mutation: `{` -> `{}`
- `src/EdgeCases.Core/Loops.cs:36` (Unmarked, kind `block`, status `ignored`): Block removal mutation: `{` -> `{}`
- `src/EdgeCases.Core/Loops.cs:38` (Unmarked, kind `block`, status `ignored`): Block removal mutation: `{` -> `{}`
- `src/EdgeCases.Core/Loops.cs:45` (Unmarked, kind `block`, status `ignored`): Block removal mutation: `{` -> `{}`
- `src/EdgeCases.Core/Loops.cs:47` (Unmarked, kind `block`, status `ignored`): Block removal mutation: `{` -> `{}`
- `src/EdgeCases.Core/Objects.cs:44` (Unmarked, kind `block`, status `ignored`): Block removal mutation: `{` -> `{}`
- `src/EdgeCases.Core/Operators.cs:26` (Unmarked, kind `block`, status `ignored`): Block removal mutation: `{` -> `{}`
- `src/EdgeCases.Core/Rare.cs:19` (Unmarked, kind `block`, status `ignored`): Block removal mutation: `{` -> `{}`
