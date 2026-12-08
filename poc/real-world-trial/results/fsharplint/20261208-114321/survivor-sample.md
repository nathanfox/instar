# Survivor sample: fsharplint

20 of 92 survivors, drawn with `Random(1)`. Verdicts are filled in by hand.

## #9 src/FSharpLint.Console/Program.fs:57:50 String: `".fsx"` -> `""`

```fsharp
    54              | Lint_Config _ -> "Path to the config for the lint."
    55  // fsharplint:enable UnionCasesNames
    56  
>   57  let private validTargetFileExtensions = [ ".fs"; ".fsx"; ".fsproj"; ".sln"; ".slnx" ]
    58  /// Expands a wildcard pattern to a list of matching files.
    59  /// Supports recursive search using ** (e.g., "**/*.fs" or "src/**/*.fs")
```

- **Verdict:** TODO
- **Evidence:** TODO

## #93 src/FSharpLint.Core/Application/Configuration.fs:116:29 Boolean: `true` -> `false`

```fsharp
   113  
   114              let matched = aGlobWasCompletelyMatched && (isDirectory || (not isDirectory && List.isEmpty remaining))
   115  
>  116              if matched then true
   117              else doesGlobSeqMatchPathSeq globs isDirectory remaining updatedCurrentlyMatchingGlobs
   118          | [] -> false
```

- **Verdict:** TODO
- **Evidence:** TODO

## #223 src/FSharpLint.Core/Application/Configuration.fs:770:46 Arithmetic: `+` -> `-`

```fsharp
   767                  IndentationRule = indentationRule
   768                  NoTabCharactersRule = noTabCharactersRule
   769              }
>  770          TotalRuleCount = uint(totalRuleCount + deprecatedAllRules.Length)
   771      }
   772  
```

- **Verdict:** TODO
- **Evidence:** TODO

## #342 src/FSharpLint.Core/Framework/AstInfo.fs:46:17 String: `"op_Modulus"` -> `""`

```fsharp
    43                  "op_Division"
    44                  "op_Append"
    45                  "op_Concatenate"
>   46                  "op_Modulus"
    47                  "op_BitwiseAnd"
    48                  "op_BitwiseOr"
```

- **Verdict:** TODO
- **Evidence:** TODO

## #357 src/FSharpLint.Core/Framework/AstInfo.fs:61:17 String: `"op_Inequality"` -> `""`

```fsharp
    58                  "op_BooleanOr"
    59                  "op_LessThanOrEqual"
    60                  "op_Equality"
>   61                  "op_Inequality"
    62                  "op_GreaterThanOrEqual"
    63                  "op_LessThan"
```

- **Verdict:** TODO
- **Evidence:** TODO

## #383 src/FSharpLint.Core/Framework/AstInfo.fs:87:17 String: `"op_ArrayAssign"` -> `""`

```fsharp
    84                  "op_Dynamic"
    85                  "op_DynamicAssignment"
    86                  "op_ArrayLookup"
>   87                  "op_ArrayAssign"
    88              ]
    89  
```

- **Verdict:** TODO
- **Evidence:** TODO

## #422 src/FSharpLint.Core/Framework/HintParser.fs:50:33 ModuleFunction: `List.exists` -> `List.forall`

```fsharp
    47              >>= fun ident ->
    48                  let identStr = System.String.Join(String.Empty, ident)
    49  
>   50                  let isKeyword = List.exists ((=) identStr) FSharpKeywords.KeywordNames
    51  
    52                  if isKeyword then fail $"Unexpected keyword %s{identStr}"
```

- **Verdict:** TODO
- **Evidence:** TODO

## #536 src/FSharpLint.Core/Framework/HintParser.fs:655:31 String: `"|"` -> `""`

```fsharp
   652          // a helper function for adding infix operators to opp
   653          let addInfixOperator operator precedence associativity =
   654              let remainingOpChars =
>  655                  if operator = "|" then
   656                      notFollowedBy (pstring "]") |>> fun _ -> String.Empty
   657                  else
```

- **Verdict:** TODO
- **Evidence:** TODO

## #928 src/FSharpLint.Core/Rules/Conventions/FavourSingleton.fs:63:18 String: `"FavourSingleton"` -> `""`

