# Mutation tool scorecard

- **Source:** `EdgeCasesCSharp`
- **Report:** `EdgeCases.Tests.CsCheck.warm.json, EdgeCases.Tests.MSTest.warm.json, EdgeCases.Tests.NUnit.warm.json, EdgeCases.Tests.TUnit.warm.json, EdgeCases.Tests.XunitV3.warm.json`
- **Generated:** 2026-12-07 14:46
- **Excluded from scoring:** `src/EdgeCases.Multi/Platform.cs`, `src/EdgeCases.Inline/Helpers.cs`, `src/EdgeCases.Core/Nullability.cs`, `src/EdgeCases.Core/Layout.cs`, `src/EdgeCases.Core/Constants.cs`, `src/EdgeCases.Core/Rare.cs`, `src/EdgeCases.Core/Patterns.cs`, `src/EdgeCases.Core/Properties.cs`, `src/EdgeCases.Core/Async.cs`, `src/EdgeCases.Core/Objects.cs`, `src/EdgeCases.Core/Operators.cs`, `src/EdgeCases.Core/Init.cs`, `src/EdgeCases.Core/Linq.cs`, `src/EdgeCases.Core/Loops.cs`, `src/EdgeCases.Core/Tables.cs`

## Summary

| Metric | Count |
|---|---|
| Marked sites | 8 |
| Sites that should get a mutant | 8 |
| ...of which got none (missed sites) | 0 |
| Mutants reported | 11 |
| Correct verdicts | 9 |
| Equivalent mutants (survived, as expected) | 2 |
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
| src/EdgeCases.Core/Arithmetic.cs | 8 | 0 | 11 | 9 | 2 | 0 | 0 | 0 | 0 | 0 |
