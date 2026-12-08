# Survivor sample: fsharplint

20 of 94 survivors, drawn with `Random(1)`. Verdicts are filled in by hand.

## #2 src/FSharpLint.Console/Program.fs:37:27 String: `"Output format of the linter."` -> `""`

```fsharp
    34      interface IArgParserTemplate with
    35          member this.Usage =
    36              match this with
>   37              | Format _ -> "Output format of the linter."
    38              | Lint _ -> "Runs FSharpLint against a file or a collection of files."
    39              | Version -> "Prints current version."
```

- **Verdict:** TODO
- **Evidence:** TODO

## #279 src/FSharpLint.Core/Application/Lint.fs:595:69 Boolean: `true` -> `false`

```fsharp
   592      /// Lints F# source code.
   593      let asyncLintSource optionalParams source =
   594          async {
>  595              let checker = FSharpChecker.Create(keepAssemblyContents=true)
   596  
   597              match! ParseFile.parseSource source checker with
```

- **Verdict:** TODO
- **Evidence:** TODO

## #296 src/FSharpLint.Core/Framework/AbstractSyntaxArray.fs:261:52 Arithmetic: `-` -> `+`

```fsharp
   258          let tryAddPossibleSkips depth =
   259              while possibleSkips.Count > 0 && possibleSkips.Peek().Depth >= depth do
   260                  let nodePosition = possibleSkips.Pop().SkipPosition
>  261                  let numberOfChildren = nodes.Count - nodePosition - 1
   262                  let parentIndex = if possibleSkips.Count > 0 then possibleSkips.Peek().SkipPosition else 0
   263                  skips.Add(TempSkip(numberOfChildren, parentIndex, nodePosition))
```

- **Verdict:** TODO
- **Evidence:** TODO

## #351 src/FSharpLint.Core/Framework/AstInfo.fs:55:17 String: `"op_AddressOf"` -> `""`

```fsharp
    52                  "op_RightShift"
    53                  "op_UnaryPlus"
    54                  "op_UnaryNegation"
>   55                  "op_AddressOf"
    56                  "op_IntegerAddressOf"
    57                  "op_BooleanAnd"
```

- **Verdict:** TODO
- **Evidence:** TODO

## #355 src/FSharpLint.Core/Framework/AstInfo.fs:59:17 String: `"op_LessThanOrEqual"` -> `""`

```fsharp
    56                  "op_IntegerAddressOf"
    57                  "op_BooleanAnd"
    58                  "op_BooleanOr"
>   59                  "op_LessThanOrEqual"
    60                  "op_Equality"
    61                  "op_Inequality"
```

- **Verdict:** TODO
- **Evidence:** TODO

## #360 src/FSharpLint.Core/Framework/AstInfo.fs:64:17 String: `"op_GreaterThan"` -> `""`

```fsharp
    61                  "op_Inequality"
    62                  "op_GreaterThanOrEqual"
    63                  "op_LessThan"
>   64                  "op_GreaterThan"
    65                  "op_PipeRight"
    66                  "op_PipeRight2"
```

- **Verdict:** TODO
- **Evidence:** TODO

## #394 src/FSharpLint.Core/Framework/AstInfo.fs:102:11 String: `"Amp"` -> `""`

```fsharp
    99            "Percent"
   100            "Dot"
   101            "Dollar"
>  102            "Amp"
   103            "Bar"
   104            "At"
```

- **Verdict:** TODO
- **Evidence:** TODO

## #438 src/FSharpLint.Core/Framework/HintParser.fs:234:24 String: `"@\""` -> `""`

```fsharp
   231              |>> (charListToString >> System.Text.Encoding.UTF8.GetBytes >> Bytes)
   232  
   233          let pverbatimbytearray: Parser<Constant, unit> =
>  234              skipString "@\""
   235              >>. many pverbatimstringchar
   236              .>> skipString "\"B"
```

- **Verdict:** TODO
- **Evidence:** TODO

## #571 src/FSharpLint.Core/Framework/HintParserUtilities.fs:364:35 Option: `None` -> `Some(Unchecked.defaultof<_>)`

```fsharp
   361              let node = { Edges = edges; MatchedHint = matchedHintsForNode }
   362              let newMapAcc = (hash, node) :: mapAcc
   363              let nextStack = CollectMapResults(matchedHints, newMapAcc, restGroups, anyMatchItems) :: restStack
>  364              getEdgesRec nextStack None
   365  
   366          | CollectAnyMatchResults(_, map, anyAcc, []) :: restStack, _ ->
```

- **Verdict:** TODO
- **Evidence:** TODO

## #594 src/FSharpLint.Core/Framework/Suppression.fs:38:41 Equality: `=` -> `<>`

