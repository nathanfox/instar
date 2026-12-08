# Trial summary: fsharplint

- **Sites:** 2152 (1 dropped by rollback)
- **Mutants:** 2200 (1 CompileError)
- **Rollback rounds:** 1
- **Plain build:** 5.8 s
- **Instrumented build (final round):** 6.0 s
- **Generation:** 5.5 s
- **Mutation score (detected / valid):** 0.5% (9 of 1782)
- **Covered score (detected / covered):** 45.0%

| Status | Mutants |
|---|---|
| Killed | 8 |
| Survived | 11 |
| NoCoverage | 1762 |
| Timeout | 1 |
| RuntimeError | 0 |
| CompileError | 1 |
| Ignored | 417 |
| NotRun | 0 |

| Test project | Tests | Cold baseline ms | Warm baseline ms | Covered | Once | Fresh-process runs | Restarts | Warm total s | Median ms/mutant | Mean | Max |
|---|---|---|---|---|---|---|---|---|---|---|---|
| FSharpLint.Console.Tests | 29 | 4017.0 | 2122.7 | 559 | 299 | 12 | 0 | 36.8 | 574.0 | 559.1 | 834.4 |
| FSharpLint.Core.Tests | 1027 | 59695.8 | 61535.6 | 1855 | 443 | 13 | 1 | 1511.1 | 13947.2 | 49063.4 | 184923.6 |
| FSharpLint.FunctionalTest | 14 | 8497.3 | 4654.3 | 749 | 305 | 12 | 0 | 100.7 | 3236.4 | 3262.5 | 3552.0 |

Per test project, statuses before merging:

- FSharpLint.Console.Tests: CompileError 1, Ignored 541, Killed 1, NoCoverage 1640, Survived 17
- FSharpLint.Core.Tests: CompileError 1, Ignored 1835, Killed 8, NoCoverage 344, Survived 11, Timeout 1
- FSharpLint.FunctionalTest: CompileError 1, Ignored 729, Killed 2, NoCoverage 1450, Survived 18

| Mutator | Mutants | Survived | CompileError |
|---|---|---|---|
| Arithmetic | 114 | 1 | 0 |
| Bitwise | 6 | 1 | 0 |
| Boolean | 197 | 0 | 0 |
| Comparison | 96 | 0 | 0 |
| Conditional | 148 | 0 | 0 |
| Equality | 176 | 0 | 0 |
| Logical | 81 | 1 | 1 |
| ModuleFunction | 137 | 0 | 0 |
| Option | 531 | 3 | 0 |
| Result | 5 | 0 | 0 |
| String | 709 | 5 | 0 |

Failures (Timeout, RuntimeError, failed restarts):

- FSharpLint.Core.Tests #997 Timeout (src/FSharpLint.Core/Rules/Conventions/Naming/AsynchronousFunctionNames.fs:97 `"AsynchronousFunctionNames"` -> `""`): 26 tests; host killed; restarted

Generator statistics (first generation):

```
filtered: arith +->- by type                                 21
filtered: format string                                      13
filtered: string literal not an expression (attribute, constant) 4
sites: bool                                                  197
sites: cond                                                  148
sites: logic                                                 81
sites: modulefn                                              137
sites: op                                                    344
sites: option                                                531
sites: result                                                5
sites: string                                                709
skipped: no typed operator fact (shadowed operator or not an operator call) 17
```
