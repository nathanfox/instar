# Trial summary: fsharplint

- **Sites:** 2152 (1 dropped by rollback)
- **Mutants:** 2200 (1 CompileError)
- **Rollback rounds:** 1
- **Plain build:** 5.3 s
- **Instrumented build (final round):** 5.9 s
- **Generation:** 6.0 s
- **Mutation score (detected / valid):** 5.5% (105 of 1916)
- **Covered score (detected / covered):** 38.0%

| Status | Mutants |
|---|---|
| Killed | 104 |
| Survived | 171 |
| NoCoverage | 1640 |
| Timeout | 0 |
| RuntimeError | 1 |
| CompileError | 1 |
| Ignored | 283 |
| NotRun | 0 |

| Test project | Tests | Cold baseline ms | Warm baseline ms | Covered | Once | Fresh-process runs | Restarts | Warm total s | Median ms/mutant | Mean | Max |
|---|---|---|---|---|---|---|---|---|---|---|---|
| FSharpLint.Console.Tests | 29 | 3789.8 | 2062.3 | 559 | 299 | 81 | 1 | 222.5 | 537.4 | 458.0 | 1073.4 |
| FSharpLint.FunctionalTest | 14 | 8255.3 | 4602.2 | 749 | 305 | 62 | 0 | 601.0 | 3661.0 | 3455.8 | 4627.1 |

Per test project, statuses before merging:

- FSharpLint.Console.Tests: CompileError 1, Ignored 409, Killed 55, NoCoverage 1640, RuntimeError 1, Survived 94
- FSharpLint.FunctionalTest: CompileError 1, Ignored 599, Killed 58, NoCoverage 1450, Survived 92

| Mutator | Mutants | Survived | CompileError |
|---|---|---|---|
| Arithmetic | 114 | 7 | 0 |
| Bitwise | 6 | 2 | 0 |
| Boolean | 197 | 7 | 0 |
| Comparison | 96 | 4 | 0 |
| Conditional | 148 | 3 | 0 |
| Equality | 176 | 8 | 0 |
| Logical | 81 | 7 | 1 |
| ModuleFunction | 137 | 12 | 0 |
| Option | 531 | 25 | 0 |
| Result | 5 | 0 | 0 |
| String | 709 | 96 | 0 |

Failures (Timeout, RuntimeError, failed restarts):

- FSharpLint.Console.Tests #60 RuntimeError (src/FSharpLint.Console/Program.fs:237 `arguments.Contains ToolArgs.Version` -> `not (arguments.Contains ToolArgs.Version)`): 8 tests; host crashed (exit 0, MtpServerConnectionClosedException); restarted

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
