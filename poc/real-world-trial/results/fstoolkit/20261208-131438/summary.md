# Trial summary: fstoolkit

- **Sites:** 602 (0 dropped by rollback)
- **Mutants:** 609 (0 CompileError)
- **Rollback rounds:** 0
- **Plain build:** 15.3 s
- **Instrumented build (final round):** 14.7 s
- **Generation:** 5.0 s
- **Mutation score (detected / valid):** 15.6% (95 of 609)
- **Covered score (detected / covered):** 87.2%

| Status | Mutants |
|---|---|
| Killed | 65 |
| Survived | 14 |
| NoCoverage | 500 |
| Timeout | 10 |
| RuntimeError | 20 |
| CompileError | 0 |
| Ignored | 0 |
| NotRun | 0 |

| Test project | Tests | Cold baseline ms | Warm baseline ms | Covered | Once | Fresh-process runs | Restarts | Warm total s | Median ms/mutant | Mean | Max |
|---|---|---|---|---|---|---|---|---|---|---|---|
| FsToolkit.ErrorHandling.IcedTasks.Tests | 456 | 1987.2 | 1357.1 | 109 | 0 | 0 | 30 | 144.8 | 18.5 | 167.7 | 1110.0 |

Per test project, statuses before merging:

- FsToolkit.ErrorHandling.IcedTasks.Tests: Killed 65, NoCoverage 500, RuntimeError 20, Survived 14, Timeout 10

| Mutator | Mutants | Survived | CompileError |
|---|---|---|---|
| Arithmetic | 5 | 0 | 0 |
| Boolean | 115 | 2 | 0 |
| Comparison | 14 | 0 | 0 |
| Conditional | 105 | 12 | 0 |
| Equality | 11 | 0 | 0 |
| ModuleFunction | 12 | 0 | 0 |
| Option | 102 | 0 | 0 |
| Result | 243 | 0 | 0 |
| String | 2 | 0 | 0 |

Failures (Timeout, RuntimeError, failed restarts):

