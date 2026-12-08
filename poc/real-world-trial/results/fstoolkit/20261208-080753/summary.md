# Trial summary: fstoolkit

- **Sites:** 602 (0 dropped by rollback)
- **Mutants:** 609 (0 CompileError)
- **Rollback rounds:** 0
- **Plain build:** 13.0 s
- **Instrumented build (final round):** 12.2 s
- **Generation:** 4.7 s
- **Mutation score (detected / valid):** 81.8% (498 of 609)
- **Covered score (detected / covered):** 96.1%

| Status | Mutants |
|---|---|
| Killed | 420 |
| Survived | 20 |
| NoCoverage | 91 |
| Timeout | 44 |
| RuntimeError | 34 |
| CompileError | 0 |
| Ignored | 0 |
| NotRun | 0 |

| Test project | Tests | Cold baseline ms | Warm baseline ms | Covered | Once | Fresh-process runs | Restarts | Warm total s | Median ms/mutant | Mean | Max |
|---|---|---|---|---|---|---|---|---|---|---|---|
| FsToolkit.ErrorHandling.AsyncSeq.Tests | 2 | 601.0 | 126.7 | 3 | 0 | 0 | 0 | 0.6 | 11.9 | 19.3 | 34.1 |
| FsToolkit.ErrorHandling.IcedTasks.Tests | 456 | 1794.0 | 1277.6 | 109 | 0 | 0 | 30 | 387.9 | 1057.1 | 1059.1 | 1120.2 |
| FsToolkit.ErrorHandling.Tests | 2293 | 3857.0 | 3129.7 | 430 | 2 | 2 | 55 | 2764.5 | 2650.1 | 2766.1 | 11256.6 |

Per test project, statuses before merging:

- FsToolkit.ErrorHandling.AsyncSeq.Tests: Killed 3, NoCoverage 606
- FsToolkit.ErrorHandling.IcedTasks.Tests: Killed 65, NoCoverage 500, RuntimeError 20, Survived 14, Timeout 10
- FsToolkit.ErrorHandling.Tests: Killed 368, NoCoverage 179, RuntimeError 18, Survived 6, Timeout 38

| Mutator | Mutants | Survived | CompileError |
|---|---|---|---|
| Arithmetic | 5 | 0 | 0 |
| Boolean | 115 | 3 | 0 |
| Comparison | 14 | 0 | 0 |
| Conditional | 105 | 13 | 0 |
| Equality | 11 | 2 | 0 |
| ModuleFunction | 12 | 1 | 0 |
| Option | 102 | 1 | 0 |
| Result | 243 | 0 | 0 |
| String | 2 | 0 | 0 |

Failures (Timeout, RuntimeError, failed restarts):

