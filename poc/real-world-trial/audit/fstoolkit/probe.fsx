// FsToolkit survivor probes. Run through ../run-probe.sh: once with no mutant, once per INSTAR_ACTIVE=<id>.
// References the instrumented build copied to out/audit-bin (inline functions carry their instrumented bodies).
#r "../../out/audit-bin/fstoolkit-iced/Instar.MutantControl.dll"
#r "../../out/audit-bin/fstoolkit-iced/FsToolkit.ErrorHandling.dll"
#r "../../out/audit-bin/fstoolkit-iced/IcedTasks.dll"
#r "../../out/audit-bin/fstoolkit-iced/FsToolkit.ErrorHandling.IcedTasks.dll"

open System
open System.Threading
open System.Threading.Tasks
open FsToolkit.ErrorHandling

let show name (f: unit -> obj) =
    let v = try f () with e -> box $"threw {e.GetType().Name}"
    printfn "== %s" name
    printfn "%A" v

let status (t: Task) =
    try t.Wait(3000) |> ignore with _ -> ()
    match t.Status with
    | TaskStatus.Faulted -> $"Faulted({t.Exception.InnerException.GetType().Name})"
    | s -> string s

// #144 Option.traverseResult on None
show "traverseResult None" (fun () -> box (Option.traverseResult (fun (x: int) -> Ok x) None : Result<int option, string>))
// #204 Req.head on several items
show "Req.head [1;2;3]" (fun () -> box (Req.head "empty" [ 1; 2; 3 ]))
// #340 Task.bind on a faulted task: the error should stay the original exception
show "Task.bind faulted" (fun () ->
    let t = Task.FromException<int>(InvalidOperationException "boom") |> Task.bind (fun x -> Task.FromResult(x + 1))
    box (status t))
show "Task.bind canceled" (fun () ->
    let t = Task.FromCanceled<int>(CancellationToken(true)) |> Task.bind (fun x -> Task.FromResult(x + 1))
    box (status t))
// #342 Task.ignore on a faulted task: the fault should survive
show "Task.ignore faulted" (fun () -> box (status (Task.FromException<int>(InvalidOperationException "boom") |> Task.ignore<int>)))
// #354 Task.parallelLimit: a failing computation should cancel its siblings
show "parallelLimit cancels" (fun () ->
    let comps = [
        fun (_: CancellationToken) -> task {
            do! Task.Delay 50
            return (failwith "boom" : int) }
        fun (ct: CancellationToken) -> task {
            do! Task.Delay(Timeout.Infinite, ct)
            return 0 } ]
    let t = Task.parallelLimit 2 CancellationToken.None comps
    let done_ = (try t.Wait 3000 with _ -> true)
    box (if done_ then status t else "still running after 3 s"))

// Dynamic builders, as the test helpers define them: run the CE through RunDynamic
type DynTaskResultOption() =
    inherit TaskResultOptionCE.TaskResultOptionBuilder()
    member _.Run(code) = TaskResultOptionCE.TaskResultOptionBuilder.RunDynamic(code)
let dynTRO = DynTaskResultOption()

type DynCancellableTaskResult() =
    inherit CancellableTaskResultCE.CancellableTaskResultBuilder()
    member inline _.Run(code) = CancellableTaskResultCE.CancellableTaskResultBuilder.RunDynamic(code)
let dynCTR = DynCancellableTaskResult()

/// Starts a CE whose first bind awaits a task that is not yet complete, completes it after 1 s, and reports whether
/// starting returned promptly (it should: the CE is suspended) and the final result.
let boundLater (start: TaskCompletionSource<'a> -> Task<'r>) (value: 'a) =
    let tcs = TaskCompletionSource<'a>(TaskCreationOptions.RunContinuationsAsynchronously)
    let starter = Task.Factory.StartNew<Task<'r>>(Func<Task<'r>>(fun () -> start tcs))
    let prompt = starter.Wait 1000
    tcs.SetResult value
    let r = if starter.Wait 3000 && starter.Result.Wait 3000 then sprintf "%A" starter.Result.Result else "no result in 3 s"
    $"start returned promptly={prompt}; result {r}"

// #422 TaskResultOption.BindDynamic
show "dyn TRO bind pending" (fun () ->
    box (boundLater (fun tcs -> dynTRO { let! x = tcs.Task in return x + 1 }) (Ok(Some 41) : Result<int option, string>)))
// #523 CancellableTaskResult BindDynamic (Result awaiter from a token)
show "dyn CTR bind Result pending" (fun () ->
    box (boundLater (fun (tcs: TaskCompletionSource<Result<int, string>>) ->
        let inner: CancellableTaskResult<int, string> = fun _ -> tcs.Task
        (dynCTR { let! x = inner in return x + 1 } : CancellableTaskResult<int, string>) CancellationToken.None) (Ok 41)))
