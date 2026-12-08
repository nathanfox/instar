# Survivor sample: argu

20 of 149 survivors, drawn with `Random(1)`. Verdicts are filled in by hand.

## #44 src/Argu/ParseResults.fs:40:40 ModuleFunction: `Array.tryLast` -> `Array.tryHead`

```fsharp
    37      let tryGetResult source (e : Expr) = e |> getResults source |> Seq.tryLast
    38      let getResult flags (e : Expr) =
    39          let id = expr2Uci e
>   40          match results.Cases[id.Tag] |> Array.tryLast, flags with
    41          | None, _ ->
    42              let aI = argInfo.Cases.Value[id.Tag]
```

- **Verdict:** TODO
- **Evidence:** TODO

## #145 src/Argu/Parsers/Cli.fs:299:43 Logical: `&&` -> `||`

```fsharp
   296                          | CliParam _ ->
   297                              // If the main type is string, then the gathered arguments here might not be main commands.
   298                              // Can detect this by observing a subsequent argument that IS recognized
>  299                              if mcp.IsLast && state.IgnoreUnrecognizedArgs
   300                              then List.iter aggregator.AppendUnrecognized args; []
   301                              else args
```

- **Verdict:** TODO
- **Evidence:** TODO

## #201 src/Argu/PreCompute.fs:95:18 String: `"int16"` -> `""`

```fsharp
    92          mkParser "byte" Byte.Parse string
    93          mkParser "sbyte" SByte.Parse string
    94  
>   95          mkParser "int16" Int16.Parse string
    96          mkParser "int" Int32.Parse string
    97          mkParser "int64" Int64.Parse string
```

- **Verdict:** TODO
- **Evidence:** TODO

## #206 src/Argu/PreCompute.fs:100:18 String: `"uint64"` -> `""`

```fsharp
    97          mkParser "int64" Int64.Parse string
    98          mkParser "uint16" UInt16.Parse string
    99          mkParser "uint" UInt32.Parse string
>  100          mkParser "uint64" UInt64.Parse string
   101  
   102          mkParser "char" Char.Parse string
```

- **Verdict:** TODO
- **Evidence:** TODO

## #273 src/Argu/PreCompute.fs:343:20 String: `"Separator"` -> `""`

```fsharp
   340              Some { Separator = sep; TolerateSpacedArguments = tolerateSpacedArguments }
   341          match unified, customAssignment, spaceOrCustomAssignment with
   342          | Some unified, None, None ->
>  343              handle "Separator" unified.Separator unified.OrSpace
   344          // Unified attribute is preferred; mixing it with the legacy ones is rejected so we don't have to define a merge policy.
   345          | Some _, _, _ ->
```

- **Verdict:** TODO
- **Evidence:** TODO

## #294 src/Argu/PreCompute.fs:404:53 Option: `None` -> `Some(Unchecked.defaultof<_>)`

```fsharp
   401              arguExn "Inherit attribute in '%O' not supported for subcommands." uci
   402  
   403      // Children need access to parent levels, but parent levels can't be created until child layers visited ...
>  404      let mutable current : UnionCaseArgInfo option = None
   405      // ... protocol is that access to parent levels is deferred via delaying calls to `getCurrent` via Lazy
   406      // i.e. if this get fails, it;s because the protocol has not been honored
```

- **Verdict:** TODO
- **Evidence:** TODO

## #308 src/Argu/PreCompute.fs:487:52 String: `"<"` -> `""`

```fsharp
   484          | [] when isMainCommand.Value ->
   485              match parsers.Value with
   486              | Primitives ps ->
>  487                  let name = ps |> Seq.map (fun p -> "<" + p.Description + ">" ) |> String.concat " "
   488                  if isRest then name + "..." else name
   489              | ListParam(_,p) -> "<" + p.Description + ">..."
```

- **Verdict:** TODO
- **Evidence:** TODO

## #329 src/Argu/PreCompute.fs:585:92 Equality: `=` -> `<>`

```fsharp
   582          |> Seq.sortBy (fun a -> a.Tag)
   583          |> Seq.toArray)
   584  
>  585      let containsSubcommands = lazy(caseInfo.Value |> Array.exists (fun c -> c.ArgumentType = ArgumentType.SubCommand))
   586      let isRequiredSubcommand = lazy(t.ContainsAttribute<RequireSubcommandAttribute>() && containsSubcommands.Value)
   587  
```

- **Verdict:** TODO
- **Evidence:** TODO

## #373 src/Argu/UnParsers.fs:43:29 Boolean: `false` -> `true`

```fsharp
    40                  yield! StringExpr.whiteSpace offset
    41                  startOfCurrentLine <- currLength + Environment.NewLine.Length
    42              yield token
>   43              isFirstToken <- false
    44          }
    45  
```

- **Verdict:** TODO
- **Evidence:** TODO

## #381 src/Argu/UnParsers.fs:78:20 Conditional: `aI.IsRest` -> `not (aI.IsRest)`

```fsharp
    75                      for p in parsers do
    76                          yield sprintf " <%s>" p.Description
    77  
>   78                  if aI.IsRest then yield "..."
    79  
    80              | OptionalParam (_,parser) ->
```