- FsToolkit.ErrorHandling.IcedTasks.Tests #368 RuntimeError (src/FsToolkit.ErrorHandling/TaskOptionCE.fs:72 `true` -> `false`): host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #369 Timeout (src/FsToolkit.ErrorHandling/TaskOptionCE.fs:302 `sm.Data.IsTaskCompleted` -> `not (sm.Data.IsTaskCompleted)`): host killed; restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #370 RuntimeError (src/FsToolkit.ErrorHandling/TaskOptionCE.fs:304 `step` -> `not (step)`): host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #394 RuntimeError (src/FsToolkit.ErrorHandling/TaskResultCE.fs:65 `true` -> `false`): host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #395 Timeout (src/FsToolkit.ErrorHandling/TaskResultCE.fs:314 `sm.Data.IsTaskCompleted` -> `not (sm.Data.IsTaskCompleted)`): host killed; restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #396 RuntimeError (src/FsToolkit.ErrorHandling/TaskResultCE.fs:316 `step` -> `not (step)`): host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #494 Timeout (src/FsToolkit.ErrorHandling.IcedTasks/CancellableTaskOptionBuilderBase.fs:37 `true` -> `false`): host killed; restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #498 RuntimeError (src/FsToolkit.ErrorHandling.IcedTasks/CancellableTaskOptionBuilderBase.fs:92 `true` -> `false`): host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #500 RuntimeError (src/FsToolkit.ErrorHandling.IcedTasks/CancellableTaskOptionBuilderBase.fs:108 `true` -> `false`): host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #509 Timeout (src/FsToolkit.ErrorHandling.IcedTasks/CancellableTaskOptionBuilderBase.fs:849 `None` -> `Some(Unchecked.defaultof<_>)`): host killed; restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #510 RuntimeError (src/FsToolkit.ErrorHandling.IcedTasks/CancellableTaskOptionBuilderBase.fs:850 `true` -> `false`): host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #513 RuntimeError (src/FsToolkit.ErrorHandling.IcedTasks/CancellableTaskOptionCE.fs:48 `step` -> `not (step)`): host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #520 RuntimeError (src/FsToolkit.ErrorHandling.IcedTasks/CancellableTaskResultBuilderBase.fs:106 `true` -> `false`): host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #522 RuntimeError (src/FsToolkit.ErrorHandling.IcedTasks/CancellableTaskResultBuilderBase.fs:255 `true` -> `false`): host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #529 Timeout (src/FsToolkit.ErrorHandling.IcedTasks/CancellableTaskResultBuilderBase.fs:926 `Error e` -> `Ok(Unchecked.defaultof<_>)`): host killed; restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #530 RuntimeError (src/FsToolkit.ErrorHandling.IcedTasks/CancellableTaskResultBuilderBase.fs:927 `true` -> `false`): host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #533 RuntimeError (src/FsToolkit.ErrorHandling.IcedTasks/CancellableTaskResultCE.fs:51 `step` -> `not (step)`): host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #571 RuntimeError (src/FsToolkit.ErrorHandling.IcedTasks/CancellableValueTaskOptionCE.fs:108 `true` -> `false`): host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #581 RuntimeError (src/FsToolkit.ErrorHandling.IcedTasks/CancellableValueTaskOptionCE.fs:856 `true` -> `false`): host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #584 RuntimeError (src/FsToolkit.ErrorHandling.IcedTasks/CancellableValueTaskOptionCE.fs:1228 `step` -> `not (step)`): host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #590 RuntimeError (src/FsToolkit.ErrorHandling.IcedTasks/CancellableValueTaskResultCE.fs:53 `step` -> `not (step)`): host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #596 Timeout (src/FsToolkit.ErrorHandling.IcedTasks/ValueTaskValueOptionCE.fs:28 `true` -> `false`): host killed; restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #597 Timeout (src/FsToolkit.ErrorHandling.IcedTasks/ValueTaskValueOptionCE.fs:29 `false` -> `true`): host killed; restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #598 RuntimeError (src/FsToolkit.ErrorHandling.IcedTasks/ValueTaskValueOptionCE.fs:65 `true` -> `false`): host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #599 RuntimeError (src/FsToolkit.ErrorHandling.IcedTasks/ValueTaskValueOptionCE.fs:71 `true` -> `false`): host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #600 Timeout (src/FsToolkit.ErrorHandling.IcedTasks/ValueTaskValueOptionCE.fs:244 `sm.Data.IsTaskCompleted` -> `not (sm.Data.IsTaskCompleted)`): host killed; restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #601 RuntimeError (src/FsToolkit.ErrorHandling.IcedTasks/ValueTaskValueOptionCE.fs:246 `step` -> `not (step)`): host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #605 Timeout (src/FsToolkit.ErrorHandling.IcedTasks/ValueTaskValueOptionCE.fs:442 `(^Awaiter: (member get_IsCompleted: unit -> bool) (awaiter))` -> `not ((^Awaiter: (member get_IsCompleted: unit -> bool) (awaiter)))`): host killed; restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #607 RuntimeError (src/FsToolkit.ErrorHandling.IcedTasks/ValueTaskValueOptionCE.fs:535 `true` -> `false`): host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.IcedTasks.Tests #608 Timeout (src/FsToolkit.ErrorHandling.IcedTasks/ValueTaskValueOptionCE.fs:539 `awaiter.IsCompleted` -> `not (awaiter.IsCompleted)`): host killed; restarted
- FsToolkit.ErrorHandling.Tests #43 Timeout (src/FsToolkit.ErrorHandling/Array.fs:191 `false` -> `true`): host killed; restarted
- FsToolkit.ErrorHandling.Tests #51 Timeout (src/FsToolkit.ErrorHandling/Array.fs:217 `false` -> `true`): host killed; restarted
- FsToolkit.ErrorHandling.Tests #59 Timeout (src/FsToolkit.ErrorHandling/Array.fs:247 `false` -> `true`): host killed; restarted
- FsToolkit.ErrorHandling.Tests #66 Timeout (src/FsToolkit.ErrorHandling/AsyncOption.fs:12 `None` -> `Some(Unchecked.defaultof<_>)`): fresh process (once-per-process code)
- FsToolkit.ErrorHandling.Tests #70 Timeout (src/FsToolkit.ErrorHandling/AsyncResult.fs:13 `Error error` -> `Ok(Unchecked.defaultof<_>)`): host killed; restarted
- FsToolkit.ErrorHandling.Tests #94 Timeout (src/FsToolkit.ErrorHandling/AsyncValidation.fs:166 `Error e` -> `Ok(Unchecked.defaultof<_>)`): host killed; restarted
- FsToolkit.ErrorHandling.Tests #169 Timeout (src/FsToolkit.ErrorHandling/OptionCE.fs:73 `false` -> `true`): host killed; restarted
- FsToolkit.ErrorHandling.Tests #234 Timeout (src/FsToolkit.ErrorHandling/ResultCE.fs:82 `false` -> `true`): host killed; restarted
- FsToolkit.ErrorHandling.Tests #279 Timeout (src/FsToolkit.ErrorHandling/ResultOptionCE.fs:89 `false` -> `true`): host killed; restarted
- FsToolkit.ErrorHandling.Tests #341 Timeout (src/FsToolkit.ErrorHandling/Task.FSharpCore11.fs:95 `=` -> `<>`): host killed; restarted
- FsToolkit.ErrorHandling.Tests #350 Timeout (src/FsToolkit.ErrorHandling/Task.FSharpCore11.fs:297 `=` -> `<>`): host killed; restarted
- FsToolkit.ErrorHandling.Tests #351 Timeout (src/FsToolkit.ErrorHandling/Task.FSharpCore11.fs:298 `=` -> `<>`): host killed; restarted
- FsToolkit.ErrorHandling.Tests #353 Timeout (src/FsToolkit.ErrorHandling/Task.FSharpCore11.fs:312 `<` -> `>=`): host killed; restarted
- FsToolkit.ErrorHandling.Tests #355 Timeout (src/FsToolkit.ErrorHandling/Task.FSharpCore11.fs:318 `true` -> `false`): host killed; restarted
- FsToolkit.ErrorHandling.Tests #362 Timeout (src/FsToolkit.ErrorHandling/TaskOptionCE.fs:34 `true` -> `false`): host killed; restarted
- FsToolkit.ErrorHandling.Tests #363 Timeout (src/FsToolkit.ErrorHandling/TaskOptionCE.fs:35 `false` -> `true`): host killed; restarted
- FsToolkit.ErrorHandling.Tests #365 Timeout (src/FsToolkit.ErrorHandling/TaskOptionCE.fs:65 `Some Unchecked.defaultof<'TOverall>` -> `None`): host killed; restarted
- FsToolkit.ErrorHandling.Tests #366 RuntimeError (src/FsToolkit.ErrorHandling/TaskOptionCE.fs:66 `true` -> `false`): host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.Tests #368 RuntimeError (src/FsToolkit.ErrorHandling/TaskOptionCE.fs:72 `true` -> `false`): host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.Tests #369 Timeout (src/FsToolkit.ErrorHandling/TaskOptionCE.fs:302 `sm.Data.IsTaskCompleted` -> `not (sm.Data.IsTaskCompleted)`): host killed; restarted
- FsToolkit.ErrorHandling.Tests #370 RuntimeError (src/FsToolkit.ErrorHandling/TaskOptionCE.fs:304 `step` -> `not (step)`): host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.Tests #375 Timeout (src/FsToolkit.ErrorHandling/TaskOptionCE.fs:574 `(^Awaiter: (member get_IsCompleted: unit -> bool) (awaiter))` -> `not ((^Awaiter: (member get_IsCompleted: unit -> bool) (awaiter)))`): host killed; restarted
- FsToolkit.ErrorHandling.Tests #377 Timeout (src/FsToolkit.ErrorHandling/TaskOptionCE.fs:666 `None` -> `Some(Unchecked.defaultof<_>)`): host killed; restarted
- FsToolkit.ErrorHandling.Tests #378 RuntimeError (src/FsToolkit.ErrorHandling/TaskOptionCE.fs:667 `true` -> `false`): host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.Tests #379 Timeout (src/FsToolkit.ErrorHandling/TaskOptionCE.fs:671 `awaiter.IsCompleted` -> `not (awaiter.IsCompleted)`): host killed; restarted
- FsToolkit.ErrorHandling.Tests #385 Timeout (src/FsToolkit.ErrorHandling/TaskOptionCE.fs:782 `Some()` -> `None`): host killed; restarted
- FsToolkit.ErrorHandling.Tests #394 RuntimeError (src/FsToolkit.ErrorHandling/TaskResultCE.fs:65 `true` -> `false`): host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.Tests #395 Timeout (src/FsToolkit.ErrorHandling/TaskResultCE.fs:314 `sm.Data.IsTaskCompleted` -> `not (sm.Data.IsTaskCompleted)`): host killed; restarted
- FsToolkit.ErrorHandling.Tests #396 RuntimeError (src/FsToolkit.ErrorHandling/TaskResultCE.fs:316 `step` -> `not (step)`): host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.Tests #397 Timeout (src/FsToolkit.ErrorHandling/TaskResultCE.fs:492 `Error e` -> `Ok(Unchecked.defaultof<_>)`): host killed; restarted
- FsToolkit.ErrorHandling.Tests #398 RuntimeError (src/FsToolkit.ErrorHandling/TaskResultCE.fs:493 `true` -> `false`): host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.Tests #399 Timeout (src/FsToolkit.ErrorHandling/TaskResultCE.fs:498 `(^Awaiter: (member get_IsCompleted: unit -> bool) (awaiter))` -> `not ((^Awaiter: (member get_IsCompleted: unit -> bool) (awaiter)))`): host killed; restarted
- FsToolkit.ErrorHandling.Tests #401 Timeout (src/FsToolkit.ErrorHandling/TaskResultCE.fs:619 `(^Awaiter: (member get_IsCompleted: unit -> bool) (awaiter))` -> `not ((^Awaiter: (member get_IsCompleted: unit -> bool) (awaiter)))`): host killed; restarted
- FsToolkit.ErrorHandling.Tests #416 RuntimeError (src/FsToolkit.ErrorHandling/TaskResultOptionCE.fs:63 `true` -> `false`): host crashed (exit not yet known, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.Tests #419 RuntimeError (src/FsToolkit.ErrorHandling/TaskResultOptionCE.fs:83 `true` -> `false`): host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.Tests #421 RuntimeError (src/FsToolkit.ErrorHandling/TaskResultOptionCE.fs:86 `true` -> `false`): host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.Tests #424 Timeout (src/FsToolkit.ErrorHandling/TaskResultOptionCE.fs:177 `sm.Data.IsTaskCompleted` -> `not (sm.Data.IsTaskCompleted)`): host killed; restarted
- FsToolkit.ErrorHandling.Tests #425 RuntimeError (src/FsToolkit.ErrorHandling/TaskResultOptionCE.fs:179 `step` -> `not (step)`): host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.Tests #442 RuntimeError (src/FsToolkit.ErrorHandling/TaskValidationCE.fs:57 `true` -> `false`): host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.Tests #443 Timeout (src/FsToolkit.ErrorHandling/TaskValidationCE.fs:310 `sm.Data.IsTaskCompleted` -> `not (sm.Data.IsTaskCompleted)`): host killed; restarted
- FsToolkit.ErrorHandling.Tests #444 RuntimeError (src/FsToolkit.ErrorHandling/TaskValidationCE.fs:312 `step` -> `not (step)`): host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.Tests #445 Timeout (src/FsToolkit.ErrorHandling/TaskValidationCE.fs:475 `Error e` -> `Ok(Unchecked.defaultof<_>)`): host killed; restarted
- FsToolkit.ErrorHandling.Tests #446 RuntimeError (src/FsToolkit.ErrorHandling/TaskValidationCE.fs:476 `true` -> `false`): host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.Tests #447 Timeout (src/FsToolkit.ErrorHandling/TaskValidationCE.fs:481 `(^Awaiter: (member get_IsCompleted: unit -> bool) awaiter)` -> `not ((^Awaiter: (member get_IsCompleted: unit -> bool) awaiter))`): host killed; restarted
- FsToolkit.ErrorHandling.Tests #449 Timeout (src/FsToolkit.ErrorHandling/TaskValidationCE.fs:600 `(^Awaiter: (member get_IsCompleted: unit -> bool) (awaiter))` -> `not ((^Awaiter: (member get_IsCompleted: unit -> bool) (awaiter)))`): host killed; restarted
- FsToolkit.ErrorHandling.Tests #456 Timeout (src/FsToolkit.ErrorHandling/TaskValueOptionCE.fs:29 `true` -> `false`): host killed; restarted
- FsToolkit.ErrorHandling.Tests #457 Timeout (src/FsToolkit.ErrorHandling/TaskValueOptionCE.fs:30 `false` -> `true`): host killed; restarted
- FsToolkit.ErrorHandling.Tests #458 RuntimeError (src/FsToolkit.ErrorHandling/TaskValueOptionCE.fs:66 `true` -> `false`): host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.Tests #459 RuntimeError (src/FsToolkit.ErrorHandling/TaskValueOptionCE.fs:72 `true` -> `false`): host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.Tests #460 Timeout (src/FsToolkit.ErrorHandling/TaskValueOptionCE.fs:304 `sm.Data.IsTaskCompleted` -> `not (sm.Data.IsTaskCompleted)`): host killed; restarted
- FsToolkit.ErrorHandling.Tests #461 RuntimeError (src/FsToolkit.ErrorHandling/TaskValueOptionCE.fs:306 `step` -> `not (step)`): host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.Tests #465 Timeout (src/FsToolkit.ErrorHandling/TaskValueOptionCE.fs:573 `(^Awaiter: (member get_IsCompleted: unit -> bool) (awaiter))` -> `not ((^Awaiter: (member get_IsCompleted: unit -> bool) (awaiter)))`): host killed; restarted
- FsToolkit.ErrorHandling.Tests #467 RuntimeError (src/FsToolkit.ErrorHandling/TaskValueOptionCE.fs:666 `true` -> `false`): host crashed (exit 134, MtpServerConnectionClosedException); restarted
- FsToolkit.ErrorHandling.Tests #468 Timeout (src/FsToolkit.ErrorHandling/TaskValueOptionCE.fs:670 `awaiter.IsCompleted` -> `not (awaiter.IsCompleted)`): host killed; restarted
- FsToolkit.ErrorHandling.Tests #471 Timeout (src/FsToolkit.ErrorHandling/Validation.fs:10 `Error [ error ]` -> `Ok(Unchecked.defaultof<_>)`): host killed; restarted
- FsToolkit.ErrorHandling.Tests #485 Timeout (src/FsToolkit.ErrorHandling/ValidationCE.fs:85 `false` -> `true`): host killed; restarted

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
