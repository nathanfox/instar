# Survivor sample: fstoolkit

14 of 14 survivors, drawn with `Random(1)`. Verdicts are filled in by hand.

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

