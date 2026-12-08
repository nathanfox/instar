# Survivor sample: fstoolkit

20 of 20 survivors, drawn with `Random(1)`. Verdicts are filled in by hand.

## #144 src/FsToolkit.ErrorHandling/Option.fs:55:22 Option: `None` -> `Some(Unchecked.defaultof<_>)`

```fsharp
    52          (input: option<'input>)
    53          : Result<'okOutput option, 'error> =
    54          match input with
>   55          | None -> Ok None
    56          | Some v ->
    57              binder v
```

- **Verdict:** TODO
- **Evidence:** TODO

## #204 src/FsToolkit.ErrorHandling/Req.fs:144:5 ModuleFunction: `Seq.tryHead` -> `Seq.tryLast`

```fsharp
   141  /// <param name="xs">The sequence to check.</param>
   142  /// <returns>An <c>Ok</c> result containing the first item of the sequence if it exists, otherwise an <c>Error</c> result with the specified error value.</returns>
   143  let inline head (error: 'error) (xs: #seq<'ok>) : Result<'ok, 'error> =
>  144      Seq.tryHead xs
   145      |> some error
   146  
```

- **Verdict:** TODO
- **Evidence:** TODO

## #340 src/FsToolkit.ErrorHandling/Task.FSharpCore11.fs:69:24 Equality: `=` -> `<>`

```fsharp
    66  #if NET11_0_OR_GREATER
    67          Task.bind binder task
    68  #else
>   69          if task.Status = TaskStatus.RanToCompletion then
    70              try
    71                  binder task.Result
```

- **Verdict:** TODO
- **Evidence:** TODO

## #342 src/FsToolkit.ErrorHandling/Task.FSharpCore11.fs:122:24 Equality: `=` -> `<>`

```fsharp
   119  #if NET11_0_OR_GREATER
   120          Task.ignore<'T> task
   121  #else
>  122          if task.Status = TaskStatus.RanToCompletion then
   123              empty
   124          else
```

- **Verdict:** TODO
- **Evidence:** TODO

## #354 src/FsToolkit.ErrorHandling/Task.FSharpCore11.fs:314:57 Boolean: `false` -> `true`

```fsharp
   311  
   312                              while index < req.Length
   313                                    && not innerCts.IsCancellationRequested do
>  314                                  let mutable completed = false
   315  
   316                                  try
```

- **Verdict:** TODO
- **Evidence:** TODO

## #422 src/FsToolkit.ErrorHandling/TaskResultOptionCE.fs:90:16 Conditional: `awaiter.IsCompleted` -> `not (awaiter.IsCompleted)`

```fsharp
    87                  ))
    88  
    89              // shortcut to continue immediately
>   90              if awaiter.IsCompleted then
    91                  cont.Invoke(&sm)
    92              else
```

- **Verdict:** TODO
- **Evidence:** TODO

## #503 src/FsToolkit.ErrorHandling.IcedTasks/CancellableTaskOptionBuilderBase.fs:251:16 Conditional: `Awaiter.IsCompleted awaiter` -> `not (Awaiter.IsCompleted awaiter)`

```fsharp
   248                  )
   249  
   250              // shortcut to continue immediately
>  251              if Awaiter.IsCompleted awaiter then
   252                  cont.Invoke(&sm)
   253              else
```

- **Verdict:** TODO
- **Evidence:** TODO

## #505 src/FsToolkit.ErrorHandling.IcedTasks/CancellableTaskOptionBuilderBase.fs:570:20 Conditional: `Awaiter.IsCompleted awaiter` -> `not (Awaiter.IsCompleted awaiter)`

```fsharp
   567                      )
   568  
   569                  // shortcut to continue immediately
>  570                  if Awaiter.IsCompleted awaiter then
   571                      cont.Invoke(&sm)
   572                  else
```

- **Verdict:** TODO
- **Evidence:** TODO

## #507 src/FsToolkit.ErrorHandling.IcedTasks/CancellableTaskOptionBuilderBase.fs:683:20 Conditional: `Awaiter.IsCompleted awaiter` -> `not (Awaiter.IsCompleted awaiter)`

```fsharp
   680                      )
   681  
   682                  // shortcut to continue immediately
>  683                  if Awaiter.IsCompleted awaiter then
   684                      cont.Invoke(&sm)
   685                  else
```

- **Verdict:** TODO
- **Evidence:** TODO

## #511 src/FsToolkit.ErrorHandling.IcedTasks/CancellableTaskOptionBuilderBase.fs:854:20 Conditional: `Awaiter.IsCompleted awaiter` -> `not (Awaiter.IsCompleted awaiter)`

```fsharp
   851                      )
   852  
   853                  // shortcut to continue immediately
>  854                  if Awaiter.IsCompleted awaiter then
   855                      cont.Invoke(&sm)
   856                  else
```

- **Verdict:** TODO
- **Evidence:** TODO