// #525, #526 CancellableTaskResult BindDynamic (plain awaiter from a token)
show "dyn CTR bind T pending" (fun () ->
    box (boundLater (fun (tcs: TaskCompletionSource<int>) -> (dynCTR { let! x = fun (_: CancellationToken) -> tcs.Task in return x + 1 } : CancellableTaskResult<int, string>) CancellationToken.None) 41))
// #527, #528 CancellableTaskResult BindDynamic (plain awaiter, direct)
show "dyn CTR bind Task pending" (fun () ->
    box (boundLater (fun (tcs: TaskCompletionSource<int>) -> (dynCTR { let! x = tcs.Task in return x + 1 } : CancellableTaskResult<int, string>) CancellationToken.None) 41))
// #531 CancellableTaskResult BindDynamic (Result awaiter, direct)
show "dyn CTR bind Task<Result>" (fun () ->
    box (boundLater (fun tcs -> (dynCTR { let! x = tcs.Task in return x + 1 } : CancellableTaskResult<int, string>) CancellationToken.None) (Ok 41 : Result<int, string>)))

// The same four BindDynamic variants in the Option builders: #503, #505, #507, #511 (CancellableTaskOption) and
// #574, #576, #578, #582 (CancellableValueTaskOption)
type DynCancellableTaskOption() =
    inherit CancellableTaskOptionCE.CancellableTaskOptionBuilder()
    member inline _.Run(code) = CancellableTaskOptionCE.CancellableTaskOptionBuilder.RunDynamic(code)
let dynCTO = DynCancellableTaskOption()

type DynCancellableValueTaskOption() =
    inherit CancellableValueTaskOptionCE.CancellableValueTaskOptionBuilder()
    member inline _.Run(code) = CancellableValueTaskOptionCE.CancellableValueTaskOptionBuilder.RunDynamic(code)
let dynCVTO = DynCancellableValueTaskOption()

show "dyn CTO bind Option pending" (fun () ->
    box (boundLater (fun (tcs: TaskCompletionSource<int option>) ->
        let inner: CancellableTaskOptionBuilderBase.CancellableTaskOption<int> = fun _ -> tcs.Task
        (dynCTO { let! x = inner in return x + 1 } : CancellableTaskOptionBuilderBase.CancellableTaskOption<int>) CancellationToken.None) (Some 41)))
show "dyn CTO bind T pending" (fun () ->
    box (boundLater (fun (tcs: TaskCompletionSource<int>) ->
        (dynCTO { let! x = fun (_: CancellationToken) -> tcs.Task in return x + 1 } : CancellableTaskOptionBuilderBase.CancellableTaskOption<int>) CancellationToken.None) 41))
show "dyn CTO bind Task pending" (fun () ->
    box (boundLater (fun (tcs: TaskCompletionSource<int>) ->
        (dynCTO { let! x = tcs.Task in return x + 1 } : CancellableTaskOptionBuilderBase.CancellableTaskOption<int>) CancellationToken.None) 41))
show "dyn CTO bind Task<Option>" (fun () ->
    box (boundLater (fun (tcs: TaskCompletionSource<int option>) ->
        (dynCTO { let! x = tcs.Task in return x + 1 } : CancellableTaskOptionBuilderBase.CancellableTaskOption<int>) CancellationToken.None) (Some 41)))

let vt (f: CancellationToken -> ValueTask<'a>) = fun ct -> (f ct).AsTask()
show "dyn CVTO bind Option pending" (fun () ->
    box (boundLater (fun (tcs: TaskCompletionSource<int option>) ->
        let inner: CancellableValueTaskOptionCE.CancellableValueTaskOption<int> = fun _ -> ValueTask<int option>(tcs.Task)
        vt (dynCVTO { let! x = inner in return x + 1 }) CancellationToken.None) (Some 41)))
show "dyn CVTO bind T pending" (fun () ->
    box (boundLater (fun (tcs: TaskCompletionSource<int>) ->
        vt (dynCVTO { let! x = fun (_: CancellationToken) -> tcs.Task in return x + 1 }) CancellationToken.None) 41))
show "dyn CVTO bind Task pending" (fun () ->
    box (boundLater (fun (tcs: TaskCompletionSource<int>) ->
        vt (dynCVTO { let! x = tcs.Task in return x + 1 }) CancellationToken.None) 41))
show "dyn CVTO bind Task<Option>" (fun () ->
    box (boundLater (fun (tcs: TaskCompletionSource<int option>) ->
        vt (dynCVTO { let! x = tcs.Task in return x + 1 }) CancellationToken.None) (Some 41)))
