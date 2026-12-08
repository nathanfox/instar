# Trial summary: fsharpx

- **Sites:** 3246 (0 dropped by rollback)
- **Mutants:** 3602 (0 CompileError)
- **Rollback rounds:** 0
- **Plain build:** 9.7 s
- **Instrumented build (final round):** 15.0 s
- **Generation:** 5.3 s
- **Mutation score (detected / valid):** 0.2% (5 of 2444)
- **Covered score (detected / covered):** 100.0%

| Status | Mutants |
|---|---|
| Killed | 5 |
| Survived | 0 |
| NoCoverage | 2439 |
| Timeout | 0 |
| RuntimeError | 0 |
| CompileError | 0 |
| Ignored | 1158 |
| NotRun | 0 |

| Test project | Tests | Cold baseline ms | Warm baseline ms | Covered | Once | Fresh-process runs | Restarts | Warm total s | Median ms/mutant | Mean | Max |
|---|---|---|---|---|---|---|---|---|---|---|---|
| FSharpx.Collections.Tests | 1007 | 39754.3 | 36048.5 | 1163 | 23 | 0 | 0 | 215.6 | 35666.9 | 35815.0 | 36920.2 |

Per test project, statuses before merging:

- FSharpx.Collections.Tests: Ignored 1158, Killed 5, NoCoverage 2439

| Mutator | Mutants | Survived | CompileError |
|---|---|---|---|
| Arithmetic | 987 | 0 | 0 |
| Bitwise | 127 | 0 | 0 |
| Boolean | 158 | 0 | 0 |
| Comparison | 712 | 0 | 0 |
| Conditional | 169 | 0 | 0 |
| Equality | 383 | 0 | 0 |
| Logical | 61 | 0 | 0 |
| ModuleFunction | 208 | 0 | 0 |
| Option | 574 | 0 | 0 |
| String | 223 | 0 | 0 |

Failures (Timeout, RuntimeError, failed restarts):

- none

Generator statistics (first generation):

```
filtered: arith +->- by type                                 2
filtered: format string                                      8
filtered: string literal not an expression (attribute, constant) 4
sites: bool                                                  158
sites: cond                                                  169
sites: logic                                                 61
sites: modulefn                                              208
sites: op                                                    1853
sites: option                                                574
sites: string                                                223
skipped: no typed operator fact (shadowed operator or not an operator call) 29
```