- FsToolkit.ErrorHandling.IcedTasks.Tests #368 RuntimeError (src/FsToolkit.ErrorHandling/TaskOptionCE.fs:72 `true` -> `false`): 4 tests; host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #369 Timeout (src/FsToolkit.ErrorHandling/TaskOptionCE.fs:302 `sm.Data.IsTaskCompleted` -> `not (sm.Data.IsTaskCompleted)`): 4 tests; host killed; restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #370 RuntimeError (src/FsToolkit.ErrorHandling/TaskOptionCE.fs:304 `step` -> `not (step)`): 4 tests; host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #394 RuntimeError (src/FsToolkit.ErrorHandling/TaskResultCE.fs:65 `true` -> `false`): 8 tests; host crashed (exit not yet known, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #395 Timeout (src/FsToolkit.ErrorHandling/TaskResultCE.fs:314 `sm.Data.IsTaskCompleted` -> `not (sm.Data.IsTaskCompleted)`): 8 tests; host killed; restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #396 RuntimeError (src/FsToolkit.ErrorHandling/TaskResultCE.fs:316 `step` -> `not (step)`): 8 tests; host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #494 Timeout (src/FsToolkit.ErrorHandling.IcedTasks/CancellableTaskOptionBuilderBase.fs:37 `true` -> `false`): 2 tests; host killed; restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #498 RuntimeError (src/FsToolkit.ErrorHandling.IcedTasks/CancellableTaskOptionBuilderBase.fs:92 `true` -> `false`): 10 tests; host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #500 RuntimeError (src/FsToolkit.ErrorHandling.IcedTasks/CancellableTaskOptionBuilderBase.fs:108 `true` -> `false`): 62 tests; host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #509 Timeout (src/FsToolkit.ErrorHandling.IcedTasks/CancellableTaskOptionBuilderBase.fs:849 `None` -> `Some(Unchecked.defaultof<_>)`): 4 tests; host killed; restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #510 RuntimeError (src/FsToolkit.ErrorHandling.IcedTasks/CancellableTaskOptionBuilderBase.fs:850 `true` -> `false`): 4 tests; host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #513 RuntimeError (src/FsToolkit.ErrorHandling.IcedTasks/CancellableTaskOptionCE.fs:48 `step` -> `not (step)`): 67 tests; host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #520 RuntimeError (src/FsToolkit.ErrorHandling.IcedTasks/CancellableTaskResultBuilderBase.fs:106 `true` -> `false`): 165 tests; host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #522 RuntimeError (src/FsToolkit.ErrorHandling.IcedTasks/CancellableTaskResultBuilderBase.fs:255 `true` -> `false`): 3 tests; host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #529 Timeout (src/FsToolkit.ErrorHandling.IcedTasks/CancellableTaskResultBuilderBase.fs:926 `Error e` -> `Ok(Unchecked.defaultof<_>)`): 13 tests; host killed; restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #530 RuntimeError (src/FsToolkit.ErrorHandling.IcedTasks/CancellableTaskResultBuilderBase.fs:927 `true` -> `false`): 13 tests; host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #533 RuntimeError (src/FsToolkit.ErrorHandling.IcedTasks/CancellableTaskResultCE.fs:51 `step` -> `not (step)`): 162 tests; host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #571 RuntimeError (src/FsToolkit.ErrorHandling.IcedTasks/CancellableValueTaskOptionCE.fs:108 `true` -> `false`): 24 tests; host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #581 RuntimeError (src/FsToolkit.ErrorHandling.IcedTasks/CancellableValueTaskOptionCE.fs:856 `true` -> `false`): 2 tests; host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #584 RuntimeError (src/FsToolkit.ErrorHandling.IcedTasks/CancellableValueTaskOptionCE.fs:1228 `step` -> `not (step)`): 26 tests; host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #590 RuntimeError (src/FsToolkit.ErrorHandling.IcedTasks/CancellableValueTaskResultCE.fs:53 `step` -> `not (step)`): 23 tests; host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #596 Timeout (src/FsToolkit.ErrorHandling.IcedTasks/ValueTaskValueOptionCE.fs:28 `true` -> `false`): 7 tests; host killed; restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #597 Timeout (src/FsToolkit.ErrorHandling.IcedTasks/ValueTaskValueOptionCE.fs:29 `false` -> `true`): 12 tests; host killed; restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #598 RuntimeError (src/FsToolkit.ErrorHandling.IcedTasks/ValueTaskValueOptionCE.fs:65 `true` -> `false`): 14 tests; host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #599 RuntimeError (src/FsToolkit.ErrorHandling.IcedTasks/ValueTaskValueOptionCE.fs:71 `true` -> `false`): 71 tests; host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #600 Timeout (src/FsToolkit.ErrorHandling.IcedTasks/ValueTaskValueOptionCE.fs:244 `sm.Data.IsTaskCompleted` -> `not (sm.Data.IsTaskCompleted)`): 100 tests; host killed; restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #601 RuntimeError (src/FsToolkit.ErrorHandling.IcedTasks/ValueTaskValueOptionCE.fs:246 `step` -> `not (step)`): 100 tests; host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #605 Timeout (src/FsToolkit.ErrorHandling.IcedTasks/ValueTaskValueOptionCE.fs:442 `(^Awaiter: (member get_IsCompleted: unit -> bool) (awaiter))` -> `not ((^Awaiter: (member get_IsCompleted: unit -> bool) (awaiter)))`): 26 tests; host killed; restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #607 RuntimeError (src/FsToolkit.ErrorHandling.IcedTasks/ValueTaskValueOptionCE.fs:535 `true` -> `false`): 27 tests; host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #608 Timeout (src/FsToolkit.ErrorHandling.IcedTasks/ValueTaskValueOptionCE.fs:539 `awaiter.IsCompleted` -> `not (awaiter.IsCompleted)`): 50 tests; host killed; restarted

Generator statistics (first generation):

```
sites: bool                                                  115
sites: cond                                                  105
sites: modulefn                                              12
sites: op                                                    23
sites: option                                                102
sites: result                                                243
sites: string                                                2
skipped: no typed operator fact (shadowed operator or not an operator call) 26
skipped: node inside resumable code                          6503
```