- **Verdict:** TODO
- **Evidence:** TODO

## #389 src/Argu/UnParsers.fs:138:25 String: `", "` -> `""`

```fsharp
   135      if not aI.IsCommandLineArg then () else
   136      let! start = StringExpr.currentLength
   137      yield! StringExpr.whiteSpace switchOffset
>  138      yield String.concat ", " aI.CommandLineNames
   139  
   140      match aI.ParameterInfo.Value with
```

- **Verdict:** TODO
- **Evidence:** TODO

## #391 src/Argu/UnParsers.fs:142:31 Comparison: `>` -> `>=`

```fsharp
   139  
   140      match aI.ParameterInfo.Value with
   141      | Primitives parsers when aI.IsMainCommand ->
>  142          assert(parsers.Length > 0)
   143          yield sprintf "<%s>" parsers[0].Description
   144          for i = 1 to parsers.Length - 1 do
```

- **Verdict:** TODO
- **Evidence:** TODO

## #413 src/Argu/UnParsers.fs:241:12 ModuleFunction: `Seq.filter` -> `(fun _ xs -> xs)`

```fsharp
   238  
   239      let options, subcommands =
   240          argInfo.Cases.Value
>  241          |> Seq.filter (fun aI -> not aI.IsHidden)
   242          |> Seq.filter (fun aI -> not aI.IsMainCommand)
   243          |> Seq.partition (fun aI -> aI.ArgumentType <> ArgumentType.SubCommand)
```

- **Verdict:** TODO
- **Evidence:** TODO

## #460 src/Argu/Utils.fs:94:49 Boolean: `true` -> `false`

```fsharp
    91      /// should be aware that an attribute on the case can be overridden by a later
    92      /// attribute on the same case, not by an attribute on the declaring type.
    93      member m.TryGetAttribute<'T when 'T :> Attribute> () : 'T option =
>   94          match m.GetCustomAttributes(typeof<'T>, true) |> Seq.toArray with
    95          | [||] -> None
    96          | attrs -> attrs |> Array.last :?> 'T |> Some
```

- **Verdict:** TODO
- **Evidence:** TODO

## #462 src/Argu/Utils.fs:96:29 ModuleFunction: `Array.last` -> `Array.head`

```fsharp
    93      member m.TryGetAttribute<'T when 'T :> Attribute> () : 'T option =
    94          match m.GetCustomAttributes(typeof<'T>, true) |> Seq.toArray with
    95          | [||] -> None
>   96          | attrs -> attrs |> Array.last :?> 'T |> Some
    97  
    98  type IDictionary<'K,'V> with
```

- **Verdict:** TODO
- **Evidence:** TODO

## #473 src/Argu/Utils.fs:130:63 Comparison: `>` -> `>=`

```fsharp
   127          | Some arg, Let(x, TupleGet(Var varg, _), b) when arg = varg -> aux tupledArg (x :: vars) b
   128          | None, NewUnionCase(u, []) -> u
   129          | Some a, NewUnionCase(u, [Var x]) when a = x -> u
>  130          | Some _, NewUnionCase(u, Vars args) when vars.Length > 0 && List.rev vars = args -> u
   131          | _ -> invalidArg (nameof e) (sprintf "Only union constructors are permitted in expression based queries. Got: %s" <| originalExprExcerpt ())
   132  
```

- **Verdict:** TODO
- **Evidence:** TODO

## #484 src/Argu/Utils.fs:149:20 String: `""` -> `"Instar was here"`

```fsharp
   146  //    if Environment.OSVersion.Platform = PlatformID.Win32NT then
   147          if value = null then
   148              raise (ArgumentNullException("value"))
>  149          if value = "" then
   150              "\"\""
   151          else if value |> doesStringContain invalidChars then
```

- **Verdict:** TODO
- **Evidence:** TODO

## #530 src/Argu/Utils.fs:346:21 Comparison: `>=` -> `<`

```fsharp
   343              max // No whitespace found; break at maximum length
   344          else
   345              // Find start of whitespace
>  346              while i >= 0 && Char.IsWhiteSpace text[pos + i] do
   347                  i <- i - 1
   348              // Return length of text before whitespace
```

- **Verdict:** TODO
- **Evidence:** TODO

## #541 src/Argu/Utils.fs:353:65 String: `"\n"` -> `""`

```fsharp
   350  
   351      if width < 1 then invalidArg "width" "Must be positive number."
   352  
>  353      let inputText = inputText.Replace("\r\n","\n").Replace("\r","\n")
   354      let lines = ResizeArray<string>()
   355      // Parse each line of text
```

- **Verdict:** TODO
- **Evidence:** TODO

## #559 src/Argu/Utils.fs:383:32 Arithmetic: `+` -> `-`

```fsharp
   380                  pos <- pos + len
   381  
   382                  while pos < eol && Char.IsWhiteSpace inputText[pos] do
>  383                      pos <- pos + 1
   384  
   385          pos <- next
```

- **Verdict:** TODO
- **Evidence:** TODO

