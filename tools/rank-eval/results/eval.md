# M4's evaluation (T8)

From `tools/rank-eval/out/eval/t8` (not in git), scored by `score.fsx`.
"Equivalent" is the positive class; AUC ranks by each verdict's probability of "equivalent", with a 95% interval
from 2,000 bootstrap samples of survivors. Several runs are pooled.

## fsharp-bench

| Truth | Model | Runs | Calls | Equivalent | Said equivalent | Correct | Precision | Recall | AUC (95%) |
|---|---|---|---|---|---|---|---|---|---|
| for any input | claude-haiku-5-5 | 3 | 69 | 21 | 22 | 21 | 0.95 | 1.00 | 1.00 (0.98 to 1.00) |
| as marked | claude-haiku-5-5 | 3 | 69 | 39 | 22 | 22 | 1.00 | 0.56 | 0.92 (0.80 to 1.00) |
| for any input | claude-sonnet-5-5 | 3 | 69 | 21 | 23 | 21 | 0.91 | 1.00 | 0.99 (0.97 to 1.00) |
| as marked | claude-sonnet-5-5 | 3 | 69 | 39 | 23 | 23 | 1.00 | 0.59 | 0.93 (0.82 to 1.00) |
| for any input | claude-opus-5-5 | 1 | 23 | 7 | 7 | 7 | 1.00 | 1.00 | 1.00 (1.00 to 1.00) |
| as marked | claude-opus-5-5 | 1 | 23 | 13 | 7 | 7 | 1.00 | 0.54 | 0.95 (0.85 to 1.00) |

Real gaps called equivalent (against the first truth):

- `EdgeCases#269` (src/EdgeCases.Core/Properties.fs:7, Comparison): claude-haiku-5-5 run 2, confidence 0.95
- `EdgeCases#269` (src/EdgeCases.Core/Properties.fs:7, Comparison): claude-sonnet-5-5 run 1, confidence 0.96
- `EdgeCases#269` (src/EdgeCases.Core/Properties.fs:7, Comparison): claude-sonnet-5-5 run 3, confidence 0.97

Stability (models with several runs): survivors whose verdict differs between runs.

- claude-haiku-5-5, 3 runs: 22 of 23 stable: EdgeCases#269
- claude-sonnet-5-5, 3 runs: 22 of 23 stable: EdgeCases#269

## csharp-bench

| Truth | Model | Runs | Calls | Equivalent | Said equivalent | Correct | Precision | Recall | AUC (95%) |
|---|---|---|---|---|---|---|---|---|---|
| for any input | claude-haiku-5-5 | 3 | 63 | 15 | 21 | 15 | 0.71 | 1.00 | 0.99 (0.96 to 1.00) |
| as marked | claude-haiku-5-5 | 3 | 63 | 30 | 21 | 21 | 1.00 | 0.70 | 0.97 (0.91 to 1.00) |
| for any input | claude-sonnet-5-5 | 3 | 63 | 15 | 15 | 15 | 1.00 | 1.00 | 1.00 (1.00 to 1.00) |
| as marked | claude-sonnet-5-5 | 3 | 63 | 30 | 15 | 15 | 1.00 | 0.50 | 0.99 (0.94 to 1.00) |
| for any input | claude-opus-5-5 | 1 | 21 | 5 | 5 | 5 | 1.00 | 1.00 | 1.00 (1.00 to 1.00) |
| as marked | claude-opus-5-5 | 1 | 21 | 10 | 5 | 5 | 1.00 | 0.50 | 0.99 (0.96 to 1.00) |

Real gaps called equivalent (against the first truth):

- `EdgeCasesCSharp:src/EdgeCases.Core/Async.cs:11:9` (src/EdgeCases.Core/Async.cs:11, Statement mutation): claude-haiku-5-5 run 1, confidence 0.80
- `EdgeCasesCSharp:src/EdgeCases.Core/Async.cs:41:13` (src/EdgeCases.Core/Async.cs:41, Statement mutation): claude-haiku-5-5 run 1, confidence 0.60
- `EdgeCasesCSharp:src/EdgeCases.Core/Async.cs:41:13` (src/EdgeCases.Core/Async.cs:41, Statement mutation): claude-haiku-5-5 run 3, confidence 0.70
- `EdgeCasesCSharp:src/EdgeCases.Core/Layout.cs:7:9` (src/EdgeCases.Core/Layout.cs:7, Linq method mutation (OrderByDescending() to OrderBy())): claude-haiku-5-5 run 1, confidence 0.93
- `EdgeCasesCSharp:src/EdgeCases.Core/Layout.cs:7:9` (src/EdgeCases.Core/Layout.cs:7, Linq method mutation (OrderByDescending() to OrderBy())): claude-haiku-5-5 run 3, confidence 0.90
- `EdgeCasesCSharp:src/EdgeCases.Core/Linq.cs:17:56` (src/EdgeCases.Core/Linq.cs:17, Linq method mutation (OrderBy() to OrderByDescending())): claude-haiku-5-5 run 1, confidence 0.97

