# Survivor audit: FSharpLint

- **Run:** `.vm-runs/20261217-120304/results/fsharplint-estimate-first/runs/20261217-121237/mutation-report.json` (VM session 15, 2026-12-17; not in git)
- **Sample:** 20 of 766 survivors, drawn by `acceptance/sample-survivors.fsx` with seed 1
- **Ids:** 126 192 200 209 271 366 573 707 728 729 1040 1153 1285 1318 1379 1541 1738 1756 2065 2164
- **Result:** 19 real gaps, 1 equivalent, no tool errors
- **Probes:** `probe.fsx` (FSharpLint.Core.Tests) and, for #271, `probe-project.fsx` (FSharpLint.FunctionalTest), run 2026-12-17 on the run's own instrumented builds

Each survivor gets one verdict:

- **Real gap:** a test could kill it. Shown by a probe through the public API: the same calls, with and without the
  mutant, give different results (`acceptance/run-probe.sh`, on the run's own instrumented build).
- **Equivalent:** no test can. Argued from the code, naming what makes it so; a probe that shows no difference
  isn't an argument.
- **Tool error:** the tests do kill it, or the mutant isn't the change reported. Each is a bug to fix before the
  run can be a reference.

## 1. #126 `src/FSharpLint.Core/Application/Configuration.fs:585:28`

- **Change:** Option, `None` → `Some(Unchecked.defaultof<_>)`
- **In:** `Zero`
- **Ran:** tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: 1 tests, 0 failed
- **Tests that reach it:** FSharpLint.Core.Tests, 1: `Camel case JSON config correctly parsed into expected config records`

```diff
         TypedItemSpacing = None
         TypePrefixing = None
         UnionDefinitionIndentation = None
         ModuleDeclSpacing = None
         ClassMemberSpacing = None
         TupleCommaSpacing = None
-        TupleIndentation = None
+        TupleIndentation = Some(Unchecked.defaultof<_>)
         TupleParentheses = None
         PatternMatchClausesOnNewLine = None
         PatternMatchOrClausesOnNewLine = None
         PatternMatchClauseIndentation = None
         PatternMatchExpressionIndentation = None
         RecursiveAsyncFunction = None
```

- **Verdict:** Real gap
- **Evidence:** `Configuration.Zero.TupleIndentation`, public, is `Some null` instead of `None`. The one test that reaches `Zero` compares other fields.

## 2. #192 `src/FSharpLint.Core/Application/Configuration.fs:651:29`

- **Change:** Option, `None` → `Some(Unchecked.defaultof<_>)`
- **In:** `Zero`
- **Ran:** tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: 1 tests, 0 failed
- **Tests that reach it:** FSharpLint.Core.Tests, 1: `Camel case JSON config correctly parsed into expected config records`

```diff
         NestedFunctionNames = None 
         MaxNumberOfItemsInTuple = None
         MaxNumberOfFunctionParameters = None
         MaxNumberOfMembers = None
         MaxNumberOfBooleanOperatorsInCondition = None
         FavourIgnoreOverLetWild = None
-        FavourTypedIgnore = None
+        FavourTypedIgnore = Some(Unchecked.defaultof<_>)
         WildcardNamedWithAsPattern = None
         UselessBinding = None
         TupleOfWildcards = None
         Indentation = None
         MaxCharactersOnLine = None
         TrailingWhitespaceOnLine = None
```

- **Verdict:** Real gap
- **Evidence:** As #126, for `Configuration.Zero.FavourTypedIgnore`.

## 3. #200 `src/FSharpLint.Core/Application/Configuration.fs:659:33`

- **Change:** Option, `None` → `Some(Unchecked.defaultof<_>)`
- **In:** `Zero`
- **Ran:** tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: 1 tests, 0 failed
- **Tests that reach it:** FSharpLint.Core.Tests, 1: `Camel case JSON config correctly parsed into expected config records`

```diff
         UselessBinding = None
         TupleOfWildcards = None
         Indentation = None
         MaxCharactersOnLine = None
         TrailingWhitespaceOnLine = None
         MaxLinesInFile = None
-        TrailingNewLineInFile = None
+        TrailingNewLineInFile = Some(Unchecked.defaultof<_>)
         NoTabCharacters = None
         NoPartialFunctions = None
         SuggestUseAutoProperty = None
         EnsureTailCallDiagnosticsInRecursiveFunctions = None
         FavourAsKeyword = None
         InterpolatedStringWithNoSubstitution = None
```

- **Verdict:** Real gap
- **Evidence:** As #126, for `Configuration.Zero.TrailingNewLineInFile`.

## 4. #209 `src/FSharpLint.Core/Application/Configuration.fs:668:33`

- **Change:** Option, `None` → `Some(Unchecked.defaultof<_>)`
- **In:** `Zero`
- **Ran:** tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: 1 tests, 0 failed
- **Tests that reach it:** FSharpLint.Core.Tests, 1: `Camel case JSON config correctly parsed into expected config records`

```diff
         SuggestUseAutoProperty = None
         EnsureTailCallDiagnosticsInRecursiveFunctions = None
         FavourAsKeyword = None
         InterpolatedStringWithNoSubstitution = None
         FavourSingleton = None
         NoAsyncRunSynchronouslyInLibrary = None
-        FavourNestedFunctions = None
+        FavourNestedFunctions = Some(Unchecked.defaultof<_>)
         DisallowShadowing = None
         DiscourageStringInterpolationWithStringFormat = None
         FavourNamedMembers = None
         SynchronousFunctionNames = None
         AsynchronousFunctionNames = None
         SimpleAsyncComplementaryHelpers = None
```

- **Verdict:** Real gap
- **Evidence:** As #126, for `Configuration.Zero.FavourNestedFunctions`.

## 5. #271 `src/FSharpLint.Core/Application/Lint.fs:439:73`

- **Change:** Boolean, `true` → `false`
- **In:** `checker`
- **Ran:** tests/FSharpLint.FunctionalTest/FSharpLint.FunctionalTest.fsproj: 11 tests, 0 failed
- **Tests that reach it:** FSharpLint.FunctionalTest, 11: `FunctionalTestConsoleApplication`, `FunctionalTestConsoleApplicationSolution`, `Lint multi-targeted project`, `Lint project via absolute path`, `Lint project with default config tries to load fsharplint_json`, `SLN: lint solution (absolute path)`, `SLN: lint solution (relative path)`, `SLNF: lint solution (absolute path)`, and 3 more

```diff
 
                 let warningReceived (warning:Suggestion.LintWarning) =
                     lintWarnings.AddLast warning |> ignore<LinkedListNode<Suggestion.LintWarning>>
 
                     Option.iter (fun func -> func warning) optionalParams.ReceivedWarning
 
-                let checker = FSharpChecker.Create(keepAssemblyContents=true)
+                let checker = FSharpChecker.Create(keepAssemblyContents=false)
 
                 let parseFilesInProject files projectOptions = async {
                     let lintInformation =
                         { Configuration = config
                           CancellationToken = optionalParams.CancellationToken
                           ErrorReceived = warningReceived
```

- **Verdict:** Real gap
- **Evidence:** `lintProject` no longer finds `Option.Value` with `noPartialFunctions` on: the rule reads the compiler's typed tree, which isn't kept. The functional tests lint projects without that rule.

## 6. #366 `src/FSharpLint.Core/Framework/AstInfo.fs:64:17`

- **Change:** String, `"op_GreaterThan"` → `""`
- **In:** `operatorIdentifiers`
- **Ran:** tests/FSharpLint.Console.Tests/FSharpLint.Console.Tests.fsproj: fresh process: reached from once-per-process code; 6 tests, 0 failed; tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: fresh process: reached from once-per-process code; 170 tests, 0 failed; tests/FSharpLint.FunctionalTest/FSharpLint.FunctionalTest.fsproj: fresh process: reached from once-per-process code; 10 tests, 0 failed
- **Tests that reach it:** FSharpLint.Console.Tests, 6: `Lint file, expected rules are triggered.`, `Lint file, warning prefix and project recommendation are output.`, `Lint source with error suppressed, no error is given.`, `Lint source without any config, rule enabled in default config is triggered for given source.`, `Lint wildcard *.fs, warning prefix and project recommendation are output.`, `Lint wildcard *.fsx, warning prefix and project recommendation are NOT output.`
- **Tests that reach it:** FSharpLint.Core.Tests, 164: `AbstractClassNameDoesNotBeginWithI`, `AbstractMemberNameIsCamelCase`, `AbstractMemberNameIsPascalCase`, `AbstractPropertyNameIsCamelCase`, `AbstractPropertyNameIsPascalCase`, `ActivePatternContainsUnderscore`, `ActivePatternDoesNotContainUnderscore`, `ActivePatternDoesNotGenerateWarning`, and 156 more
- **Tests that reach it:** FSharpLint.FunctionalTest, 10: `FunctionalTestConsoleApplication`, `FunctionalTestConsoleApplicationSolution`, `Lint multi-targeted project`, `Lint project via absolute path`, `SLN: lint solution (absolute path)`, `SLN: lint solution (relative path)`, `SLNF: lint solution (absolute path)`, `SLNF: lint solution (relative path)`, and 2 more

```diff
                 "op_BooleanOr"
                 "op_LessThanOrEqual"
                 "op_Equality"
                 "op_Inequality"
                 "op_GreaterThanOrEqual"
                 "op_LessThan"
-                "op_GreaterThan"
+                ""
                 "op_PipeRight"
                 "op_PipeRight2"
                 "op_PipeRight3"
                 "op_PipeLeft"
                 "op_PipeLeft2"
                 "op_PipeLeft3"
```

- **Verdict:** Real gap
- **Evidence:** Defining `(>)` breaks `publicValuesNames` ("remove any underscores" from `op_GreaterThan`), as it's no longer known as an operator.

## 7. #573 `src/FSharpLint.Core/Framework/HintParserUtilities.fs:355:35`

- **Change:** Option, `None` → `Some(Unchecked.defaultof<_>)`
- **In:** `getEdgesRec`
- **Ran:** tests/FSharpLint.Console.Tests/FSharpLint.Console.Tests.fsproj: 6 tests, 0 failed; tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: 77 tests, 0 failed; tests/FSharpLint.FunctionalTest/FSharpLint.FunctionalTest.fsproj: 11 tests, 0 failed
- **Tests that reach it:** FSharpLint.Console.Tests, 6: `Lint file, expected rules are triggered.`, `Lint file, warning prefix and project recommendation are output.`, `Lint source with error suppressed, no error is given.`, `Lint source without any config, rule enabled in default config is triggered for given source.`, `Lint wildcard *.fs, warning prefix and project recommendation are output.`, `Lint wildcard *.fsx, warning prefix and project recommendation are NOT output.`
- **Tests that reach it:** FSharpLint.Core.Tests, 77: `DontMatchIdLambda`, `Equality hint must not match an expression that's assigning a field within a constructor.`, `Function application as variable in suggestion with surrounding parens keeps them.`, `Function application in suggestion with addressof operator keeps parens surrounding application.`, `Function application in suggestion with prefix operator removed, removes parens surrounding application.`, `Function application in suggestion with surrounding parens but no longer needs removes surrounding parens.`, `Function application in suggestion with surrounding parens keeps them.`, `Function application is correctly found by fuzzy matcher`, and 69 more
- **Tests that reach it:** FSharpLint.FunctionalTest, 11: `FunctionalTestConsoleApplication`, `FunctionalTestConsoleApplicationSolution`, `Lint multi-targeted project`, `Lint project via absolute path`, `SLN: lint solution (absolute path)`, `SLN: lint solution (relative path)`, `SLNF: lint solution (absolute path)`, `SLNF: lint solution (relative path)`, and 3 more

```diff
             getEdgesRec nextStack None
 
         | CollectMapResults(matchedHints, mapAcc, (hash, hints) :: restGroups, anyMatchItems) :: restStack, _ ->
             let transposed = transposeHead hints
             let contStack = CollectMapResults(matchedHints, mapAcc, restGroups, anyMatchItems) :: restStack
             let nextStack = ProcessTransposed(transposed) :: BuildNodeFromResult(hash, hints) :: contStack
-            getEdgesRec nextStack None
+            getEdgesRec nextStack Some(Unchecked.defaultof<_>)
 
         | BuildNodeFromResult(hash, items) :: CollectMapResults(matchedHints, mapAcc, restGroups, anyMatchItems) :: restStack, Some(edges) ->
             let matchedHintsForNode =
                 items
                 |> List.choose (fun (tail, hint) -> if List.isEmpty tail then Some hint else None)
             let node = { Edges = edges; MatchedHint = matchedHintsForNode }
```

- **Verdict:** Equivalent
- **Evidence:** The next step takes the stack's top, the `ProcessTransposed` just pushed, and its case ignores the second value (`ProcessTransposed(transposed) :: restStack, _`). Both values lead to the same state.

## 8. #707 `src/FSharpLint.Core/Rules/Conventions/Binding/TupleOfWildcards.fs:26:100`

- **Change:** ModuleFunction, `List.forall` → `List.exists`
- **In:** `checkTupleOfWildcards`
- **Ran:** tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: 3 tests, 0 failed
- **Tests that reach it:** FSharpLint.Core.Tests, 3: `Suggested fix for tuple of wildcards in nested pattern should be single wildcard`, `Suggested fix for tuple of wildcards should be single wildcard`, `TupleOfWildcards`

```diff
             if numberOfWildcards = 1 then
                 $"%s{constructorName} _"
             else
                 $"%s{constructorName}(%s{arguments})"
 
         match pattern with
-        | SynPat.Tuple(_isStruct, patterns, _, range) when List.length patterns > 1 && patterns |> List.forall isWildcard ->
+        | SynPat.Tuple(_isStruct, patterns, _, range) when List.length patterns > 1 && patterns |> List.exists isWildcard ->
             let errorFormat = Resources.GetString("RulesTupleOfWildcardsError")
             let refactorFrom = constructorString (List.length patterns)
             let refactorTo = constructorString 1
             let error = String.Format(errorFormat, refactorFrom, refactorTo)
             let suggestedFix = lazy(
                 Some { SuggestedFix.FromRange = identifierRange; FromText = fileContents; ToText = refactorTo })
```

- **Verdict:** Real gap
- **Evidence:** `A(_, n)` is reported as a tuple of wildcards. The tests that get here only have tuples of wildcards.

## 9. #728 `src/FSharpLint.Core/Rules/Conventions/Binding/UselessBinding.fs:55:50`

- **Change:** String, `"let"` → `""`
- **In:** `maybeSuggestedFix`
- **Ran:** tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: 6 tests, 0 failed; tests/FSharpLint.FunctionalTest/FSharpLint.FunctionalTest.fsproj: 10 tests, 0 failed
- **Tests that reach it:** FSharpLint.Core.Tests, 6: `NotUselessBindingAsShadowingImmutableWithMutable`, `NotUselessBindingAsShadowingMutableWithImmutable`, `UselessBinding`, `UselessBindingSuggestedFix`, `UselessBindingWithParens`, `UselessBindingWithParensSuggestedFix`
- **Tests that reach it:** FSharpLint.FunctionalTest, 10: `FunctionalTestConsoleApplication`, `FunctionalTestConsoleApplicationSolution`, `Lint multi-targeted project`, `Lint project via absolute path`, `SLN: lint solution (absolute path)`, `SLN: lint solution (relative path)`, `SLNF: lint solution (absolute path)`, `SLNF: lint solution (relative path)`, and 2 more

```diff
             |> Option.toArray
         | _ -> Array.empty
 
     let maybeSuggestedFix = 
         match args.GetParents(args.NodeIndex) with
         | AstNode.ModuleDeclaration(SynModuleDecl.Let(_, _, range, _)) :: _ ->
-            Some({ FromRange = range; FromText = "let"; ToText = String.Empty })
+            Some({ FromRange = range; FromText = ""; ToText = String.Empty })
         | AstNode.Expression(ExpressionUtilities.LetOrUse({Range = range}, false, false)) :: _ -> 
             Some({ FromRange = range; FromText = "use"; ToText = String.Empty })
         | _ -> None
     match args.AstNode with
     | AstNode.Binding(SynBinding(_, _, _, isMutable, _, _, _, pattern, _, expr, range, _, _))
             when maybeSuggestedFix.IsSome && not isMutable ->
```

- **Verdict:** Real gap
- **Evidence:** The suggested fix's `FromText` is empty instead of `let`. The test of the fix only applies it, which takes its range and `ToText`.

## 10. #729 `src/FSharpLint.Core/Rules/Conventions/Binding/UselessBinding.fs:57:13`

- **Change:** Option, `Some({ FromRange = range; FromText = "use"; ToText = String.Empty })` → `None`
- **In:** `maybeSuggestedFix`
- **Ran:** tests/FSharpLint.FunctionalTest/FSharpLint.FunctionalTest.fsproj: 10 tests, 0 failed
- **Tests that reach it:** FSharpLint.FunctionalTest, 10: `FunctionalTestConsoleApplication`, `FunctionalTestConsoleApplicationSolution`, `Lint multi-targeted project`, `Lint project via absolute path`, `SLN: lint solution (absolute path)`, `SLN: lint solution (relative path)`, `SLNF: lint solution (absolute path)`, `SLNF: lint solution (relative path)`, and 2 more

```diff
 
     let maybeSuggestedFix = 
         match args.GetParents(args.NodeIndex) with
         | AstNode.ModuleDeclaration(SynModuleDecl.Let(_, _, range, _)) :: _ ->
             Some({ FromRange = range; FromText = "let"; ToText = String.Empty })
         | AstNode.Expression(ExpressionUtilities.LetOrUse({Range = range}, false, false)) :: _ -> 
-            Some({ FromRange = range; FromText = "use"; ToText = String.Empty })
+            None
         | _ -> None
     match args.AstNode with
     | AstNode.Binding(SynBinding(_, _, _, isMutable, _, _, _, pattern, _, expr, range, _, _))
             when maybeSuggestedFix.IsSome && not isMutable ->
                 checkForUselessBinding args.CheckInfo pattern expr range maybeSuggestedFix
     | _ ->
```

- **Verdict:** Real gap
- **Evidence:** A useless binding in a function, `let a = a`, is no longer reported. The Core tests only have them in modules.

## 11. #1040 `src/FSharpLint.Core/Rules/Conventions/Naming/InternalValuesNames.fs:15:40`

- **Change:** Boolean, `false` → `true`
- **In:** `checkNotUnionCase`
- **Ran:** tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: 1 tests, 0 failed
- **Tests that reach it:** FSharpLint.Core.Tests, 1: `InternalVariableIsPascalCase`

```diff
 let rule config =
     let getIdentifiers (args:AstNodeRuleParams) =
         let getValueOrFunctionIdents typeChecker accessControlLevel pattern =
             let checkNotUnionCase ident = fun () ->
                 typeChecker
                 |> Option.map (fun checker -> isNotUnionCase checker ident)
-                |> Option.defaultValue false
+                |> Option.defaultValue true
 
             match pattern with
             | SynPat.LongIdent(longIdent, _, _, _, _, _) ->
                 // If a pattern identifier is made up of more than one part then it's not binding a new value.
                 let singleIdentifier = List.length longIdent.LongIdent = 1
 
```

- **Verdict:** Real gap
- **Evidence:** Linting parsed source without type information (`lintParsedSource`, `TypeCheckResults = None`) reports `Main` by `internalValuesNames`. The tests always have type information.

## 12. #1153 `src/FSharpLint.Core/Rules/Conventions/Naming/SynchronousFunctionNames.fs:61:20`

- **Change:** String, `"SynchronousFunctionNames"` → `""`
- **In:** `rule`
- **Ran:** tests/FSharpLint.Console.Tests/FSharpLint.Console.Tests.fsproj: fresh process: reached from once-per-process code; 8 tests, 0 failed; tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: fresh process: reached from once-per-process code; 21 tests, 0 failed; tests/FSharpLint.FunctionalTest/FSharpLint.FunctionalTest.fsproj: fresh process: reached from once-per-process code; 11 tests, 0 failed
- **Tests that reach it:** FSharpLint.Console.Tests, 8: `Lint file, expected rules are triggered.`, `Lint file, warning prefix and project recommendation are output.`, `Lint source with error suppressed, no error is given.`, `Lint source with valid config to disable rule, disabled rule is not triggered for given source.`, `Lint source without any config, rule enabled in default config is triggered for given source.`, `Lint wildcard *.fs, warning prefix and project recommendation are output.`, `Lint wildcard *.fsx, warning prefix and project recommendation are NOT output.`, `Regression test: typePrefixing rule with old config format should still work`
- **Tests that reach it:** FSharpLint.Core.Tests, 21: `Async functions with Async prefix should give no violations`, `Async functions without explicit type with Async prefix should give no violations`, `Async methods with Async prefix should give no violations`, `Functions that return Task with Async suffix should give no violations`, `Functions without explicit type that return Task with Async suffix should give no violations`, `Internal non-asynchronous function named *Async should give violations offering removing Async suffix`, `Internal non-asynchronous method named *Async should give violations offering removing Async suffix`, `Methods that return Task with Async suffix should give no violations`, and 13 more
- **Tests that reach it:** FSharpLint.FunctionalTest, 11: `FunctionalTestConsoleApplication`, `FunctionalTestConsoleApplicationSolution`, `Lint multi-targeted project`, `Lint project via absolute path`, `SLN: lint solution (absolute path)`, `SLN: lint solution (relative path)`, `SLNF: lint solution (absolute path)`, `SLNF: lint solution (relative path)`, and 3 more

```diff
             Array.empty
     | _ -> Array.empty
 
 let rule =
     AstNodeRule
         {
-            Name = "SynchronousFunctionNames"
+            Name = ""
             Identifier = Identifiers.SynchronousFunctionNames
             RuleConfig =
                 {
                     AstNodeRuleConfig.Runner = runner
                     Cleanup = ignore
                 }
```

- **Verdict:** Real gap
- **Evidence:** A warning's `RuleName` is empty, which would also stop comments from suppressing the rule by name.

## 13. #1285 `src/FSharpLint.Core/Rules/Conventions/NoPartialFunctions.fs:38:37`

- **Change:** String, `"Array.tryFind"` → `""`
- **In:** `partialFunctionIdentifiers`
- **Ran:** tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: fresh process: reached from once-per-process code; 19 tests, 0 failed
- **Tests that reach it:** FSharpLint.Core.Tests, 19: `Error for List.Head`, `Error for List.Item`, `Error for Map.Item`, `Error for Option.Value (List.tryHead test case)`, `Error for Option.Value (complex test case)`, `Error for Option.Value (simple test case)`, `Error for Seq.cast`, `Error for partial function which should be replaced with another function`, and 11 more

```diff
             ("Map.findKey", Function "Map.tryFindKey")
 
             // Array
             ("Array.exactlyOne", Function "Array.tryExactlyOne")
             ("Array.get", Function "Array.tryItem")
             ("Array.item", Function "Array.tryItem")
-            ("Array.find", Function "Array.tryFind")
+            ("Array.find", Function "")
             ("Array.findIndex", Function "Array.tryFindIndex")
             ("Array.findBack", Function "Array.tryFindBack")
             ("Array.head", Function "Array.tryHead")
             ("Array.last", Function "Array.tryLast")
             ("Array.tail", Function "FSharpx.Collections.Seq.tryHeadTail")
             ("Array.reduce", Function "Array.fold")
```

- **Verdict:** Real gap
- **Evidence:** The message and the fix for `Array.find` suggest nothing instead of `Array.tryFind`.

## 14. #1318 `src/FSharpLint.Core/Rules/Conventions/NoPartialFunctions.fs:57:14`

- **Change:** String, `"Seq.reduce"` → `""`
- **In:** `partialFunctionIdentifiers`
- **Ran:** tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: fresh process: reached from once-per-process code; 19 tests, 0 failed
- **Tests that reach it:** FSharpLint.Core.Tests, 19: `Error for List.Head`, `Error for List.Item`, `Error for Map.Item`, `Error for Option.Value (List.tryHead test case)`, `Error for Option.Value (complex test case)`, `Error for Option.Value (simple test case)`, `Error for Seq.cast`, `Error for partial function which should be replaced with another function`, and 11 more

```diff
             ("Seq.find", Function "Seq.tryFind")
             ("Seq.findIndex", Function "Seq.tryFindIndex")
             ("Seq.findBack", Function "Seq.tryFindBack")
             ("Seq.head", Function "Seq.tryHead")
             ("Seq.last", Function "Seq.tryLast")
             ("Seq.tail", Function "FSharpx.Collections.Seq.tryHeadTail")
-            ("Seq.reduce", Function "Seq.fold")
+            ("", Function "Seq.fold")
             ("Seq.reduceBack", Function "Seq.foldBack")
             ("Seq.pick", Function "Seq.tryPick")
             ("Seq.cast", Function "Seq.choose tryUnbox")
 
             // List
             ("List.exactlyOne", Function "List.tryExactlyOne")
```

- **Verdict:** Real gap
- **Evidence:** `Seq.reduce` is no longer reported.

## 15. #1379 `src/FSharpLint.Core/Rules/Conventions/NoPartialFunctions.fs:253:44`

- **Change:** Option, `None` → `Some(Unchecked.defaultof<_>)`
- **In:** `choose`
- **Ran:** tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: 2 tests, 0 failed
- **Tests that reach it:** FSharpLint.Core.Tests, 2: `Error for Option.Value (List.tryHead test case)`, `Regression test for object expressions`

```diff
                             Range = originalRange
                             Message =
                                 String.Format(
                                     Resources.GetString "RulesConventionsNoPartialFunctionsPatternMatchError",
                                     fullyQualifiedInstanceMember
                                 )
-                            SuggestedFix = None
+                            SuggestedFix = Some(Unchecked.defaultof<_>)
                             TypeChecks = (fun () -> true) |> List.singleton
                         }
                 | Function replacementFunctionName ->
                     Some
                         {
                             Range = originalRange
```

- **Verdict:** Real gap
- **Evidence:** The warning for `Option.Value` has a null fix instead of none, which fails the caller that applies it.

## 16. #1541 `src/FSharpLint.Core/Rules/Conventions/SourceLength/SourceLengthHelper.fs:82:16`

- **Change:** ModuleFunction, `Seq.distinct` → `id`
- **In:** `skippedLinesCount`
- **Ran:** tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: 26 tests, 0 failed
- **Tests that reach it:** FSharpLint.Core.Tests, 26: `ClassNotTooManyLines`, `ClassTooManyLines`, `ConstructorNotTooManyLines`, `ConstructorTooManyLines`, `FunctionNotTooManyLines`, `FunctionTooManyLines`, `FunctionTooManyLinesWithComment`, `FunctionTooManyLinesWithMultiLineComment`, and 18 more

```diff
             |> Seq.filter String.IsNullOrWhiteSpace
             |> Seq.length
 
         let skippedLinesCount =
             skipRanges
             |> Seq.collect (fun skipRange -> seq { skipRange.StartLine .. skipRange.EndLine })
-            |> Seq.distinct
+            |> id
             |> Seq.length
 
         let skipResult = sourceCodeLines.Length - commentLinesCount - blankLinesCount - skippedLinesCount
         if skipResult > config.MaxLines then
             Array.singleton
                 {
```

- **Verdict:** Real gap
- **Evidence:** A function in a function in a function has its lines subtracted twice, so the outer one's length is too low and it isn't reported.

## 17. #1738 `src/FSharpLint.Core/Rules/Formatting/Typography/Indentation.fs:173:34`

- **Change:** Arithmetic, `-` → `+`
- **In:** `checkIndentation`
- **Ran:** tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: 2 tests, 0 failed
- **Tests that reach it:** FSharpLint.Core.Tests, 2: `No error for exceptional multiline pipeline indentation`, `No error for exceptional object expression indentation`

```diff
                         SuggestedFix = None
                         TypeChecks = List.Empty
                     }
             else
                 None
         | (false, indentationOffset) ->
-            if (numLeadingSpaces - indentationOffset) % expectedSpaces <> 0 then
+            if (numLeadingSpaces + indentationOffset) % expectedSpaces <> 0 then
                 let errorFormatString = Resources.GetString("RulesTypographyOverridenIndentationError")
 
                 Some
                     {
                         Range = range
                         Message = String.Format(errorFormatString, expectedSpaces)
```

- **Verdict:** Real gap
- **Evidence:** A pipeline that starts at column 3 and is indented correctly gets two warnings. The tests' start at even columns, where adding and subtracting the column leave the same remainder.

## 18. #1756 `src/FSharpLint.Core/Rules/Formatting/Typography/MaxCharactersOnLine.fs:31:20`

- **Change:** String, `"MaxCharactersOnLine"` → `""`
- **In:** `rule`
- **Ran:** tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: 1 tests, 0 failed
- **Tests that reach it:** FSharpLint.Core.Tests, 1: `TooManyCharactersOnLine`

```diff
     else
         Array.empty
 
 let rule config =
     LineRule
         {
-            Name = "MaxCharactersOnLine"
+            Name = ""
             Identifier = Identifiers.MaxCharactersOnLine
             RuleConfig =
                 {
                     LineRuleConfig.Runner = checkMaxCharactersOnLine config
                 }
         }
```

- **Verdict:** Real gap
- **Evidence:** A warning's `RuleName` is empty instead of `MaxCharactersOnLine`.

## 19. #2065 `src/FSharpLint.Core/Rules/NamingHelper.fs:371:46`

- **Change:** Boolean, `true` → `false`
- **In:** `isImplicitModule`
- **Ran:** tests/FSharpLint.Console.Tests/FSharpLint.Console.Tests.fsproj: 3 tests, 0 failed; tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: 2 tests, 0 failed
- **Tests that reach it:** FSharpLint.Console.Tests, 3: `Lint file, expected rules are triggered.`, `Lint source with error suppressed, no error is given.`, `Lint source without any config, rule enabled in default config is triggered for given source.`
- **Tests that reach it:** FSharpLint.Core.Tests, 2: `Linter must not complain about naming of fsx file`, `Linter must not complain about naming of fsx file with long name`

```diff
     let zeroLengthRange (range:Range) =
         (range.EndColumn - range.StartColumn) = 0 && range.StartLine = range.EndLine
 
     // Check the identifiers in the module name have no length.
     // Not ideal but there's no attribute in the AST indicating the module is implicit from the file name.
     match moduleKind with
-    | SynModuleOrNamespaceKind.AnonModule -> true
+    | SynModuleOrNamespaceKind.AnonModule -> false
     | _ when isModule moduleKind -> 
         // Fallback check for older compiler versions
         longIdent |> List.forall (fun ident -> zeroLengthRange ident.idRange)
     | _ -> false
 
 type GetIdents<'Item> = AccessControlLevel -> SynPat -> 'Item []
```

- **Verdict:** Real gap
- **Evidence:** `moduleNames` reports the module that a script's file name implies (`3i-3.fsx`). The tests that lint such a script only run `namespaceNames`, which leaves modules out anyway.

## 20. #2164 `src/FSharpLint.Core/Rules/Smells/RaiseWithTooManyArguments/NullArgWithSingleArgument.fs:5:85`

- **Change:** String, `"RulesNullArgWithSingleArgument"` → `""`
- **In:** `runner`
- **Ran:** tests/FSharpLint.Console.Tests/FSharpLint.Console.Tests.fsproj: fresh process: reached from once-per-process code; 8 tests, 0 failed; tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: fresh process: reached from once-per-process code; 2 tests, 0 failed; tests/FSharpLint.FunctionalTest/FSharpLint.FunctionalTest.fsproj: fresh process: reached from once-per-process code; 11 tests, 0 failed
- **Tests that reach it:** FSharpLint.Console.Tests, 8: `Lint file, expected rules are triggered.`, `Lint file, warning prefix and project recommendation are output.`, `Lint source with error suppressed, no error is given.`, `Lint source with valid config to disable rule, disabled rule is not triggered for given source.`, `Lint source without any config, rule enabled in default config is triggered for given source.`, `Lint wildcard *.fs, warning prefix and project recommendation are output.`, `Lint wildcard *.fsx, warning prefix and project recommendation are NOT output.`, `Regression test: typePrefixing rule with old config format should still work`
- **Tests that reach it:** FSharpLint.Core.Tests, 2: `NullArgWithCorrectNumberOfArguments`, `NullArgWithExtraArgument`
- **Tests that reach it:** FSharpLint.FunctionalTest, 11: `FunctionalTestConsoleApplication`, `FunctionalTestConsoleApplicationSolution`, `Lint multi-targeted project`, `Lint project via absolute path`, `SLN: lint solution (absolute path)`, `SLN: lint solution (relative path)`, `SLNF: lint solution (absolute path)`, `SLNF: lint solution (relative path)`, and 3 more

```diff
 module FSharpLint.Rules.NullArgWithSingleArgument
 
 open FSharpLint.Framework.Rules
 
-let runner = Helper.RaiseWithTooManyArguments.checkRaiseWithTooManyArgs "nullArg" 1 "RulesNullArgWithSingleArgument"
+let runner = Helper.RaiseWithTooManyArguments.checkRaiseWithTooManyArgs "nullArg" 1 ""
 
 let rule =
     AstNodeRule
         {
             Name = "NullArgWithSingleArgument"
             Identifier = Identifiers.NullArgWithSingleArgument
```

- **Verdict:** Real gap
- **Evidence:** The warning's message is empty.
