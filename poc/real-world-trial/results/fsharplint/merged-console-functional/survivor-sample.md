# Survivor sample: fsharplint

20 of 171 survivors, drawn with `Random(1)`. Verdicts are filled in by hand.

## #72 src/FSharpLint.Core/Application/Configuration.fs:49:39 Bitwise: `|||` -> `&&&`

```fsharp
    46              let converterType = typedefof<SimpleDUConverter<_>>
    47              Activator.CreateInstance(
    48                  converterType.MakeGenericType(Array.singleton typeToConvert),
>   49                  BindingFlags.Instance ||| BindingFlags.Public,
    50                  binder=null,
    51                  args=Array.empty,
```

- **Verdict:** TODO
- **Evidence:** TODO

## #290 src/FSharpLint.Core/Framework/AbstractSyntaxArray.fs:227:9 Bitwise: `^^^` -> `&&&`

```fsharp
   224              getHashCode fieldNamesHash (rest @ fields)
   225          | [] -> 0
   226          | _ :: rest -> getHashCode acc rest
>  227          ^^^ acc
   228  
   229      [<Struct; NoEquality; NoComparison>]
```

- **Verdict:** TODO
- **Evidence:** TODO

## #346 src/FSharpLint.Core/Framework/AstInfo.fs:50:17 String: `"op_LeftShift"` -> `""`

```fsharp
    47                  "op_BitwiseAnd"
    48                  "op_BitwiseOr"
    49                  "op_ExclusiveOr"
>   50                  "op_LeftShift"
    51                  "op_LogicalNot"
    52                  "op_RightShift"
```

- **Verdict:** TODO
- **Evidence:** TODO

## #359 src/FSharpLint.Core/Framework/AstInfo.fs:63:17 String: `"op_LessThan"` -> `""`

```fsharp
    60                  "op_Equality"
    61                  "op_Inequality"
    62                  "op_GreaterThanOrEqual"
>   63                  "op_LessThan"
    64                  "op_GreaterThan"
    65                  "op_PipeRight"
```

- **Verdict:** TODO
- **Evidence:** TODO

## #415 src/FSharpLint.Core/Framework/AstInfo.fs:134:45 Logical: `&&` -> `||`

```fsharp
   131          if Set.contains identifier operatorIdentifiers then
   132              true
   133          else
>  134              if identifier.StartsWith("op_") && identifier.Length > 3 then
   135                  let identifier = identifier.Substring(3)
   136  
```

- **Verdict:** TODO
- **Evidence:** TODO

## #434 src/FSharpLint.Core/Framework/HintParser.fs:207:27 String: `"\"\""` -> `""`

```fsharp
   204                    pnonescapechars
   205                    pnewline
   206                    pchar '\\'
>  207                    pstring "\"\"" >>% '"' ]
   208  
   209          let pverbatimstring: Parser<string, unit> =
```

- **Verdict:** TODO
- **Evidence:** TODO

## #443 src/FSharpLint.Core/Framework/HintParser.fs:287:28 String: `"uy"` -> `""`

```fsharp
   284  
   285          let pbyte: Parser<Constant, unit> =
   286              pint
>  287              .>> skipString "uy"
   288              |>> (charListToString >> byte >> Byte)
   289  
```

- **Verdict:** TODO
- **Evidence:** TODO

## #580 src/FSharpLint.Core/Framework/ParseFile.fs:54:40 Option: `Some(typeCheckResults)` -> `None`

```fsharp
    51                  {
    52                      Text = source
    53                      Ast = parseResults.ParseTree
>   54                      TypeCheckResults = Some(typeCheckResults)
    55                      ProjectCheckResults = None
    56                      File = file
```

- **Verdict:** TODO
- **Evidence:** TODO

## #625 src/FSharpLint.Core/Framework/Utilities.fs:86:21 Equality: `=` -> `<>`

```fsharp
    83      
    84      [<TailCall>]
    85      let rec private findLineStart (str: string) (lineNumber:int) currLine (currPos:int) =
>   86          if currLine = lineNumber then Some currPos
    87          else
    88              let nextLinePos = str.IndexOf('\n', currPos)
```

- **Verdict:** TODO
- **Evidence:** TODO

## #678 src/FSharpLint.Core/Rules/Conventions/Binding/FavourAsKeyword.fs:54:18 String: `"FavourAsKeyword"` -> `""`

```fsharp
    51  
    52  let rule =
    53      AstNodeRule
>   54          { Name = "FavourAsKeyword"
    55            Identifier = Identifiers.FavourAsKeyword
    56            RuleConfig = { AstNodeRuleConfig.Runner = runner; Cleanup = ignore } }
```

- **Verdict:** TODO
- **Evidence:** TODO

## #685 src/FSharpLint.Core/Rules/Conventions/Binding/FavourIgnoreOverLetWild.fs:50:20 String: `"FavourIgnoreOverLetWild"` -> `""`

```fsharp
    47  let rule =
    48      AstNodeRule
    49          {
>   50              Name = "FavourIgnoreOverLetWild"
    51              Identifier = Identifiers.FavourIgnoreOverLetWild
    52              RuleConfig =
```