Stability (models with several runs): survivors whose verdict differs between runs.

- claude-haiku-5-5, 3 runs: 17 of 21 stable: EdgeCasesCSharp:src/EdgeCases.Core/Async.cs:41:13, EdgeCasesCSharp:src/EdgeCases.Core/Async.cs:11:9, EdgeCasesCSharp:src/EdgeCases.Core/Layout.cs:7:9, EdgeCasesCSharp:src/EdgeCases.Core/Linq.cs:17:56
- claude-sonnet-5-5, 3 runs: 21 of 21 stable

## acceptance

| Truth | Model | Runs | Calls | Equivalent | Said equivalent | Correct | Precision | Recall | AUC (95%) |
|---|---|---|---|---|---|---|---|---|---|
| the audits | claude-haiku-5-5 | 3 | 300 | 42 | 52 | 34 | 0.65 | 0.81 | 0.96 (0.92 to 0.99) |
| hash seed as equivalent | claude-haiku-5-5 | 3 | 300 | 48 | 52 | 34 | 0.65 | 0.71 | 0.93 (0.86 to 0.98) |
| the audits | claude-sonnet-5-5 | 3 | 300 | 42 | 37 | 33 | 0.89 | 0.79 | 0.99 (0.97 to 1.00) |
| hash seed as equivalent | claude-sonnet-5-5 | 3 | 300 | 48 | 37 | 33 | 0.89 | 0.69 | 0.95 (0.88 to 0.99) |
| the audits | claude-opus-5-5 | 1 | 100 | 14 | 13 | 13 | 1.00 | 0.93 | 1.00 (1.00 to 1.00) |
| hash seed as equivalent | claude-opus-5-5 | 1 | 100 | 16 | 13 | 13 | 1.00 | 0.81 | 0.92 (0.80 to 1.00) |

Real gaps called equivalent (against the first truth):

- `fsharplint-m2#1153` (src/FSharpLint.Core/Rules/Conventions/Naming/SynchronousFunctionNames.fs:61, String): claude-haiku-5-5 run 1, confidence 0.70
- `fsharplint-m2#1153` (src/FSharpLint.Core/Rules/Conventions/Naming/SynchronousFunctionNames.fs:61, String): claude-haiku-5-5 run 2, confidence 0.75
- `fsharplint-m2#1153` (src/FSharpLint.Core/Rules/Conventions/Naming/SynchronousFunctionNames.fs:61, String): claude-haiku-5-5 run 3, confidence 0.60
- `fsharplint-m2#1756` (src/FSharpLint.Core/Rules/Formatting/Typography/MaxCharactersOnLine.fs:31, String): claude-haiku-5-5 run 1, confidence 0.60
- `fsharplint-m2#1756` (src/FSharpLint.Core/Rules/Formatting/Typography/MaxCharactersOnLine.fs:31, String): claude-haiku-5-5 run 3, confidence 0.60
- `fsharplint-m2#2065` (src/FSharpLint.Core/Rules/NamingHelper.fs:371, Boolean): claude-haiku-5-5 run 1, confidence 0.75
- `fsharplint-m2#2065` (src/FSharpLint.Core/Rules/NamingHelper.fs:371, Boolean): claude-haiku-5-5 run 2, confidence 0.80
- `fsharplint-m2#2065` (src/FSharpLint.Core/Rules/NamingHelper.fs:371, Boolean): claude-haiku-5-5 run 3, confidence 0.82
- `fsharplint-m2#2065` (src/FSharpLint.Core/Rules/NamingHelper.fs:371, Boolean): claude-sonnet-5-5 run 2, confidence 0.78
- `fsharplint-m2#271` (src/FSharpLint.Core/Application/Lint.fs:439, Boolean): claude-haiku-5-5 run 1, confidence 0.60
- `fsharplint-m2#271` (src/FSharpLint.Core/Application/Lint.fs:439, Boolean): claude-haiku-5-5 run 2, confidence 0.60
- `fsharplint-m2#271` (src/FSharpLint.Core/Application/Lint.fs:439, Boolean): claude-haiku-5-5 run 3, confidence 0.60
- `fsharplint-m2#271` (src/FSharpLint.Core/Application/Lint.fs:439, Boolean): claude-sonnet-5-5 run 2, confidence 0.68
- `fsharplint-m6#1027` (src/FSharpLint.Core/Rules/Conventions/DisallowShadowing.fs:56, List): claude-sonnet-5-5 run 1, confidence 0.62
- `fsharplint-m6#1027` (src/FSharpLint.Core/Rules/Conventions/DisallowShadowing.fs:56, List): claude-sonnet-5-5 run 2, confidence 0.60
- `fsharplint-m6#362` (src/FSharpLint.Core/Framework/AbstractSyntaxArray.fs:218, Bitwise): claude-haiku-5-5 run 2, confidence 0.60
- `fsharplint-m6#362` (src/FSharpLint.Core/Framework/AbstractSyntaxArray.fs:218, Bitwise): claude-haiku-5-5 run 3, confidence 0.60
- `fsharplint-m6#91` (src/FSharpLint.Console/Program.fs:213, Empty): claude-haiku-5-5 run 1, confidence 0.97
- `fsharplint-m6#91` (src/FSharpLint.Console/Program.fs:213, Empty): claude-haiku-5-5 run 2, confidence 0.97
- `fsharplint-m6#91` (src/FSharpLint.Console/Program.fs:213, Empty): claude-haiku-5-5 run 3, confidence 0.97
- `fsharpx-m2#3129` (src/FSharpx.Collections.Experimental/LeftistHeap.fs:22, Arithmetic): claude-haiku-5-5 run 1, confidence 0.60
- `fsharpx-m2#3129` (src/FSharpx.Collections.Experimental/LeftistHeap.fs:22, Arithmetic): claude-haiku-5-5 run 3, confidence 0.70

