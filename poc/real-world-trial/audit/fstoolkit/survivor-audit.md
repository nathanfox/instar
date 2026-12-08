# Survivor audit: FsToolkit.ErrorHandling

- **Run:** `results/fstoolkit/20261208-092004` (per-test selection; the full-suite run `20261208-080753` agrees on
  every survivor)
- **Sample:** all 20 survivors (`survivor-sample.md` in the run folder)
- **Method:** [`probe.fsx`](probe.fsx) calls the *instrumented* `FsToolkit.ErrorHandling` and `IcedTasks` builds from
  the trial, once with no mutant and once with `INSTAR_ACTIVE=<id>` ([`../run-probe.sh`](../run-probe.sh)). Raw output:
  [`probe-output.txt`](probe-output.txt). Every one of the 20 differs.

## Result

| Verdict | Count | Mutants |
|---|---|---|
| Real test gap | 20 | all |
| Equivalent | 0 | |
| Tool error | 0 | |

15 of the 20 are in one place: the `BindDynamic` members of the task-like builders, and 13 of those change only
whether the caller blocks. They are real but narrow; see below.

## Ordinary gaps (5)

| # | Site | Mutant | Observable difference (probe) |
|---|---|---|---|
| 144 | `Option.fs:55` | `traverseResult`: `None -> Ok None` → `Ok (Some default)` | `Option.traverseResult Ok None` gives `Ok (Some 0)` |
| 204 | `Req.fs:144` | `Seq.tryHead` → `Seq.tryLast` | `Req.head "e" [1; 2; 3]` gives `Ok 3` |
| 340 | `Task.FSharpCore11.fs:69` | `Task.bind`: `Status = RanToCompletion` → `<>` | Binding a faulted task faults with `AggregateException` instead of the original exception; binding a canceled task faults instead of staying Canceled |
| 342 | `Task.FSharpCore11.fs:122` | `Task.ignore`: `=` → `<>` | `Task.ignore` on a faulted task completes successfully: the fault is swallowed |
| 354 | `Task.FSharpCore11.fs:314` | `parallelLimit`: `let mutable completed = false` → `true` | A failing computation no longer cancels its siblings; the documented behaviour. A sibling waiting on its token keeps the whole task running (still running after 3 s) |

The tests reach these lines only through the fast path (an already completed task, a single-element or empty
sequence) or never with a failing sibling.

## Dynamic-path gaps (15)

`BindDynamic` is the fallback each builder uses when a CE isn't compiled to a state machine. The tests run it: the
library's own Debug build and the test assemblies call `RunDynamic` from 44 methods, and the instrumented and plain
builds compile exactly the same set (58 state machines, 44 `RunDynamic` callers in both, counted from the
assemblies' metadata). So this isn't an instrumentation artefact. But the tests only ever bind an awaiter that has
*already completed* on that path.

| Mutants | Mutant | Observable difference |
|---|---|---|
| #526, #528 (CancellableTaskResult) | `return false` (suspend) → `true` | Binding a pending task finishes the CE at once with the default result: `Ok 0` instead of `Ok 42` |
| #422 (TaskResultOption), #503, #505, #507, #511 (CancellableTaskOption), #523, #525, #527, #531 (CancellableTaskResult), #574, #576, #578, #582 (CancellableValueTaskOption) | `if IsCompleted then continue else suspend` → negated | Binding a pending task blocks the caller inside `GetResult` until the task completes, instead of returning a pending task. The result is the same, so only a test that checks the caller isn't blocked (or one where the awaited task waits on the caller, which deadlocks) can kill it |

The probe binds a `TaskCompletionSource` that completes after one second: "start returned promptly" is `True`
without the mutant and `False` with each of the 13. For each builder, all four `BindDynamic` variants (Result or
Option awaiter from a token, plain awaiter from a token, plain awaiter, Result or Option awaiter) were probed.

The 13 blocking mutants are the closest the trial came to equivalent: an assertion on a result can't see them. They
are killable, but a test author could reasonably decide they aren't worth a test.