```fsharp
    35          let matched = Regex.Match (line, ".*fsharplint:([a-z\-]+)\s*(.*)$")
    36          if matched.Success then
    37              let suppressionTarget =
>   38                  if matched.Groups.Count = 3 then
    39                      extractRules lowerCasedRules matched.Groups.[2].Value
    40                  else
```

- **Verdict:** TODO
- **Evidence:** TODO

## #629 src/FSharpLint.Core/Framework/Utilities.fs:89:77 Arithmetic: `+` -> `-`

```fsharp
    86          if currLine = lineNumber then Some currPos
    87          else
    88              let nextLinePos = str.IndexOf('\n', currPos)
>   89              if nextLinePos >= 0 then findLineStart str lineNumber (currLine + 1) (nextLinePos + 1)
    90              else None
    91  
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

## #813 src/FSharpLint.Core/Rules/Conventions/DiscourageStringInterpolationWithStringFormat.fs:54:14 String: `"DiscourageStringInterpolationWithStringFormat"` -> `""`

```fsharp
    51      | _ -> Array.empty
    52  
    53  let rule =
>   54      { Name = "DiscourageStringInterpolationWithStringFormat"
    55        Identifier = Identifiers.DiscourageStringInterpolationWithStringFormat
    56        RuleConfig = { AstNodeRuleConfig.Runner = runner; Cleanup = ignore } }
```

- **Verdict:** TODO
- **Evidence:** TODO

## #1062 src/FSharpLint.Core/Rules/Conventions/Naming/MemberNames.fs:39:65 Option: `None` -> `Some(Unchecked.defaultof<_>)`

```fsharp
    36          | AstNode.MemberDefinition(memberDef) ->
    37              match memberDef with
    38              | SynMemberDefn.AbstractSlot(SynValSig(_, SynIdent(identifier, _), _, _, _, _, _, _, _, _, _, _), _, _, _) ->
>   39                  Array.singleton (identifier, identifier.idText, None)
    40              | _ -> Array.empty
    41          | _ -> Array.empty
```

- **Verdict:** TODO
- **Evidence:** TODO

## #1219 src/FSharpLint.Core/Rules/Conventions/NoMutatorFunctions.fs:26:32 String: `"Array.updateAt"` -> `""`

```fsharp
    23              ("Array.sortInPlaceBy", Some "Array.sortBy")
    24              ("Array.sortInPlaceWith", Some "Array.sortWith")
    25  
>   26              ("Array.set", Some "Array.updateAt")
    27  
    28              ("Array.fill", None)
```

- **Verdict:** TODO
- **Evidence:** TODO

## #1232 src/FSharpLint.Core/Rules/Conventions/NoMutatorFunctions.fs:37:14 String: `"System.Collections.Generic.HashSet.*"` -> `""`

```fsharp
    34              // Disallowed types
    35              ("System.Collections.Generic.List.*", None)
    36              ("System.Collections.Generic.Dictionary.*", None)
>   37              ("System.Collections.Generic.HashSet.*", None)
    38              ("System.Collections.Generic.LinkedList.*", None)
    39              ("System.Collections.Generic.SortedDictionary.*", None)
```

- **Verdict:** TODO
- **Evidence:** TODO

## #2022 src/FSharpLint.Core/Rules/NamingHelper.fs:212:31 Logical: `&&` -> `||`

```fsharp
   209              |]
   210  
   211      let checkIdentifier (namingConfig:NamingConfig) (identifier:Ident) (idText:string) =
>  212          if notOperator idText && isNotDoubleBackTickedIdent identifier then
   213              checkIdentifierPart namingConfig identifier idText
   214              |> Array.map (fun (message, suggestedFix) ->
```

- **Verdict:** TODO
- **Evidence:** TODO

## #2114 src/FSharpLint.Core/Rules/Smells/NoAsyncRunSynchronouslyInLibrary.fs:38:44 String: `"TestClass"` -> `""`

```fsharp
    35      }
    36  
    37  let testMethodAttributes = [ "Test"; "TestMethod" ]
>   38  let testClassAttributes = [ "TestFixture"; "TestClass" ]
    39  
    40  let areThereTestsInSameFileOrProject (nodes: array<AbstractSyntaxArray.Node>) (maybeProjectCheckResults: FSharpCheckProjectResults option) =
```

- **Verdict:** TODO
- **Evidence:** TODO

## #2154 src/FSharpLint.Core/Rules/Smells/RaiseWithTooManyArguments/InvalidOpWithSingleArgument.fs:5:73 String: `"invalidOp"` -> `""`

```fsharp
     2  
     3  open FSharpLint.Framework.Rules
     4  
>    5  let runner = Helper.RaiseWithTooManyArguments.checkRaiseWithTooManyArgs "invalidOp" 1 "RulesInvalidOpWithSingleArgument"
     6  
     7  let rule =
```

- **Verdict:** TODO
- **Evidence:** TODO

