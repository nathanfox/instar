# Trial summary: fsharplint

- **Sites:** 2152 (1 dropped by rollback)
- **Mutants:** 2200 (1 CompileError)
- **Rollback rounds:** 1
- **Plain build:** 5.0 s
- **Instrumented build (final round):** 6.1 s
- **Generation:** 5.6 s
- **Mutation score (detected / valid):** 0.0% (0 of 1722)
- **Covered score (detected / covered):** 0.0%

| Status | Mutants |
|---|---|
| Killed | 0 |
| Survived | 0 |
| NoCoverage | 1722 |
| Timeout | 0 |
| RuntimeError | 0 |
| CompileError | 1 |
| Ignored | 477 |
| NotRun | 0 |

| Test project | Tests | Cold baseline ms | Warm baseline ms | Covered | Once | Fresh-process runs | Restarts | Warm total s | Median ms/mutant | Mean | Max |
|---|---|---|---|---|---|---|---|---|---|---|---|
| FSharpLint.Console.Tests | 29 | 3866.0 | 2113.3 | 559 | 299 | 0 | 0 | 3.8 | 0.0 | 0.0 | 0.0 |
| FSharpLint.Core.Tests | 1027 | 63540.4 | 60708.4 | 1855 | 443 | 0 | 0 | 180.4 | 0.0 | 0.0 | 0.0 |

Per test project, statuses before merging:

- FSharpLint.Console.Tests: CompileError 1, Ignored 559, NoCoverage 1640
- FSharpLint.Core.Tests: CompileError 1, Ignored 1855, NoCoverage 344

| Mutator | Mutants | Survived | CompileError |
|---|---|---|---|
| Arithmetic | 114 | 0 | 0 |
| Bitwise | 6 | 0 | 0 |
| Boolean | 197 | 0 | 0 |
| Comparison | 96 | 0 | 0 |
| Conditional | 148 | 0 | 0 |
| Equality | 176 | 0 | 0 |
| Logical | 81 | 0 | 1 |
| ModuleFunction | 137 | 0 | 0 |
| Option | 531 | 0 | 0 |
| Result | 5 | 0 | 0 |
| String | 709 | 0 | 0 |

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
