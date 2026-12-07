# Mutation tool scorecard

- **Source:** `EdgeCasesCSharp`
- **Report:** `mutation-report.json, mutation-report.json, mutation-report.json, mutation-report.json, mutation-report.json, mutation-report.json`
- **Generated:** 2026-12-07 11:16

## Summary

| Metric | Count |
|---|---|
| Marked sites | 147 |
| Sites that should get a mutant | 132 |
| ...of which got none (missed sites) | 7 |
| Mutants reported | 260 |
| Correct verdicts | 225 |
| Equivalent mutants (survived, as expected) | 10 |
| False kills | 0 |
| False survivors | 0 |
| Reported no-coverage, but tests run it | 0 |
| Other unexpected no-coverage | 0 |
| Mutants where none were expected | 2 |
| Dropped (compile error) where a run was expected | 0 |
| Mutants in .fsi files | 0 |
| Mutants on unmarked lines | 23 |

## By file

| File | Sites | Missed | Mutants | Correct | Equiv | False kill | False survivor | Wrong no-cover | Unexpected | Unmarked |
|---|---|---|---|---|---|---|---|---|---|---|
| src/EdgeCases.Core/Arithmetic.cs | 8 | 0 | 15 | 13 | 2 | 0 | 0 | 0 | 0 | 0 |
| src/EdgeCases.Core/Async.cs | 11 | 1 | 25 | 15 | 2 | 0 | 0 | 0 | 0 | 8 |
| src/EdgeCases.Core/Constants.cs | 14 | 3 | 7 | 4 | 0 | 0 | 0 | 0 | 2 | 1 |
| src/EdgeCases.Core/Init.cs | 6 | 0 | 7 | 6 | 0 | 0 | 0 | 0 | 0 | 1 |
| src/EdgeCases.Core/Layout.cs | 14 | 0 | 29 | 26 | 1 | 0 | 0 | 0 | 0 | 2 |
| src/EdgeCases.Core/Linq.cs | 11 | 0 | 22 | 21 | 1 | 0 | 0 | 0 | 0 | 0 |
| src/EdgeCases.Core/Loops.cs | 14 | 0 | 43 | 34 | 1 | 0 | 0 | 0 | 0 | 8 |
| src/EdgeCases.Core/Nullability.cs | 8 | 0 | 17 | 17 | 0 | 0 | 0 | 0 | 0 | 0 |
| src/EdgeCases.Core/Objects.cs | 11 | 0 | 22 | 20 | 1 | 0 | 0 | 0 | 0 | 1 |
| src/EdgeCases.Core/Operators.cs | 14 | 0 | 20 | 19 | 0 | 0 | 0 | 0 | 0 | 1 |
| src/EdgeCases.Core/Patterns.cs | 13 | 0 | 29 | 29 | 0 | 0 | 0 | 0 | 0 | 0 |
| src/EdgeCases.Core/Properties.cs | 5 | 0 | 12 | 10 | 2 | 0 | 0 | 0 | 0 | 0 |
| src/EdgeCases.Core/Rare.cs | 10 | 0 | 9 | 8 | 0 | 0 | 0 | 0 | 0 | 1 |
| src/EdgeCases.Core/Tables.cs | 2 | 0 | 1 | 1 | 0 | 0 | 0 | 0 | 0 | 0 |
| src/EdgeCases.Inline/Helpers.cs | 3 | 3 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| src/EdgeCases.Multi/Platform.cs | 3 | 0 | 2 | 2 | 0 | 0 | 0 | 0 | 0 | 0 |

## Mutants where none were expected

- `src/EdgeCases.Core/Constants.cs:28` (UnexpectedMutant, kind `string`, status `dropped`): String mutation: `"a"` -> `""`
- `src/EdgeCases.Core/Constants.cs:30` (UnexpectedMutant, kind `string`, status `dropped`): String mutation: `"b"` -> `""`

## Missed sites (no mutant generated)

- `src/EdgeCases.Inline/Helpers.cs:12`: `public static int Square(int x) => x * x;`
- `src/EdgeCases.Inline/Helpers.cs:16`: `public static bool InRange(int x, int lo, int hi) => x >= lo && x <= hi;`
- `src/EdgeCases.Inline/Helpers.cs:18`: `public static int Twice(int x) => x + x;`
- `src/EdgeCases.Core/Constants.cs:29`: `return 1;`
- `src/EdgeCases.Core/Constants.cs:31`: `return 2;`
- `src/EdgeCases.Core/Constants.cs:33`: `return 0;`
- `src/EdgeCases.Core/Async.cs:49`: `return (await reader.ReadToEndAsync()).Trim();`

## Mutants on unmarked lines (not scored)

- `src/EdgeCases.Core/Async.cs:10` (Unmarked, kind `block`, status `ignored`): Block removal mutation: `{` -> `{}`
- `src/EdgeCases.Core/Async.cs:16` (Unmarked, kind `block`, status `ignored`): Block removal mutation: `{` -> `{}`
- `src/EdgeCases.Core/Async.cs:22` (Unmarked, kind `block`, status `ignored`): Block removal mutation: `{` -> `{}`
- `src/EdgeCases.Core/Async.cs:28` (Unmarked, kind `block`, status `ignored`): Block removal mutation: `{` -> `{}`
- `src/EdgeCases.Core/Async.cs:30` (Unmarked, kind `block`, status `ignored`): Block removal mutation: `{` -> `{}`
- `src/EdgeCases.Core/Async.cs:38` (Unmarked, kind `block`, status `ignored`): Block removal mutation: `{` -> `{}`
- `src/EdgeCases.Core/Async.cs:40` (Unmarked, kind `block`, status `ignored`): Block removal mutation: `{` -> `{}`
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
