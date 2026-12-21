# Counterexamples

Written by `counterexamples.fsx` (M4 T1): each benchmark survivor whose "for any input" truth is not_equivalent, with its counterexample evaluated in fresh processes on the original code and on the mutant.

| Entry | Mutant | Truth as marked | Counterexample | Original | Mutant | Outcome |
| --- | --- | --- | --- | --- | --- | --- |
| `EdgeCases#8` | src/EdgeCases.Core/Arithmetic.fs:14, Comparison, `<` → `<=` | equivalent | `clamp 5 3 5` | `3` | `5` | differs |
| `EdgeCases#13` | src/EdgeCases.Core/Collections.fs:5, Comparison, `>` → `>=` | not_equivalent | `bigOnes [ 100 ]` | `[]` | `[100]` | differs |
| `EdgeCases#31` | src/EdgeCases.Core/Collections.fs:21, ModuleFunction, `List.tryFind` → `List.tryFindBack` | equivalent | `findById 1 [ (1, "a"); (1, "b") ]` | `Some (1, "a")` | `Some (1, "b")` | differs |
| `EdgeCases#58` | src/EdgeCases.Core/Expressions.fs:20, Comparison, `>` → `>=` | not_equivalent | `bigOnly [ 10 ]` | `[]` | `[10]` | differs |
| `EdgeCases#90` | src/EdgeCases.Core/Init.fs:8, Numeric, `10` → `11` | not_equivalent | `squareOf 11` | `raises IndexOutOfRangeException` | `121` | differs |
| `EdgeCases#95` | src/EdgeCases.Core/Init.fs:17, Numeric, `0` → `1` | not_equivalent | `nextId ()` | `1` | `2` | differs |
| `EdgeCases#117` | src/EdgeCases.Core/Layout.fs:24, Comparison, `>=` → `>` | not_equivalent | `grade 70` | `"C"` | `"D"` | differs |
| `EdgeCases#155` | src/EdgeCases.Core/Objects.fs:35, Comparison, `>` → `>=` | not_equivalent | `(let a = Account 10m in (try a.Withdraw 10m; string a.Balance with Failure msg -> "failwith " + msg))` | `"0"` | `"failwith insufficient funds"` | differs |
| `EdgeCases#157` | src/EdgeCases.Core/Objects.fs:36, String, `"insufficient funds"` → `""` | not_equivalent | `(try Account(0m).Withdraw 1m; "" with Failure msg -> "failwith " + msg)` | `"failwith insufficient funds"` | `"failwith "` | differs |
| `EdgeCases#165` | src/EdgeCases.Core/Objects.fs:63, StringMethod, `this.Value.ToUpperInvariant()` → `this.Value.ToLowerInvariant()` | equivalent | `{ CaseInsensitive.Value = "a" }.GetHashCode() = "A".GetHashCode()` | `true` | `false` | differs |
| `EdgeCases#204` | src/EdgeCases.Core/OptionResult.fs:24, Comparison, `>=` → `>` | not_equivalent | `validateAll [ 0 ]` | `Ok [0]` | `Error 0` | differs |
| `EdgeCases#246` | src/EdgeCases.Core/Patterns.fs:30, Arithmetic, `/` → `*` | not_equivalent | `(\|DivisibleBy\|_\|) 3 6` | `Some 2` | `Some 18` | differs |
| `EdgeCases#269` | src/EdgeCases.Core/Properties.fs:7, Comparison, `<` → `<=` | equivalent | `insertSorted 1 [ 1; 0 ]` | `[0; 1; 1]` | `[1; 0; 1]` | differs |
| `EdgeCases#283` | src/EdgeCases.Inline/Helpers.fs:11, Comparison, `<` → `<=` | equivalent | `1.0 / clampTo 0.0 1.0 -0.0` | `-infinity` | `infinity` | differs |
| `EdgeCases#285` | src/EdgeCases.Inline/Helpers.fs:12, Comparison, `>` → `>=` | equivalent | `1.0 / clampTo -1.0 0.0 -0.0` | `-infinity` | `infinity` | differs |
| `EdgeCasesPaket#1` | src/Inventory/Stock.fs:8, Comparison, `<=` → `<` | not_equivalent | `needsReorder { Sku = "a"; OnHand = 5; Reorder = 5 }` | `true` | `false` | differs |
| `EdgeCasesCSharp:src/EdgeCases.Core/Arithmetic.cs:18:9` | src/EdgeCases.Core/Arithmetic.cs:18, Equality mutation, `n < lo` → `n <= lo` | equivalent | `Arithmetic.Clamp(5, 3, 5)` | `3` | `5` | differs |
| `EdgeCasesCSharp:src/EdgeCases.Core/Async.cs:11:9` | src/EdgeCases.Core/Async.cs:11, Statement mutation, `await Task.Yield();` → `;` | equivalent | `Async.DoubleAsync(1).IsCompleted` | `false` | `true` | differs |
| `EdgeCasesCSharp:src/EdgeCases.Core/Async.cs:39:28` | src/EdgeCases.Core/Async.cs:39, Equality mutation, `i > 0` → `i >= 0` | not_equivalent | `Async.CountdownAsync(1).ToBlockingEnumerable().ToArray()` | `[1]` | `[1, 0]` | differs |
| `EdgeCasesCSharp:src/EdgeCases.Core/Async.cs:41:13` | src/EdgeCases.Core/Async.cs:41, Statement mutation, `await Task.Yield();` → `;` | equivalent | `Async.CountdownAsync(1).GetAsyncEnumerator().MoveNextAsync().IsCompleted` | `false` | `true` | differs |
| `EdgeCasesCSharp:src/EdgeCases.Core/Init.cs:24:49` | src/EdgeCases.Core/Init.cs:24, Equality mutation, `x > Threshold` → `x >= Threshold` | not_equivalent | `Init.AboveThreshold(Init.Threshold)` | `false` | `true` | differs |
| `EdgeCasesCSharp:src/EdgeCases.Core/Layout.cs:7:9` | src/EdgeCases.Core/Layout.cs:7, Linq method mutation (OrderByDescending() to OrderBy()), `xs.Where(x => x % 2 == 1) //@ *=killed` → `xs.Where(x => x % 2 == 1) //@ *=killed` | equivalent | `Layout.OddTensTotal(new[] { 214748363, 214748363, 214748365 })` | `raises OverflowException` | `2147483614` | differs |
| `EdgeCasesCSharp:src/EdgeCases.Core/Layout.cs:26:11` | src/EdgeCases.Core/Layout.cs:26, Equality mutation, `score >= 70` → `score > 70` | not_equivalent | `Layout.Grade(70)` | `"C"` | `"F"` | differs |
| `EdgeCasesCSharp:src/EdgeCases.Core/Linq.cs:13:46` | src/EdgeCases.Core/Linq.cs:13, Linq method mutation (First() to FirstOrDefault()), `xs.First` → `xs.FirstOrDefault` | not_equivalent | `Linq.FirstItem(new int[0])` | `raises InvalidOperationException` | `0` | differs |
| `EdgeCasesCSharp:src/EdgeCases.Core/Linq.cs:17:56` | src/EdgeCases.Core/Linq.cs:17, Linq method mutation (OrderBy() to OrderByDescending()), `xs.Distinct().OrderBy` → `xs.Distinct().OrderByDescending` | equivalent | `Linq.SumOfDistinctSorted(new[] { int.MaxValue, 1, -1 })` | `2147483647` | `raises OverflowException` | differs |
| `EdgeCasesCSharp:src/EdgeCases.Core/Nullability.cs:19:75` | src/EdgeCases.Core/Nullability.cs:19, String mutation, `"bad input"` → `""` | not_equivalent | `Nullability.Parse("x").Error` | `"bad input"` | `""` | differs |
| `EdgeCasesCSharp:src/EdgeCases.Core/Objects.cs:14:42` | src/EdgeCases.Core/Objects.cs:14, String mutation, `$"Rect {width}x{height}"` → `$""` | not_equivalent | `new Rect(2, 3).ToString()` | `"Rect 2x3"` | `""` | differs |
| `EdgeCasesCSharp:src/EdgeCases.Core/Objects.cs:60:68` | src/EdgeCases.Core/Objects.cs:60, Equality mutation, `Math.Abs(Celsius - other.Celsius) < 0.01` → `Math.Abs(Celsius - other.Celsius) <= 0.01` | not_equivalent | `new Temperature(0.01).Equals(new Temperature(0.0))` | `false` | `true` | differs |
| `EdgeCasesCSharp:src/EdgeCases.Core/Operators.cs:19:51` | src/EdgeCases.Core/Operators.cs:19, Remove checked expression, `checked(a + b)` → `a + b` | not_equivalent | `Operators.CheckedAdd(int.MaxValue, 1)` | `raises OverflowException` | `-2147483648` | differs |
| `EdgeCasesCSharp:src/EdgeCases.Core/Patterns.cs:22:20` | src/EdgeCases.Core/Patterns.cs:22, Equality mutation, `i > 100` → `i >= 100` | not_equivalent | `Patterns.Shape(100)` | `"int"` | `"big int"` | differs |
| `EdgeCasesCSharp:src/EdgeCases.Inline/Helpers.cs:16:58` | src/EdgeCases.Inline/Helpers.cs:16, Equality mutation, `x >= lo` → `x > lo` | not_equivalent | `Helpers.InRange(1, 1, 100)` | `true` | `false` | differs |
| `EdgeCasesCSharp:src/EdgeCases.Inline/Helpers.cs:16:69` | src/EdgeCases.Inline/Helpers.cs:16, Equality mutation, `x <= hi` → `x < hi` | not_equivalent | `Helpers.InRange(100, 1, 100)` | `true` | `false` | differs |
