# Mutation tool scorecard

- **Source:** `EdgeCasesCSharp`
- **Report:** `EdgeCases.Tests.CsCheck.warm.json, EdgeCases.Tests.MSTest.warm.json, EdgeCases.Tests.NUnit.warm.json, EdgeCases.Tests.TUnit.warm.json, EdgeCases.Tests.XunitV3.warm.json`
- **Generated:** 2026-12-07 16:09

## Summary

| Metric | Count |
|---|---|
| Marked sites | 147 |
| Sites that should get a mutant | 132 |
| ...of which got none (missed sites) | 22 |
| Mutants reported | 195 |
| Correct verdicts | 174 |
| Equivalent mutants (survived, as expected) | 7 |
| False kills | 1 |
| False survivors | 4 |
| Killed where no-coverage or a drop was expected | 0 |
| Other wrong verdicts | 0 |
| Reported no-coverage, but tests run it | 0 |
| Other unexpected no-coverage | 0 |
| Mutants where none were expected | 2 |
| Dropped (compile error) where a run was expected | 0 |
| Mutants in .fsi files | 0 |
| Mutants on unmarked lines | 7 |

## By file

| File | Sites | Missed | Mutants | Correct | Equiv | False kill | False survivor | Wrong no-cover | Unexpected | Unmarked |
|---|---|---|---|---|---|---|---|---|---|---|
| src/EdgeCases.Core/Arithmetic.cs | 8 | 1 | 11 | 9 | 2 | 0 | 0 | 0 | 0 | 0 |
| src/EdgeCases.Core/Async.cs | 11 | 7 | 10 | 9 | 0 | 0 | 0 | 0 | 0 | 1 |
| src/EdgeCases.Core/Constants.cs | 14 | 3 | 5 | 4 | 0 | 0 | 0 | 0 | 0 | 1 |
| src/EdgeCases.Core/Init.cs | 6 | 2 | 4 | 4 | 0 | 0 | 0 | 0 | 0 | 0 |
| src/EdgeCases.Core/Layout.cs | 14 | 5 | 21 | 19 | 0 | 0 | 2 | 0 | 0 | 0 |
| src/EdgeCases.Core/Linq.cs | 11 | 0 | 21 | 18 | 1 | 1 | 1 | 0 | 0 | 0 |
| src/EdgeCases.Core/Loops.cs | 14 | 1 | 23 | 22 | 1 | 0 | 0 | 0 | 0 | 0 |
| src/EdgeCases.Core/Nullability.cs | 8 | 0 | 12 | 12 | 0 | 0 | 0 | 0 | 0 | 0 |
| src/EdgeCases.Core/Objects.cs | 11 | 0 | 21 | 19 | 1 | 0 | 1 | 0 | 0 | 0 |
| src/EdgeCases.Core/Operators.cs | 14 | 0 | 19 | 17 | 0 | 0 | 0 | 0 | 0 | 2 |
| src/EdgeCases.Core/Patterns.cs | 13 | 1 | 26 | 22 | 0 | 0 | 0 | 0 | 1 | 3 |
| src/EdgeCases.Core/Properties.cs | 5 | 0 | 8 | 6 | 2 | 0 | 0 | 0 | 0 | 0 |
| src/EdgeCases.Core/Rare.cs | 10 | 1 | 6 | 5 | 0 | 0 | 0 | 0 | 1 | 0 |
| src/EdgeCases.Core/Tables.cs | 2 | 1 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| src/EdgeCases.Inline/Helpers.cs | 3 | 0 | 6 | 6 | 0 | 0 | 0 | 0 | 0 | 0 |
| src/EdgeCases.Multi/Platform.cs | 3 | 0 | 2 | 2 | 0 | 0 | 0 | 0 | 0 | 0 |

## Wrong verdicts

