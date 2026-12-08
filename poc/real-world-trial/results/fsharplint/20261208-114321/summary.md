# Trial summary: fsharplint

- **Sites:** 2152 (1 dropped by rollback)
- **Mutants:** 2200 (1 CompileError)
- **Rollback rounds:** 1
- **Plain build:** 5.0 s
- **Instrumented build (final round):** 5.9 s
- **Generation:** 5.3 s
- **Mutation score (detected / valid):** 3.6% (58 of 1600)
- **Covered score (detected / covered):** 38.7%

| Status | Mutants |
|---|---|
| Killed | 58 |
| Survived | 92 |
| NoCoverage | 1450 |
| Timeout | 0 |
| RuntimeError | 0 |
| CompileError | 1 |
| Ignored | 599 |
| NotRun | 0 |

| Test project | Tests | Cold baseline ms | Warm baseline ms | Covered | Once | Fresh-process runs | Restarts | Warm total s | Median ms/mutant | Mean | Max |
|---|---|---|---|---|---|---|---|---|---|---|---|
| FSharpLint.FunctionalTest | 14 | 8255.3 | 4602.2 | 749 | 305 | 62 | 0 | 601.0 | 3661.0 | 3455.8 | 4627.1 |

Per test project, statuses before merging:

- FSharpLint.FunctionalTest: CompileError 1, Ignored 599, Killed 58, NoCoverage 1450, Survived 92

| Mutator | Mutants | Survived | CompileError |
|---|---|---|---|
| Arithmetic | 114 | 4 | 0 |
| Bitwise | 6 | 0 | 0 |
| Boolean | 197 | 5 | 0 |
| Comparison | 96 | 3 | 0 |
| Conditional | 148 | 3 | 0 |
| Equality | 176 | 6 | 0 |
| Logical | 81 | 6 | 1 |
| ModuleFunction | 137 | 6 | 0 |
| Option | 531 | 11 | 0 |
| Result | 5 | 0 | 0 |
| String | 709 | 48 | 0 |

Failures (Timeout, RuntimeError, failed restarts):

- none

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
