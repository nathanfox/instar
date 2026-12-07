# Mutation tool scorecard

- **Source:** `EdgeCases`
- **Report:** `EdgeCases.Tests.Expecto.warm.json, EdgeCases.Tests.FsCheck.warm.json, EdgeCases.Tests.MSTest.warm.json, EdgeCases.Tests.NUnit.warm.json, EdgeCases.Tests.XunitV3.warm.json`
- **Generated:** 2026-12-07 16:08

## Summary

| Metric | Count |
|---|---|
| Marked sites | 170 |
| Sites that should get a mutant | 162 |
| ...of which got none (missed sites) | 29 |
| Mutants reported | 271 |
| Correct verdicts | 217 |
| Equivalent mutants (survived, as expected) | 11 |
| False kills | 0 |
| False survivors | 4 |
| Killed where no-coverage or a drop was expected | 1 |
| Other wrong verdicts | 0 |
| Reported no-coverage, but tests run it | 0 |
| Other unexpected no-coverage | 0 |
| Mutants where none were expected | 0 |
| Dropped (compile error) where a run was expected | 0 |
| Mutants in .fsi files | 0 |
| Mutants on unmarked lines | 38 |

## By file

| File | Sites | Missed | Mutants | Correct | Equiv | False kill | False survivor | Wrong no-cover | Unexpected | Unmarked |
|---|---|---|---|---|---|---|---|---|---|---|
| src/EdgeCases.Core/Arithmetic.fs | 8 | 0 | 11 | 9 | 2 | 0 | 0 | 0 | 0 | 0 |
| src/EdgeCases.Core/Collections.fs | 13 | 2 | 19 | 18 | 1 | 0 | 0 | 0 | 0 | 0 |
| src/EdgeCases.Core/Constants.fs | 16 | 2 | 23 | 11 | 0 | 0 | 0 | 0 | 0 | 12 |
| src/EdgeCases.Core/CrossInline.fs | 1 | 0 | 1 | 1 | 0 | 0 | 0 | 0 | 0 | 0 |
| src/EdgeCases.Core/Expressions.fs | 18 | 4 | 36 | 24 | 2 | 0 | 1 | 0 | 0 | 9 |
| src/EdgeCases.Core/Init.fs | 4 | 1 | 8 | 7 | 0 | 0 | 1 | 0 | 0 | 0 |
| src/EdgeCases.Core/Layout.fs | 13 | 1 | 22 | 22 | 0 | 0 | 0 | 0 | 0 | 0 |
| src/EdgeCases.Core/Loops.fs | 9 | 1 | 25 | 17 | 1 | 0 | 1 | 0 | 0 | 6 |
| src/EdgeCases.Core/Objects.fs | 14 | 2 | 18 | 15 | 1 | 0 | 1 | 0 | 0 | 1 |
| src/EdgeCases.Core/Operators.fs | 13 | 2 | 15 | 14 | 0 | 0 | 0 | 0 | 1 | 0 |
| src/EdgeCases.Core/OptionResult.fs | 14 | 5 | 16 | 12 | 0 | 0 | 0 | 0 | 0 | 4 |
| src/EdgeCases.Core/Patterns.fs | 26 | 4 | 57 | 51 | 1 | 0 | 0 | 0 | 0 | 5 |
| src/EdgeCases.Core/Properties.fs | 5 | 3 | 4 | 2 | 1 | 0 | 0 | 0 | 0 | 1 |
| src/EdgeCases.Core/Rare.fs | 5 | 0 | 3 | 3 | 0 | 0 | 0 | 0 | 0 | 0 |
| src/EdgeCases.Inline/Helpers.fs | 4 | 1 | 7 | 5 | 2 | 0 | 0 | 0 | 0 | 0 |
| src/EdgeCases.Multi/Platform.fs | 3 | 0 | 2 | 2 | 0 | 0 | 0 | 0 | 0 | 0 |
| src/EdgeCases.Sig/Text.fs | 4 | 1 | 4 | 4 | 0 | 0 | 0 | 0 | 0 | 0 |

## Wrong verdicts

- `src/EdgeCases.Core/Expressions.fs:15` (FalseSurvivor, kind `boundary`, status `survived`): GreaterOrEqualToGreater: `[ for i in 1..n -> i * i ]` -> `[ for i in 1..n -> i * i ] //@ *=killed`
- `src/EdgeCases.Core/Init.fs:8` (FalseSurvivor, kind `arith`, status `survived`): Arithmetic add->sub: `i * i` -> `i * i |] //@ *=killed`
- `src/EdgeCases.Core/Loops.fs:36` (FalseSurvivor, kind `boundary`, status `survived`): GreaterToGreaterOrEqual: `for` -> `for i = chars.Length - 1 downto 0 do //@ *=killed`
- `src/EdgeCases.Core/Objects.fs:50` (FalseSurvivor, kind `modulefn`, status `survived`): modulefn Math.Abs removed: `abs p.X + abs p.Y` -> `abs p.X + abs p.Y //@ *=killed`
- `src/EdgeCases.Core/Operators.fs:27` (UnexpectedKill, kind `arith`, status `killed`): Arithmetic mul->div: `w * h` -> `w * h //@ *=dropped`