- `src/EdgeCases.Core/Layout.cs:7` (FalseSurvivor, kind `modulefn`, status `survived`): modulefn Enumerable.OrderByDescending->OrderBy: `xs.Where(x => x % 2 == 1) //@ *=killed` -> `xs.Where(x => x % 2 == 1) //@ *=killed`
- `src/EdgeCases.Core/Layout.cs:24` (FalseSurvivor, kind `boundary`, status `survived`): GreaterOrEqualToGreater: `score >= 90 ? "A" //@ *=killed` -> `score >= 90 ? "A" //@ *=killed`
- `src/EdgeCases.Core/Linq.cs:13` (FalseKill, kind `modulefn`, status `killed`): modulefn Enumerable.First->Last: `xs.First()` -> `xs.First(); //@ modulefn=survived; *=killed`
- `src/EdgeCases.Core/Linq.cs:20` (FalseSurvivor, kind `negate`, status `survived`): GreaterToLessOrEqual: `w.Length > 3` -> `w.Length > 3); //@ modulefn=dropped|killed; *=killed`
- `src/EdgeCases.Core/Objects.cs:52` (FalseSurvivor, kind `modulefn`, status `survived`): modulefn Math.Abs removed: `Math.Abs(x) + Math.Abs(y)` -> `Math.Abs(x) + Math.Abs(y); //@ *=killed`

## Mutants where none were expected

- `src/EdgeCases.Core/Patterns.cs:32` (UnexpectedMutant, kind `cond`, status `nocover`): Negate condition (brtrue): `x` -> `x, //@ *=none`
- `src/EdgeCases.Core/Rare.cs:27` (UnexpectedMutant, kind `string`, status `killed`): String literal: `nameof(Rare).Length` -> `nameof(Rare).Length; //@ *=none`

## Missed sites (no mutant generated)

- `src/EdgeCases.Core/Layout.cs:9`: `.OrderByDescending(x => x)`
- `src/EdgeCases.Core/Layout.cs:10`: `.Sum();`
- `src/EdgeCases.Core/Layout.cs:25`: `: score >= 80 ? "B"`
- `src/EdgeCases.Core/Layout.cs:26`: `: score >= 70 ? "C"`
- `src/EdgeCases.Core/Layout.cs:27`: `: "F";`
- `src/EdgeCases.Core/Constants.cs:29`: `return 1;`
- `src/EdgeCases.Core/Constants.cs:31`: `return 2;`
- `src/EdgeCases.Core/Constants.cs:33`: `return 0;`
- `src/EdgeCases.Core/Rare.cs:22`: `static int Twice(int v) => v * 2;`
- `src/EdgeCases.Core/Arithmetic.cs:19`: `: n > hi ? hi`
- `src/EdgeCases.Core/Patterns.cs:31`: `[] => -1,`
- `src/EdgeCases.Core/Async.cs:11`: `await Task.Yield();`
- `src/EdgeCases.Core/Async.cs:18`: `return results.Sum();`
- `src/EdgeCases.Core/Async.cs:24`: `yield return i;`
- `src/EdgeCases.Core/Async.cs:32`: `yield return x;`
- `src/EdgeCases.Core/Async.cs:41`: `await Task.Yield();`
- `src/EdgeCases.Core/Async.cs:42`: `yield return i;`
- `src/EdgeCases.Core/Async.cs:49`: `return (await reader.ReadToEndAsync()).Trim();`
- `src/EdgeCases.Core/Init.cs:18`: `StartCount = 10 * 3;`
- `src/EdgeCases.Core/Init.cs:21`: `private static int ComputeThreshold() => 40 + 2;`
- `src/EdgeCases.Core/Loops.cs:41`: `return -1;`
- `src/EdgeCases.Core/Tables.cs:9`: `public static int SumPrimes() => Primes.Sum();`

## Mutants on unmarked lines (not scored)

- `src/EdgeCases.Core/Async.cs:29` (Unmarked, kind `cond`, status `killed`): Negate condition (brtrue): `in` -> `in xs)`
- `src/EdgeCases.Core/Constants.cs:17` (Unmarked, kind `cond`, status `survived`): Negate condition (brtrue): `level switch` -> `level switch`
- `src/EdgeCases.Core/Operators.cs:28` (Unmarked, kind `boundary`, status `killed`): LessToLessOrEqual: `in` -> `in xs)`
- `src/EdgeCases.Core/Operators.cs:28` (Unmarked, kind `negate`, status `killed`): LessToGreaterOrEqual: `in` -> `in xs)`
- `src/EdgeCases.Core/Patterns.cs:9` (Unmarked, kind `cond`, status `survived`): Negate condition (brtrue): `n switch` -> `n switch`
- `src/EdgeCases.Core/Patterns.cs:20` (Unmarked, kind `cond`, status `survived`): Negate condition (brtrue): `o switch` -> `o switch`
- `src/EdgeCases.Core/Patterns.cs:29` (Unmarked, kind `cond`, status `survived`): Negate condition (brtrue): `xs switch` -> `xs switch`