```fsharp
    60      | _ -> Array.empty
    61  let rule =
    62      AstNodeRule
>   63          { Name = "FavourSingleton"
    64            Identifier = Identifiers.FavourSingleton
    65            RuleConfig =
```

- **Verdict:** TODO
- **Evidence:** TODO

## #1033 src/FSharpLint.Core/Rules/Conventions/Naming/InterfaceNames.fs:31:14 String: `"InterfaceNames"` -> `""`

```fsharp
    28                  Array.empty
    29          | _ -> Array.empty
    30  
>   31      { Name = "InterfaceNames"
    32        Identifier = Identifiers.InterfaceNames
    33        RuleConfig = { NamingRuleConfig.Config = config; GetIdentifiersToCheck = getIdentifiers } }
```

- **Verdict:** TODO
- **Evidence:** TODO

## #1095 src/FSharpLint.Core/Rules/Conventions/Naming/PublicValuesNames.fs:18:41 String: `"|"` -> `""`

```fsharp
    15                  |> Option.defaultValue false
    16  
    17              let isNotActivePattern (ident:Ident) =
>   18                  ident.idText.StartsWith("|")
    19                  |> not
    20  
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

## #1228 src/FSharpLint.Core/Rules/Conventions/NoMutatorFunctions.fs:35:14 String: `"System.Collections.Generic.List.*"` -> `""`

```fsharp
    32              ("Array2D.blit", None)
    33  
    34              // Disallowed types
>   35              ("System.Collections.Generic.List.*", None)
    36              ("System.Collections.Generic.Dictionary.*", None)
    37              ("System.Collections.Generic.HashSet.*", None)
```

- **Verdict:** TODO
- **Evidence:** TODO

## #1257 src/FSharpLint.Core/Rules/Conventions/NoMutatorFunctions.fs:87:16 ModuleFunction: `Seq.tryFind` -> `Seq.tryFindBack`

```fsharp
    84          let allSymbolUses = checkResults.GetAllUsesOfAllSymbolsInFile()
    85          let maybeSymbolUse =
    86              allSymbolUses
>   87              |> Seq.tryFind (fun symbolUse -> range = symbolUse.Range)
    88          match maybeSymbolUse with
    89          | Some symbolUse ->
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

## #1959 src/FSharpLint.Core/Rules/Hints/HintsHelper.fs:69:40 Arithmetic: `+` -> `-`

```fsharp
    66                      boundVariables.Add(var, index)
    67                      checkTrie (index + node.NumberOfChildren + 1) subTrie nodeArray boundVariables notify
    68                  | true, _ -> ()
>   69              | None -> checkTrie (index + node.NumberOfChildren + 1) subTrie nodeArray boundVariables notify
    70  
    71          List.iter (fun (var, subTrie) -> collect var subTrie) trie.Edges.AnyMatch
```

- **Verdict:** TODO
- **Evidence:** TODO

## #2028 src/FSharpLint.Core/Rules/NamingHelper.fs:261:14 Equality: `=` -> `<>`

```fsharp
   258          | Some(SynAccess.Public _) | None -> AccessControlLevel.Public
   259          | Some(SynAccess.Private _) -> AccessControlLevel.Private
   260          | Some(SynAccess.Internal _) -> AccessControlLevel.Internal
>  261      if index = 0 then state
   262      else
   263          let node = syntaxArray.[index]
```

- **Verdict:** TODO
- **Evidence:** TODO

## #2056 src/FSharpLint.Core/Rules/NamingHelper.fs:366:26 Arithmetic: `-` -> `+`

```fsharp
   363  /// Is module name implicitly created from file name?
   364  let isImplicitModule (SynModuleOrNamespace.SynModuleOrNamespace(longIdent, _, moduleKind, _, _, _, _, _range, _)) =
   365      let zeroLengthRange (range:Range) =
>  366          (range.EndColumn - range.StartColumn) = 0 && range.StartLine = range.EndLine
   367  
   368      // Check the identifiers in the module name have no length.
```

- **Verdict:** TODO
- **Evidence:** TODO

## #2111 src/FSharpLint.Core/Rules/Smells/NoAsyncRunSynchronouslyInLibrary.fs:37:30 String: `"Test"` -> `""`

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