## Missed sites (no mutant generated)

- `src/EdgeCases.Inline/Helpers.fs:7`: `let inline square (x: ^T) = x * x`
- `src/EdgeCases.Core/OptionResult.fs:7`: `| _ -> None`
- `src/EdgeCases.Core/OptionResult.fs:28`: `| Ok ys, Ok y -> Ok(y :: ys)`
- `src/EdgeCases.Core/OptionResult.fs:29`: `| Error e, _ -> Error e`
- `src/EdgeCases.Core/OptionResult.fs:30`: `| _, Error e -> Error e)`
- `src/EdgeCases.Core/OptionResult.fs:32`: `|> Result.map List.rev`
- `src/EdgeCases.Core/Init.fs:13`: `let defaultLimit = 10 * 5`
- `src/EdgeCases.Core/Operators.fs:7`: `let inline addGeneric (a: ^T) (b: ^T) : ^T = a + b`
- `src/EdgeCases.Core/Operators.fs:20`: `let sumMoney (xs: Money list) = List.fold (+) Money.Zero xs`
- `src/EdgeCases.Core/Objects.fs:59`: `| :? CaseInsensitive as o -> System.String.Equals(this.Value, o.Value, System.StringComparison.OrdinalIgnoreCase)`
- `src/EdgeCases.Core/Objects.fs:60`: `| _ -> false`
- `src/EdgeCases.Core/Loops.fs:37`: `result <- result + string chars.[i]`
- `src/EdgeCases.Core/Collections.fs:23`: `let countWhere (pred: int -> bool) (xs: int list) = xs |> Seq.filter pred |> Seq.length`
- `src/EdgeCases.Core/Collections.fs:24`: `let total (xs: float array) = Array.sum xs`
- `src/EdgeCases.Core/Layout.fs:18`: `let verbatimPath = @"C:\data\file.txt"`
- `src/EdgeCases.Core/Constants.fs:24`: `| Greeting -> true`
- `src/EdgeCases.Core/Constants.fs:25`: `| _ -> false`
- `src/EdgeCases.Core/Expressions.fs:49`: `| None -> return -1`
- `src/EdgeCases.Core/Expressions.fs:59`: `| Ok x, Ok y -> Ok(x, y)`
- `src/EdgeCases.Core/Expressions.fs:60`: `| Error e1, Error e2 -> Error(e1 @ e2)`
- `src/EdgeCases.Core/Expressions.fs:62`: `| _, Error e -> Error e`
- `src/EdgeCases.Core/Patterns.fs:32`: `None`
- `src/EdgeCases.Core/Patterns.fs:39`: `| _ -> string n`
- `src/EdgeCases.Core/Patterns.fs:44`: `| _ -> None`
- `src/EdgeCases.Core/Patterns.fs:59`: `| _ -> 0`
- `src/EdgeCases.Core/Properties.fs:8`: `smaller @ [ x ] @ larger`
- `src/EdgeCases.Core/Properties.fs:15`: `| [] -> acc`
- `src/EdgeCases.Core/Properties.fs:16`: `| h :: t -> go (h :: acc) t`
- `src/EdgeCases.Sig/Text.fs:6`: `let parts = s.Split(' ', StringSplitOptions.RemoveEmptyEntries)`

## Mutants on unmarked lines (not scored)

