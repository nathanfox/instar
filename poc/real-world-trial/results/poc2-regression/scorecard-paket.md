# Mutation tool scorecard

- **Source:** `EdgeCasesPaket`
- **Report:** `Inventory.Tests.NUnit.warm.json, Inventory.Tests.warm.json`
- **Generated:** 2026-12-08 05:49

## Summary

| Metric | Count |
|---|---|
| Marked sites | 3 |
| Sites that should get a mutant | 3 |
| ...of which got none (missed sites) | 0 |
| Mutants reported | 5 |
| Correct verdicts | 3 |
| Equivalent mutants (survived, as expected) | 1 |
| False kills | 0 |
| False survivors | 0 |
| Killed where no-coverage or a drop was expected | 0 |
| Other wrong verdicts | 0 |
| Reported no-coverage, but tests run it | 0 |
| Other unexpected no-coverage | 0 |
| Mutants where none were expected | 0 |
| Dropped (compile error) where a run was expected | 0 |
| Mutants in .fsi files | 0 |
| Mutants on unmarked lines | 1 |

## By file

| File | Sites | Missed | Mutants | Correct | Equiv | False kill | False survivor | Wrong no-cover | Unexpected | Unmarked |
|---|---|---|---|---|---|---|---|---|---|---|
| src/Inventory/Stock.fs | 3 | 0 | 5 | 3 | 1 | 0 | 0 | 0 | 0 | 1 |

## Mutants on unmarked lines (not scored)

- `src/Inventory/Stock.fs:13` (Unmarked, kind `modulefn`, status `killed`): ModuleFunction: `List.filter` -> `(fun _ xs -> xs)`
