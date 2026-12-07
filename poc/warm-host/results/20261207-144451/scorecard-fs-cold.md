# Mutation tool scorecard

- **Source:** `EdgeCases`
- **Report:** `EdgeCases.Tests.Expecto.cold.json, EdgeCases.Tests.FsCheck.cold.json, EdgeCases.Tests.MSTest.cold.json, EdgeCases.Tests.NUnit.cold.json, EdgeCases.Tests.XunitV3.cold.json`
- **Generated:** 2026-12-07 14:46
- **Excluded from scoring:** `src/EdgeCases.Multi/Platform.fs`, `src/EdgeCases.Inline/Helpers.fs`, `src/EdgeCases.Core/OptionResult.fs`, `src/EdgeCases.Core/Operators.fs`, `src/EdgeCases.Core/Objects.fs`, `src/EdgeCases.Core/Collections.fs`, `src/EdgeCases.Core/CrossInline.fs`, `src/EdgeCases.Core/Layout.fs`, `src/EdgeCases.Core/Constants.fs`, `src/EdgeCases.Core/Expressions.fs`, `src/EdgeCases.Core/Rare.fs`, `src/EdgeCases.Core/Patterns.fs`, `src/EdgeCases.Core/Properties.fs`, `src/EdgeCases.Sig/Text.fs`

## Summary

| Metric | Count |
|---|---|
| Marked sites | 21 |
| Sites that should get a mutant | 21 |
| ...of which got none (missed sites) | 1 |
| Mutants reported | 29 |
| Correct verdicts | 26 |
| Equivalent mutants (survived, as expected) | 3 |
| False kills | 0 |
| False survivors | 0 |
| Reported no-coverage, but tests run it | 0 |
| Other unexpected no-coverage | 0 |
| Mutants where none were expected | 0 |
| Dropped (compile error) where a run was expected | 0 |
| Mutants in .fsi files | 0 |
| Mutants on unmarked lines | 0 |

## By file

| File | Sites | Missed | Mutants | Correct | Equiv | False kill | False survivor | Wrong no-cover | Unexpected | Unmarked |
|---|---|---|---|---|---|---|---|---|---|---|
| src/EdgeCases.Core/Arithmetic.fs | 8 | 0 | 11 | 9 | 2 | 0 | 0 | 0 | 0 | 0 |
| src/EdgeCases.Core/Init.fs | 4 | 0 | 5 | 5 | 0 | 0 | 0 | 0 | 0 | 0 |
| src/EdgeCases.Core/Loops.fs | 9 | 1 | 13 | 12 | 1 | 0 | 0 | 0 | 0 | 0 |

## Missed sites (no mutant generated)

- `src/EdgeCases.Core/Loops.fs:37`: `result <- result + string chars.[i]`