- `src/EdgeCases.Core/Constants.fs:23` (Unmarked, kind `string`, status `killed`): String literal: `match s with` -> `match s with`
- `src/EdgeCases.Core/Constants.fs:23` (Unmarked, kind `negate`, status `killed`): EqualityToInequality: `match s with` -> `match s with`
- `src/EdgeCases.Core/Constants.fs:23` (Unmarked, kind `cond`, status `killed`): Negate condition (brfalse): `match s with` -> `match s with`
- `src/EdgeCases.Core/Constants.fs:28` (Unmarked, kind `arith`, status `killed`): Arithmetic sub->add: `match l with` -> `match l with`
- `src/EdgeCases.Core/Constants.fs:35` (Unmarked, kind `arith`, status `killed`): Arithmetic sub->add: `match c with` -> `match c with`
- `src/EdgeCases.Core/Constants.fs:35` (Unmarked, kind `arith`, status `killed`): Arithmetic sub->add: `match c with` -> `match c with`
- `src/EdgeCases.Core/Constants.fs:35` (Unmarked, kind `arith`, status `killed`): Arithmetic sub->add: `match c with` -> `match c with`
- `src/EdgeCases.Core/Constants.fs:35` (Unmarked, kind `arith`, status `killed`): Arithmetic sub->add: `match c with` -> `match c with`
- `src/EdgeCases.Core/Constants.fs:35` (Unmarked, kind `arith`, status `killed`): Arithmetic sub->add: `match c with` -> `match c with`
- `src/EdgeCases.Core/Constants.fs:35` (Unmarked, kind `arith`, status `killed`): Arithmetic sub->add: `match c with` -> `match c with`
- `src/EdgeCases.Core/Constants.fs:45` (Unmarked, kind `arith`, status `killed`): Arithmetic sub->add: `match code with` -> `match code with`
- `src/EdgeCases.Core/Constants.fs:45` (Unmarked, kind `arith`, status `killed`): Arithmetic sub->add: `match code with` -> `match code with`
- `src/EdgeCases.Core/Expressions.fs:9` (Unmarked, kind `cond`, status `killed`): Negate condition (brtrue): `in` -> `in 0..limit do`
- `src/EdgeCases.Core/Expressions.fs:19` (Unmarked, kind `cond`, status `killed`): Negate condition (brtrue): `in` -> `in xs do`
- `src/EdgeCases.Core/Expressions.fs:58` (Unmarked, kind `negate`, status `killed`): InequalityToEquality: `match a, b with` -> `match a, b with`
- `src/EdgeCases.Core/Expressions.fs:58` (Unmarked, kind `negate`, status `killed`): InequalityToEquality: `match a, b with` -> `match a, b with`
- `src/EdgeCases.Core/Expressions.fs:58` (Unmarked, kind `negate`, status `killed`): InequalityToEquality: `match a, b with` -> `match a, b with`
- `src/EdgeCases.Core/Expressions.fs:71` (Unmarked, kind `string`, status `killed`): String literal: `let!` -> `let! w' = requirePositive "width" w`
- `src/EdgeCases.Core/Expressions.fs:71` (Unmarked, kind `string`, status `killed`): String literal: `let!` -> `let! w' = requirePositive "width" w`
- `src/EdgeCases.Core/Expressions.fs:91` (Unmarked, kind `cond`, status `killed`): Negate condition (brfalse): `match tree with` -> `match tree with`
- `src/EdgeCases.Core/Expressions.fs:94` (Unmarked, kind `cond`, status `killed`): Negate condition (brtrue): `flatten l` -> `flatten l`
- `src/EdgeCases.Core/Loops.fs:15` (Unmarked, kind `modulefn`, status `killed`): modulefn Math.Abs removed: `let mutable rest = abs n` -> `let mutable rest = abs n`
- `src/EdgeCases.Core/Loops.fs:27` (Unmarked, kind `boundary`, status `survived`): LessToLessOrEqual: `for` -> `for i in 1..n do`
- `src/EdgeCases.Core/Loops.fs:27` (Unmarked, kind `negate`, status `killed`): LessToGreaterOrEqual: `for` -> `for i in 1..n do`
- `src/EdgeCases.Core/Loops.fs:27` (Unmarked, kind `arith`, status `killed`): Arithmetic add->sub: `in` -> `in 1..n do`
- `src/EdgeCases.Core/Loops.fs:27` (Unmarked, kind `negate`, status `killed`): InequalityToEquality: `in` -> `in 1..n do`
- `src/EdgeCases.Core/Loops.fs:34` (Unmarked, kind `string`, status `killed`): String literal: `let mutable result = ""` -> `let mutable result = ""`
- `src/EdgeCases.Core/Objects.fs:58` (Unmarked, kind `cond`, status `killed`): Negate condition (brfalse): `match other with` -> `match other with`
- `src/EdgeCases.Core/OptionResult.fs:5` (Unmarked, kind `cond`, status `killed`): Negate condition (brfalse): `match System.Int32.TryParse s with` -> `match System.Int32.TryParse s with`
- `src/EdgeCases.Core/OptionResult.fs:10` (Unmarked, kind `cond`, status `killed`): Negate condition (brtrue): `match tryParseInt s with` -> `match tryParseInt s with`
- `src/EdgeCases.Core/OptionResult.fs:27` (Unmarked, kind `negate`, status `killed`): InequalityToEquality: `match acc, r with` -> `match acc, r with`
- `src/EdgeCases.Core/OptionResult.fs:27` (Unmarked, kind `negate`, status `killed`): InequalityToEquality: `match acc, r with` -> `match acc, r with`
- `src/EdgeCases.Core/Patterns.fs:10` (Unmarked, kind `cond`, status `killed`): Negate condition (brtrue): `match shape with` -> `match shape with`
- `src/EdgeCases.Core/Patterns.fs:10` (Unmarked, kind `cond`, status `killed`): Negate condition (brtrue): `match shape with` -> `match shape with`
- `src/EdgeCases.Core/Patterns.fs:42` (Unmarked, kind `cond`, status `killed`): Negate condition (brfalse): `match n with` -> `match n with`
- `src/EdgeCases.Core/Patterns.fs:48` (Unmarked, kind `cond`, status `killed`): Negate condition (brfalse): `match xs with` -> `match xs with`
- `src/EdgeCases.Core/Patterns.fs:48` (Unmarked, kind `cond`, status `killed`): Negate condition (brfalse): `match xs with` -> `match xs with`
- `src/EdgeCases.Core/Properties.fs:14` (Unmarked, kind `cond`, status `killed`): Negate condition (brfalse): `match rest with` -> `match rest with`