- **Verdict:** TODO
- **Evidence:** TODO

## #997 src/FSharpLint.Core/Rules/Conventions/Naming/AsynchronousFunctionNames.fs:97:20 String: `"AsynchronousFunctionNames"` -> `""`

```fsharp
    94  let rule config =
    95      AstNodeRule
    96          {
>   97              Name = "AsynchronousFunctionNames"
    98              Identifier = Identifiers.AsynchronousFunctionNames
    99              RuleConfig =
```

- **Verdict:** TODO
- **Evidence:** TODO

## #1213 src/FSharpLint.Core/Rules/Conventions/NoMutatorFunctions.fs:23:42 String: `"Array.sortBy"` -> `""`

```fsharp
    20      Map.ofList
    21          [
    22              ("Array.sortInPlace", Some "Array.sort")
>   23              ("Array.sortInPlaceBy", Some "Array.sortBy")
    24              ("Array.sortInPlaceWith", Some "Array.sortWith")
    25  
```

- **Verdict:** TODO
- **Evidence:** TODO

## #1215 src/FSharpLint.Core/Rules/Conventions/NoMutatorFunctions.fs:24:39 Option: `Some "Array.sortWith"` -> `None`

```fsharp
    21          [
    22              ("Array.sortInPlace", Some "Array.sort")
    23              ("Array.sortInPlaceBy", Some "Array.sortBy")
>   24              ("Array.sortInPlaceWith", Some "Array.sortWith")
    25  
    26              ("Array.set", Some "Array.updateAt")
```

- **Verdict:** TODO
- **Evidence:** TODO

## #1223 src/FSharpLint.Core/Rules/Conventions/NoMutatorFunctions.fs:29:28 Option: `None` -> `Some(Unchecked.defaultof<_>)`

```fsharp
    26              ("Array.set", Some "Array.updateAt")
    27  
    28              ("Array.fill", None)
>   29              ("Array.blit", None)
    30  
    31              ("Array2D.fill", None)
```

- **Verdict:** TODO
- **Evidence:** TODO

## #1231 src/FSharpLint.Core/Rules/Conventions/NoMutatorFunctions.fs:36:57 Option: `None` -> `Some(Unchecked.defaultof<_>)`

```fsharp
    33  
    34              // Disallowed types
    35              ("System.Collections.Generic.List.*", None)
>   36              ("System.Collections.Generic.Dictionary.*", None)
    37              ("System.Collections.Generic.HashSet.*", None)
    38              ("System.Collections.Generic.LinkedList.*", None)
```

- **Verdict:** TODO
- **Evidence:** TODO

## #1825 src/FSharpLint.Core/Rules/Hints/HintMatcher.fs:93:29 Option: `Some 1` -> `None`

```fsharp
    90          | SynExpr.InferredDowncast(_) | SynExpr.InferredUpcast(_) | SynExpr.Assert(_) | SynExpr.Fixed(_)
    91          | SynExpr.Lazy(_) | SynExpr.New(_) | SynExpr.Tuple(true (* true = struct tuple  *) , _, _, _)
    92          | SynExpr.Downcast(_) | SynExpr.Upcast(_) | SynExpr.TypeTest(_) | SynExpr.AddressOf(_)
>   93          | SynExpr.App(_) -> Some 1
    94          | _ -> None
    95  
```

- **Verdict:** TODO
- **Evidence:** TODO

## #1955 src/FSharpLint.Core/Rules/Hints/HintsHelper.fs:64:38 Arithmetic: `+` -> `-`

```fsharp
    61              | Some(var) -> 
    62                  match boundVariables.TryGetValue var with
    63                  | true, varI when isMatch varI index  -> 
>   64                      checkTrie (index + node.NumberOfChildren + 1) subTrie nodeArray boundVariables notify
    65                  | false, _ -> 
    66                      boundVariables.Add(var, index)
```

- **Verdict:** TODO
- **Evidence:** TODO

## #1983 src/FSharpLint.Core/Rules/NamingHelper.fs:95:31 Logical: `&&` -> `||`

```fsharp
    92          let diffOfRangeAgainstIdent (range:Range) = (range.EndColumn - range.StartColumn) - identifier.idText.Length
    93  
    94          let range = identifier.idRange
>   95          not range.IsSynthetic && diffOfRangeAgainstIdent range = NumberOfExpectedBackticks
    96  
    97      isDoubleBackTickedIdent >> not
```

- **Verdict:** TODO
- **Evidence:** TODO

## #2112 src/FSharpLint.Core/Rules/Smells/NoAsyncRunSynchronouslyInLibrary.fs:37:38 String: `"TestMethod"` -> `""`

```fsharp
    34              | _ -> ()
    35      }
    36  
>   37  let testMethodAttributes = [ "Test"; "TestMethod" ]
    38  let testClassAttributes = [ "TestFixture"; "TestClass" ]
    39  
```

- **Verdict:** TODO
- **Evidence:** TODO

