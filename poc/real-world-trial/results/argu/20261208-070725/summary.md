# Trial summary: argu

- **Sites:** 525 (0 dropped by rollback)
- **Mutants:** 559 (0 CompileError)
- **Rollback rounds:** 0
- **Plain build:** 3.4 s
- **Instrumented build (final round):** 3.6 s
- **Generation:** 2.7 s
- **Mutation score (detected / valid):** 60.6% (339 of 559)
- **Covered score (detected / covered):** 69.5%

| Status | Mutants |
|---|---|
| Killed | 326 |
| Survived | 149 |
| NoCoverage | 71 |
| Timeout | 13 |
| RuntimeError | 0 |
| CompileError | 0 |
| Ignored | 0 |
| NotRun | 0 |

| Test project | Tests | Cold baseline ms | Warm baseline ms | Covered | Once | Fresh-process runs | Restarts | Warm total s | Median ms/mutant | Mean | Max |
|---|---|---|---|---|---|---|---|---|---|---|---|
| Argu.Tests | 141 | 3840.7 | 394.5 | 488 | 251 | 251 | 6 | 291.0 | 34.7 | 59.6 | 4847.1 |

Per test project, statuses before merging:

- Argu.Tests: Killed 326, NoCoverage 71, Survived 149, Timeout 13

| Mutator | Mutants | Survived | CompileError |
|---|---|---|---|
| Arithmetic | 40 | 14 | 0 |
| Bitwise | 4 | 0 | 0 |
| Boolean | 69 | 18 | 0 |
| Comparison | 68 | 32 | 0 |
| Conditional | 88 | 8 | 0 |
| Equality | 57 | 2 | 0 |
| Logical | 39 | 12 | 0 |
| ModuleFunction | 45 | 19 | 0 |
| Option | 53 | 5 | 0 |
| String | 96 | 39 | 0 |

Failures (Timeout, RuntimeError, failed restarts):

- Argu.Tests #60 Timeout (src/Argu/Parsers/Cli.fs:29 `peekOnly` -> `not (peekOnly)`): fresh process (once-per-process code)
- Argu.Tests #71 Timeout (src/Argu/Parsers/Cli.fs:67 `<` -> `>=`): fresh process (once-per-process code)
- Argu.Tests #72 Timeout (src/Argu/Parsers/Cli.fs:68 `+` -> `-`): fresh process (once-per-process code)
- Argu.Tests #110 Timeout (src/Argu/Parsers/Cli.fs:191 `false` -> `true`): fresh process (once-per-process code)
- Argu.Tests #137 Timeout (src/Argu/Parsers/Cli.fs:279 `isFirst` -> `not (isFirst)`): 6 tests; host killed; restarted
- Argu.Tests #142 Timeout (src/Argu/Parsers/Cli.fs:288 `false` -> `true`): 2 tests; host killed; restarted
- Argu.Tests #157 Timeout (src/Argu/Parsers/Cli.fs:392 `caseInfo.IsRest` -> `not (caseInfo.IsRest)`): fresh process (once-per-process code)
- Argu.Tests #509 Timeout (src/Argu/Utils.fs:301 `&&` -> `||`): fresh process (once-per-process code)
- Argu.Tests #515 Timeout (src/Argu/Utils.fs:311 `false` -> `true`): fresh process (once-per-process code)
- Argu.Tests #542 Timeout (src/Argu/Utils.fs:359 `<` -> `<=`): 42 tests; host killed; restarted
- Argu.Tests #543 Timeout (src/Argu/Utils.fs:359 `<` -> `>=`): 42 tests; host killed; restarted
- Argu.Tests #544 Timeout (src/Argu/Utils.fs:363 `=` -> `<>`): 42 tests; host killed; restarted
- Argu.Tests #548 Timeout (src/Argu/Utils.fs:371 `>` -> `>=`): 42 tests; host killed; restarted

Generator statistics (first generation):

```
dropped: overlapping or duplicate edit                       4
filtered: arith +->- by type                                 17
filtered: format string                                      110
filtered: string literal not an expression (attribute, constant) 3
sites: bool                                                  69
sites: cond                                                  88
sites: logic                                                 39
sites: modulefn                                              45
sites: op                                                    135
sites: option                                                53
sites: string                                                96
skipped: no typed operator fact (shadowed operator or not an operator call) 25
typed: union case not confirmed (skipped)                    6
```