Stability (models with several runs): survivors whose verdict differs between runs.

- claude-haiku-5-5, 3 runs: 96 of 100 stable: fsharplint-m2#1756, fsharpx-m2#3129, fsharplint-m6#362, fsharplint-m6#1776
- claude-sonnet-5-5, 3 runs: 97 of 100 stable: fsharplint-m2#2065, fsharplint-m2#271, fsharplint-m6#1027

Equivalents among the last 20 of the order (the audits' 14; each run's two groups ordered as one):

- claude-haiku-5-5: 13, 12, 11 of 14 (run by run)
- claude-sonnet-5-5: 13, 14, 14 of 14 (run by run)
- claude-opus-5-5: 14 of 14 (run by run)

## Cost and time

| Set | Model | Calls | Not ranked | Cost | A call, mean | Time a call, median (max) |
|---|---|---|---|---|---|---|
| fsharp-bench | claude-haiku-5-5 | 69 | 0 | $0.06 | $0.0009 | 3.5 s (10.4 s) |
| fsharp-bench | claude-sonnet-5-5 | 69 | 0 | $0.63 | $0.0091 | 3.2 s (12.2 s) |
| fsharp-bench | claude-opus-5-5 | 23 | 0 | $0.62 | $0.0271 | 6.0 s (11.3 s) |
| csharp-bench | claude-haiku-5-5 | 63 | 0 | $0.06 | $0.0009 | 3.6 s (11.1 s) |
| csharp-bench | claude-sonnet-5-5 | 63 | 0 | $0.58 | $0.0092 | 3.4 s (14.0 s) |
| csharp-bench | claude-opus-5-5 | 21 | 0 | $0.55 | $0.0261 | 7.9 s (14.0 s) |
| acceptance | claude-haiku-5-5 | 300 | 0 | $0.95 | $0.0032 | 6.7 s (50.5 s) |
| acceptance | claude-sonnet-5-5 | 300 | 0 | $8.84 | $0.0295 | 6.4 s (35.8 s) |
| acceptance | claude-opus-5-5 | 100 | 0 | $12.11 | $0.1211 | 10.1 s (33.2 s) |

In all: 1008 calls, $24.41 as the CLI reported it.

## Exit criterion 1 and D10's rule

| Model | F# benchmark AUC (≥ 0.95) | Precision (≥ 0.9) | Planted gaps called equivalent (0) | Not ranked (0) | Criterion 1 | The 100: AUC (≥ 0.85) | Precision (≥ 0.8) | Not ranked (0) | D10's rule |
|---|---|---|---|---|---|---|---|---|---|
| claude-haiku-5-5 | 1.00 | 0.95 | 0 | 0 | met | 0.96 | 0.65 | 0 | not met |
| claude-sonnet-5-5 | 0.99 | 0.91 | 0 | 0 | met | 0.99 | 0.89 | 0 | met |
| claude-opus-5-5 | 1.00 | 1.00 | 0 | 0 | met | 1.00 | 1.00 | 0 | met |

D10's rule: the default model is **claude-sonnet-5-5**, the cheapest that meets it (models in price order).

## Exit criterion 3: C# through Stryker.NET's reports

- claude-haiku-5-5 run 1: 267 mutants combined, 21 survivors, 21 ranked, 0 not ranked, 1 untested; benchmark option true
- claude-haiku-5-5 run 2: 267 mutants combined, 21 survivors, 21 ranked, 0 not ranked, 1 untested; benchmark option true
- claude-haiku-5-5 run 3: 267 mutants combined, 21 survivors, 21 ranked, 0 not ranked, 1 untested; benchmark option true
- claude-opus-5-5 run 1: 267 mutants combined, 21 survivors, 21 ranked, 0 not ranked, 1 untested; benchmark option true
- claude-sonnet-5-5 run 1: 267 mutants combined, 21 survivors, 21 ranked, 0 not ranked, 1 untested; benchmark option true
- claude-sonnet-5-5 run 2: 267 mutants combined, 21 survivors, 21 ranked, 0 not ranked, 1 untested; benchmark option true
- claude-sonnet-5-5 run 3: 267 mutants combined, 21 survivors, 21 ranked, 0 not ranked, 1 untested; benchmark option true