## #523 src/FsToolkit.ErrorHandling.IcedTasks/CancellableTaskResultBuilderBase.fs:259:16 Conditional: `Awaiter.IsCompleted awaiter` -> `not (Awaiter.IsCompleted awaiter)`

```fsharp
   256                  )
   257  
   258              // shortcut to continue immediately
>  259              if Awaiter.IsCompleted awaiter then
   260                  cont.Invoke(&sm)
   261              else
```

- **Verdict:** TODO
- **Evidence:** TODO

## #525 src/FsToolkit.ErrorHandling.IcedTasks/CancellableTaskResultBuilderBase.fs:607:20 Conditional: `Awaiter.IsCompleted awaiter` -> `not (Awaiter.IsCompleted awaiter)`

```fsharp
   604                      )
   605  
   606                  // shortcut to continue immediately
>  607                  if Awaiter.IsCompleted awaiter then
   608                      cont.Invoke(&sm)
   609                  else
```

- **Verdict:** TODO
- **Evidence:** TODO

## #526 src/FsToolkit.ErrorHandling.IcedTasks/CancellableTaskResultBuilderBase.fs:614:21 Boolean: `false` -> `true`

```fsharp
   611                          (awaiter :> ICriticalNotifyCompletion)
   612  
   613                      sm.ResumptionDynamicInfo.ResumptionFunc <- cont
>  614                      false
   615  
   616              /// <summary>Creates A CancellableTask that runs computation, and when
```

- **Verdict:** TODO
- **Evidence:** TODO

## #527 src/FsToolkit.ErrorHandling.IcedTasks/CancellableTaskResultBuilderBase.fs:738:20 Conditional: `Awaiter.IsCompleted awaiter` -> `not (Awaiter.IsCompleted awaiter)`

```fsharp
   735                          ))
   736  
   737                  // shortcut to continue immediately
>  738                  if Awaiter.IsCompleted awaiter then
   739                      cont.Invoke(&sm)
   740                  else
```

- **Verdict:** TODO
- **Evidence:** TODO

## #528 src/FsToolkit.ErrorHandling.IcedTasks/CancellableTaskResultBuilderBase.fs:745:21 Boolean: `false` -> `true`

```fsharp
   742                          (awaiter :> ICriticalNotifyCompletion)
   743  
   744                      sm.ResumptionDynamicInfo.ResumptionFunc <- cont
>  745                      false
   746  
   747              /// <summary>Creates A CancellableTask that runs computation, and when
```

- **Verdict:** TODO
- **Evidence:** TODO

## #531 src/FsToolkit.ErrorHandling.IcedTasks/CancellableTaskResultBuilderBase.fs:931:20 Conditional: `Awaiter.IsCompleted awaiter` -> `not (Awaiter.IsCompleted awaiter)`

```fsharp
   928                          ))
   929  
   930                  // shortcut to continue immediately
>  931                  if Awaiter.IsCompleted awaiter then
   932                      cont.Invoke(&sm)
   933                  else
```

- **Verdict:** TODO
- **Evidence:** TODO

## #574 src/FsToolkit.ErrorHandling.IcedTasks/CancellableValueTaskOptionCE.fs:250:16 Conditional: `Awaiter.IsCompleted awaiter` -> `not (Awaiter.IsCompleted awaiter)`

```fsharp
   247                  )
   248  
   249              // shortcut to continue immediately
>  250              if Awaiter.IsCompleted awaiter then
   251                  cont.Invoke(&sm)
   252              else
```

- **Verdict:** TODO
- **Evidence:** TODO

## #576 src/FsToolkit.ErrorHandling.IcedTasks/CancellableValueTaskOptionCE.fs:572:20 Conditional: `Awaiter.IsCompleted awaiter` -> `not (Awaiter.IsCompleted awaiter)`

```fsharp
   569                      )
   570  
   571                  // shortcut to continue immediately
>  572                  if Awaiter.IsCompleted awaiter then
   573                      cont.Invoke(&sm)
   574                  else
```

- **Verdict:** TODO
- **Evidence:** TODO

## #578 src/FsToolkit.ErrorHandling.IcedTasks/CancellableValueTaskOptionCE.fs:685:20 Conditional: `Awaiter.IsCompleted awaiter` -> `not (Awaiter.IsCompleted awaiter)`

```fsharp
   682                      )
   683  
   684                  // shortcut to continue immediately
>  685                  if Awaiter.IsCompleted awaiter then
   686                      cont.Invoke(&sm)
   687                  else
```

- **Verdict:** TODO
- **Evidence:** TODO

## #582 src/FsToolkit.ErrorHandling.IcedTasks/CancellableValueTaskOptionCE.fs:860:20 Conditional: `Awaiter.IsCompleted awaiter` -> `not (Awaiter.IsCompleted awaiter)`

```fsharp
   857                      )
   858  
   859                  // shortcut to continue immediately
>  860                  if Awaiter.IsCompleted awaiter then
   861                      cont.Invoke(&sm)
   862                  else
```

- **Verdict:** TODO
- **Evidence:** TODO

