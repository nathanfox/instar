# Mutation tool scorecard

- **Source:** `EdgeCases`
- **Report:** `EdgeCases.Tests.Expecto.warm.json, EdgeCases.Tests.FsCheck.warm.json, EdgeCases.Tests.MSTest.warm.json, EdgeCases.Tests.NUnit.warm.json, EdgeCases.Tests.XunitV3.warm.json`
- **Generated:** 2026-12-08 05:49

## Summary

| Metric | Count |
|---|---|
| Marked sites | 170 |
| Sites that should get a mutant | 162 |
| ...of which got none (missed sites) | 13 |
| Mutants reported | 231 |
| Correct verdicts | 215 |
| Equivalent mutants (survived, as expected) | 10 |
| False kills | 0 |
| False survivors | 0 |
| Killed where no-coverage or a drop was expected | 0 |
| Other wrong verdicts | 0 |
| Reported no-coverage, but tests run it | 0 |
| Other unexpected no-coverage | 0 |
| Mutants where none were expected | 0 |
| Dropped (compile error) where a run was expected | 0 |
| Mutants in .fsi files | 0 |
| Mutants on unmarked lines | 6 |

## By file

| File | Sites | Missed | Mutants | Correct | Equiv | False kill | False survivor | Wrong no-cover | Unexpected | Unmarked |
|---|---|---|---|---|---|---|---|---|---|---|
| src/EdgeCases.Core/Arithmetic.fs | 8 | 0 | 11 | 9 | 2 | 0 | 0 | 0 | 0 | 0 |
| src/EdgeCases.Core/Collections.fs | 13 | 0 | 22 | 21 | 1 | 0 | 0 | 0 | 0 | 0 |
| src/EdgeCases.Core/Constants.fs | 16 | 0 | 13 | 13 | 0 | 0 | 0 | 0 | 0 | 0 |
| src/EdgeCases.Core/CrossInline.fs | 1 | 0 | 1 | 1 | 0 | 0 | 0 | 0 | 0 | 0 |
| src/EdgeCases.Core/Expressions.fs | 18 | 1 | 29 | 24 | 2 | 0 | 0 | 0 | 0 | 3 |
| src/EdgeCases.Core/Init.fs | 4 | 0 | 5 | 5 | 0 | 0 | 0 | 0 | 0 | 0 |
| src/EdgeCases.Core/Layout.fs | 13 | 0 | 23 | 22 | 0 | 0 | 0 | 0 | 0 | 1 |
| src/EdgeCases.Core/Loops.fs | 9 | 1 | 18 | 16 | 1 | 0 | 0 | 0 | 0 | 1 |
| src/EdgeCases.Core/Objects.fs | 14 | 2 | 14 | 14 | 0 | 0 | 0 | 0 | 0 | 0 |
| src/EdgeCases.Core/Operators.fs | 13 | 1 | 14 | 14 | 0 | 0 | 0 | 0 | 0 | 0 |
| src/EdgeCases.Core/OptionResult.fs | 14 | 0 | 21 | 20 | 0 | 0 | 0 | 0 | 0 | 1 |
| src/EdgeCases.Core/Patterns.fs | 26 | 4 | 43 | 42 | 1 | 0 | 0 | 0 | 0 | 0 |
| src/EdgeCases.Core/Properties.fs | 5 | 3 | 3 | 2 | 1 | 0 | 0 | 0 | 0 | 0 |
| src/EdgeCases.Core/Rare.fs | 5 | 0 | 3 | 3 | 0 | 0 | 0 | 0 | 0 | 0 |
| src/EdgeCases.Inline/Helpers.fs | 4 | 0 | 6 | 4 | 2 | 0 | 0 | 0 | 0 | 0 |
| src/EdgeCases.Multi/Platform.fs | 3 | 0 | 2 | 2 | 0 | 0 | 0 | 0 | 0 | 0 |
| src/EdgeCases.Sig/Text.fs | 4 | 1 | 3 | 3 | 0 | 0 | 0 | 0 | 0 | 0 |

## Missed sites (no mutant generated)

- `src/EdgeCases.Core/Operators.fs:20`: `let sumMoney (xs: Money list) = List.fold (+) Money.Zero xs`
- `src/EdgeCases.Core/Objects.fs:59`: `| :? CaseInsensitive as o -> System.String.Equals(this.Value, o.Value, System.StringComparison.OrdinalIgnoreCase)`
- `src/EdgeCases.Core/Objects.fs:63`: `this.Value.ToUpperInvariant().GetHashCode()`
- `src/EdgeCases.Core/Loops.fs:37`: `result <- result + string chars.[i]`
- `src/EdgeCases.Core/Expressions.fs:49`: `| None -> return -1`
- `src/EdgeCases.Core/Patterns.fs:39`: `| _ -> string n`
- `src/EdgeCases.Core/Patterns.fs:50`: `| [ x ] -> sprintf "one: %d" x`
- `src/EdgeCases.Core/Patterns.fs:52`: `| [ x; y ] -> sprintf "two: %d,%d" x y`
- `src/EdgeCases.Core/Patterns.fs:59`: `| _ -> 0`
- `src/EdgeCases.Core/Properties.fs:8`: `smaller @ [ x ] @ larger`
- `src/EdgeCases.Core/Properties.fs:15`: `| [] -> acc`
- `src/EdgeCases.Core/Properties.fs:16`: `| h :: t -> go (h :: acc) t`
- `src/EdgeCases.Sig/Text.fs:6`: `let parts = s.Split(' ', StringSplitOptions.RemoveEmptyEntries)`

## Mutants on unmarked lines (not scored)

- `src/EdgeCases.Core/Expressions.fs:54` (Unmarked, kind `result`, status `nocover`): Result: `Ok x` -> `Error(Unchecked.defaultof<_>)`
- `src/EdgeCases.Core/Expressions.fs:71` (Unmarked, kind `string`, status `killed`): String: `"width"` -> `""`
- `src/EdgeCases.Core/Expressions.fs:72` (Unmarked, kind `string`, status `killed`): String: `"height"` -> `""`
- `src/EdgeCases.Core/Layout.fs:10` (Unmarked, kind `modulefn`, status `killed`): ModuleFunction: `List.sum` -> `List.max`
- `src/EdgeCases.Core/Loops.fs:34` (Unmarked, kind `string`, status `killed`): String: `""` -> `"Instar was here"`
- `src/EdgeCases.Core/OptionResult.fs:31` (Unmarked, kind `result`, status `killed`): Result: `Ok []` -> `Error(Unchecked.defaultof<_>)`
