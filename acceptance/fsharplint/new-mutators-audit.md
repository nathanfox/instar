# New mutators' survivor audit: FSharpLint

- **Run:** `.vm-runs/reference-20261220-172634/results/fsharplint-estimate-first/runs/20261221-004233/mutation-report.json` (M6 reference session, 2026-12-20; not in git)
- **Sample:** 10 of the new mutators' 249 survivors (`--only new-mutants.tsv`), drawn by `acceptance/sample-survivors.fsx` with seed 1
- **Ids:** 1203 1768 1776 2126 2540 2553 2586 2594 2605 2733
- **Result:** 8 real gaps, 2 equivalent, no tool errors
- **By mutator:** Numeric 6 sampled, none equivalent; List 3 sampled, 1 equivalent; Empty 1 sampled, 1 equivalent
- **Probe:** `probe-new-mutators.fsx` (FSharpLint.Core.Tests), run 2026-12-21 on a laptop rebuild of the run's instrumented build: the same commit, SDK and Instar (0.1.0-alpha.146, 0996975), with all 2,895 mutants at the same ids as in the run's report
- **Once-per-process literals** (M6 D2): 5 of the 6 Numeric survivors are rule numbers in `Rules/Identifiers.fs`, run once per process. Each is a real gap: the rule's identifier is public, and every warning carries it, so a test of one warning's identifier kills it.

Each survivor gets one verdict:

- **Real gap:** a test could kill it. Shown by a probe through the public API: the same calls, with and without the
  mutant, give different results (`acceptance/run-probe.sh`, on the run's own instrumented build).
- **Equivalent:** no test can. Argued from the code, naming what makes it so; a probe that shows no difference
  isn't an argument.
- **Tool error:** the tests do kill it, or the mutant isn't the change reported. Each is a bug to fix before the
  run can be a reference.

## 1. #1203 `src/FSharpLint.Core/Rules/Conventions/FavourNonMutablePropertyInitialization.fs:43:16`

- **Change:** Empty, `instanceMethodCalls` → `[]`
- **In:** `extraInstanceMethod`
- **Ran:** tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: 3 tests, 0 failed
- **Tests that reach it:** FSharpLint.Core.Tests, 3: `FavourNonMutablePropertyInitialization should not produce error on local variables`, `FavourNonMutablePropertyInitializationShouldProduceError5`, `FavourNonMutablePropertyInitializationShouldProduceError6`

```diff
             | SynExpr.LongIdent(_, SynLongIdent(identifiers, _, _), _, _) ->
                 match List.tryLast identifiers with
                 | Some _ ->
                     identifiers.[0].idText::instanceMethodCalls
                 | _ -> instanceMethodCalls
             | _ -> instanceMethodCalls
-        | _ -> instanceMethodCalls
+        | _ -> []
 
     Array.append
         (match body with
         | SynExpr.LongIdentSet(SynLongIdent(identifiers, _, _), _, _) ->
             match identifiers with
             | [instanceIdent; propertyIdent] when Set.contains instanceIdent.idText instanceNames ->
```

- **Verdict:** Equivalent
- **Evidence:** `extraInstanceMethod`'s only caller passes `List.empty` as `instanceMethodCalls` (`FavourNonMutablePropertyInitialization.fs:56`), so its last case returns an empty list with or without the mutant.

## 2. #1768 `src/FSharpLint.Core/Rules/Conventions/NoPartialFunctions.fs:156:39`

- **Change:** List, `decisionExpr :: decisionTargetExprs @ rest` → `decisionExpr :: decisionTargetExprs`
- **In:** `tryFindTypedExpression`
- **Ran:** tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: 1 tests, 0 failed
- **Tests that reach it:** FSharpLint.Core.Tests, 1: `Regression found when parsing Console/Program_fs`

```diff
         tryFindTypedExpression range (bodyExpr :: catchExpr :: rest)
     | FSharpExprPatterns.TupleGet(_tupleType, _tupleElemIndex, tupleExpr) :: rest -> 
         tryFindTypedExpression range (tupleExpr :: rest)
     | FSharpExprPatterns.DecisionTree(decisionExpr, decisionTargets) :: rest -> 
         let decisionTargetExprs =
             decisionTargets |> List.map (fun (_, expr) -> expr)
-        tryFindTypedExpression range (decisionExpr :: decisionTargetExprs @ rest)
+        tryFindTypedExpression range (decisionExpr :: decisionTargetExprs)
     | FSharpExprPatterns.DecisionTreeSuccess (_decisionTargetIdx, decisionTargetExprs) :: rest -> 
         tryFindTypedExpression range (decisionTargetExprs @ rest)
     | FSharpExprPatterns.TypeLambda(_genericParam, bodyExpr) :: rest -> 
         tryFindTypedExpression range (bodyExpr :: rest)
     | FSharpExprPatterns.TypeTest(_ty, inpExpr) :: rest -> 
         tryFindTypedExpression range (inpExpr :: rest)
```

- **Verdict:** Real gap
- **Evidence:** `noPartialFunctions` warns of `(o).Value` in `g` (line 9) of the union-pattern source; with the mutant it doesn't, as the walk through the file's typed declarations stops at the decision tree of `h`, declared after `g` and walked first, and never reaches `g`.

## 3. #1776 `src/FSharpLint.Core/Rules/Conventions/NoPartialFunctions.fs:166:39`

- **Change:** List, `unionExpr :: rest` → `rest`
- **In:** `tryFindTypedExpression`
- **Ran:** tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: 1 tests, 0 failed
- **Tests that reach it:** FSharpLint.Core.Tests, 1: `Regression found when parsing Console/Program_fs`

```diff
         tryFindTypedExpression range (bodyExpr :: rest)
     | FSharpExprPatterns.TypeTest(_ty, inpExpr) :: rest -> 
         tryFindTypedExpression range (inpExpr :: rest)
     | FSharpExprPatterns.UnionCaseSet(unionExpr, _unionType, _unionCase, _unionCaseField, valueExpr) :: rest -> 
         tryFindTypedExpression range (unionExpr :: valueExpr :: rest)
     | FSharpExprPatterns.UnionCaseGet(unionExpr, _unionType, _unionCase, _unionCaseField) :: rest -> 
-        tryFindTypedExpression range (unionExpr :: rest)
+        tryFindTypedExpression range (rest)
     | FSharpExprPatterns.UnionCaseTest(unionExpr, _unionType, _unionCase) :: rest -> 
         tryFindTypedExpression range (unionExpr :: rest)
     | FSharpExprPatterns.UnionCaseTag(unionExpr, _unionType) :: rest -> 
         tryFindTypedExpression range (unionExpr :: rest)
     | FSharpExprPatterns.ObjectExpr(_objType, baseCallExpr, overrides, interfaceImplementations) :: rest -> 
         let interfaceImlps = 
```

- **Verdict:** Equivalent
- **Evidence:** The union a `UnionCaseGet` takes apart is always a value made by the pattern compiler, a get over one, or a value's address: a typed-tree dump of nine kinds of union pattern (parameters, nested and struct cases, `let` patterns, `function`, list patterns) through FSharpLint's own FCS shows no other. Those nodes have only the ranges of patterns and of match targets, and the walk looks for the range of a `.Member` call's receiver, which is always a proper part of its target, so leaving them out can't change what it finds. The probe's three union patterns reach the mutant with no difference.

## 4. #2126 `src/FSharpLint.Core/Rules/Formatting/Spacing/ClassMemberSpacing.fs:47:39`

- **Change:** List, `Option.toList implicitCtor @ members` → `members`
- **In:** `runner`
- **Ran:** tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: 4 tests, 0 failed
- **Tests that reach it:** FSharpLint.Core.Tests, 4: `Error for no space between class members`, `Error for too much spacing between class members`, `No error for correct spacing between class members`, `No error for correct spacing between class members with comment`

```diff
     |> Array.pairwise
     |> Array.choose (fun (memberOne, memberTwo) -> choose memberOne memberTwo)
 
 let runner args =
     match args.AstNode with
     | AstNode.TypeDefinition (SynTypeDefn.SynTypeDefn (_, _repr, members, implicitCtor, _defnRange, _)) ->
-        checkClassMemberSpacing args (Option.toList implicitCtor @ members)
+        checkClassMemberSpacing args (members)
     | AstNode.TypeRepresentation (SynTypeDefnRepr.ObjectModel (_, members, _)) ->
         checkClassMemberSpacing args members
     | _ -> Array.empty
 
 let rule =
     AstNodeRule
```

- **Verdict:** Real gap
- **Evidence:** `classMemberSpacing` warns that the primary constructor and the first member after `with` aren't separated by one blank line (`type A() = class end with member ...`), where FCS puts those members in the type definition beside the constructor; with the mutant it doesn't.

## 5. #2540 `src/FSharpLint.Core/Rules/Identifiers.fs:34:40`

- **Change:** Numeric, `27` → `28`
- **In:** `MaxLinesInConstructor`
- **Ran:** tests/FSharpLint.Console.Tests/FSharpLint.Console.Tests.fsproj: fresh process: reached from once-per-process code; 8 tests, 0 failed; tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: fresh process: reached from once-per-process code; 876 tests, 0 failed; tests/FSharpLint.FunctionalTest/FSharpLint.FunctionalTest.fsproj: fresh process: reached from once-per-process code; 11 tests, 0 failed
- **Tests that reach it:** FSharpLint.Console.Tests, 8: `Lint file, expected rules are triggered.`, `Lint file, warning prefix and project recommendation are output.`, `Lint source with error suppressed, no error is given.`, `Lint source with valid config to disable rule, disabled rule is not triggered for given source.`, `Lint source without any config, rule enabled in default config is triggered for given source.`, `Lint wildcard *.fs, warning prefix and project recommendation are output.`, `Lint wildcard *.fsx, warning prefix and project recommendation are NOT output.`, `Regression test: typePrefixing rule with old config format should still work`
- **Tests that reach it:** FSharpLint.Core.Tests, 861: `AbstractClassNameDoesNotBeginWithI`, `AbstractMemberNameIsCamelCase`, `AbstractMemberNameIsPascalCase`, `AbstractPropertyNameIsCamelCase`, `AbstractPropertyNameIsPascalCase`, `ActivePatternContainsUnderscore`, `ActivePatternDoesNotContainUnderscore`, `ActivePatternDoesNotGenerateWarning`, and 853 more
- **Tests that reach it:** FSharpLint.FunctionalTest, 11: `FunctionalTestConsoleApplication`, `FunctionalTestConsoleApplicationSolution`, `Lint multi-targeted project`, `Lint project via absolute path`, `SLN: lint solution (absolute path)`, `SLN: lint solution (relative path)`, `SLNF: lint solution (absolute path)`, `SLNF: lint solution (relative path)`, and 3 more

```diff
 let FailwithfWithArgumentsMatchingFormattingString = identifier 21
 let MaxLinesInLambdaFunction = identifier 22
 let MaxLinesInMatchLambdaFunction = identifier 23
 let MaxLinesInValue = identifier 24
 let MaxLinesInFunction = identifier 25
 let MaxLinesInMember = identifier 26
-let MaxLinesInConstructor = identifier 27
+let MaxLinesInConstructor = identifier 28
 let MaxLinesInProperty = identifier 28
 let MaxLinesInModule = identifier 29
 let MaxLinesInRecord = identifier 30
 let MaxLinesInEnum = identifier 31
 let MaxLinesInUnion = identifier 32
 let MaxLinesInClass = identifier 33
```

- **Verdict:** Real gap
- **Evidence:** `Identifiers.MaxLinesInConstructor` is `FL0027`; with the mutant, `FL0028`, `MaxLinesInProperty`'s.

## 6. #2553 `src/FSharpLint.Core/Rules/Identifiers.fs:47:33`

- **Change:** Numeric, `40` → `41`
- **In:** `EnumCasesNames`
- **Ran:** tests/FSharpLint.Console.Tests/FSharpLint.Console.Tests.fsproj: fresh process: reached from once-per-process code; 8 tests, 0 failed; tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: fresh process: reached from once-per-process code; 876 tests, 0 failed; tests/FSharpLint.FunctionalTest/FSharpLint.FunctionalTest.fsproj: fresh process: reached from once-per-process code; 11 tests, 0 failed
- **Tests that reach it:** FSharpLint.Console.Tests, 8: `Lint file, expected rules are triggered.`, `Lint file, warning prefix and project recommendation are output.`, `Lint source with error suppressed, no error is given.`, `Lint source with valid config to disable rule, disabled rule is not triggered for given source.`, `Lint source without any config, rule enabled in default config is triggered for given source.`, `Lint wildcard *.fs, warning prefix and project recommendation are output.`, `Lint wildcard *.fsx, warning prefix and project recommendation are NOT output.`, `Regression test: typePrefixing rule with old config format should still work`
- **Tests that reach it:** FSharpLint.Core.Tests, 861: `AbstractClassNameDoesNotBeginWithI`, `AbstractMemberNameIsCamelCase`, `AbstractMemberNameIsPascalCase`, `AbstractPropertyNameIsCamelCase`, `AbstractPropertyNameIsPascalCase`, `ActivePatternContainsUnderscore`, `ActivePatternDoesNotContainUnderscore`, `ActivePatternDoesNotGenerateWarning`, and 853 more
- **Tests that reach it:** FSharpLint.FunctionalTest, 11: `FunctionalTestConsoleApplication`, `FunctionalTestConsoleApplicationSolution`, `Lint multi-targeted project`, `Lint project via absolute path`, `SLN: lint solution (absolute path)`, `SLN: lint solution (relative path)`, `SLNF: lint solution (absolute path)`, `SLNF: lint solution (relative path)`, and 3 more

```diff
 let ReimplementsFunction = identifier 34
 let CanBeReplacedWithComposition = identifier 35
 let InterfaceNames = identifier 36
 let ExceptionNames = identifier 37
 let TypeNames = identifier 38
 let RecordFieldNames = identifier 39
-let EnumCasesNames = identifier 40
+let EnumCasesNames = identifier 41
 let UnionCasesNames = identifier 41
 let ModuleNames = identifier 42
 let LiteralNames = identifier 43
 let NamespaceNames = identifier 44
 let MemberNames = identifier 45
 let ParameterNames = identifier 46
```

- **Verdict:** Real gap
- **Evidence:** `enumCasesNames`'s warning of a lower-case case has the identifier `FL0040`; with the mutant, `FL0041`, `UnionCasesNames`'s.

## 7. #2586 `src/FSharpLint.Core/Rules/Identifiers.fs:81:39`

- **Change:** Numeric, `74` → `75`
- **In:** `FavourConsistentThis`
- **Ran:** tests/FSharpLint.Console.Tests/FSharpLint.Console.Tests.fsproj: fresh process: reached from once-per-process code; 8 tests, 0 failed; tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: fresh process: reached from once-per-process code; 876 tests, 0 failed; tests/FSharpLint.FunctionalTest/FSharpLint.FunctionalTest.fsproj: fresh process: reached from once-per-process code; 11 tests, 0 failed
- **Tests that reach it:** FSharpLint.Console.Tests, 8: `Lint file, expected rules are triggered.`, `Lint file, warning prefix and project recommendation are output.`, `Lint source with error suppressed, no error is given.`, `Lint source with valid config to disable rule, disabled rule is not triggered for given source.`, `Lint source without any config, rule enabled in default config is triggered for given source.`, `Lint wildcard *.fs, warning prefix and project recommendation are output.`, `Lint wildcard *.fsx, warning prefix and project recommendation are NOT output.`, `Regression test: typePrefixing rule with old config format should still work`
- **Tests that reach it:** FSharpLint.Core.Tests, 861: `AbstractClassNameDoesNotBeginWithI`, `AbstractMemberNameIsCamelCase`, `AbstractMemberNameIsPascalCase`, `AbstractPropertyNameIsCamelCase`, `AbstractPropertyNameIsPascalCase`, `ActivePatternContainsUnderscore`, `ActivePatternDoesNotContainUnderscore`, `ActivePatternDoesNotGenerateWarning`, and 853 more
- **Tests that reach it:** FSharpLint.FunctionalTest, 11: `FunctionalTestConsoleApplication`, `FunctionalTestConsoleApplicationSolution`, `Lint multi-targeted project`, `Lint project via absolute path`, `SLN: lint solution (absolute path)`, `SLN: lint solution (relative path)`, `SLNF: lint solution (absolute path)`, `SLNF: lint solution (relative path)`, and 3 more

```diff
 let InternalValuesNames = identifier 68
 let GenericTypesNames = identifier 69
 let FavourTypedIgnore = identifier 70
 let CyclomaticComplexity = identifier 71
 let FailwithBadUsage = identifier 72
 let FavourReRaise = identifier 73
-let FavourConsistentThis = identifier 74
+let FavourConsistentThis = identifier 75
 let AvoidTooShortNames = identifier 75
 let FavourStaticEmptyFields = identifier 76
 let AvoidSinglePipeOperator = identifier 77
 let AsyncExceptionWithoutReturn = identifier 78
 let SuggestUseAutoProperty = identifier 79
 let UnnestedFunctionNames = identifier 80
```

- **Verdict:** Real gap
- **Evidence:** `Identifiers.FavourConsistentThis` is `FL0074`; with the mutant, `FL0075`, `AvoidTooShortNames`'s.

## 8. #2594 `src/FSharpLint.Core/Rules/Identifiers.fs:89:49`

- **Change:** Numeric, `82` → `83`
- **In:** `UsedUnderscorePrefixedElements`
- **Ran:** tests/FSharpLint.Console.Tests/FSharpLint.Console.Tests.fsproj: fresh process: reached from once-per-process code; 8 tests, 0 failed; tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: fresh process: reached from once-per-process code; 876 tests, 0 failed; tests/FSharpLint.FunctionalTest/FSharpLint.FunctionalTest.fsproj: fresh process: reached from once-per-process code; 11 tests, 0 failed
- **Tests that reach it:** FSharpLint.Console.Tests, 8: `Lint file, expected rules are triggered.`, `Lint file, warning prefix and project recommendation are output.`, `Lint source with error suppressed, no error is given.`, `Lint source with valid config to disable rule, disabled rule is not triggered for given source.`, `Lint source without any config, rule enabled in default config is triggered for given source.`, `Lint wildcard *.fs, warning prefix and project recommendation are output.`, `Lint wildcard *.fsx, warning prefix and project recommendation are NOT output.`, `Regression test: typePrefixing rule with old config format should still work`
- **Tests that reach it:** FSharpLint.Core.Tests, 861: `AbstractClassNameDoesNotBeginWithI`, `AbstractMemberNameIsCamelCase`, `AbstractMemberNameIsPascalCase`, `AbstractPropertyNameIsCamelCase`, `AbstractPropertyNameIsPascalCase`, `ActivePatternContainsUnderscore`, `ActivePatternDoesNotContainUnderscore`, `ActivePatternDoesNotGenerateWarning`, and 853 more
- **Tests that reach it:** FSharpLint.FunctionalTest, 11: `FunctionalTestConsoleApplication`, `FunctionalTestConsoleApplicationSolution`, `Lint multi-targeted project`, `Lint project via absolute path`, `SLN: lint solution (absolute path)`, `SLN: lint solution (relative path)`, `SLNF: lint solution (absolute path)`, `SLNF: lint solution (relative path)`, and 3 more

```diff
 let FavourStaticEmptyFields = identifier 76
 let AvoidSinglePipeOperator = identifier 77
 let AsyncExceptionWithoutReturn = identifier 78
 let SuggestUseAutoProperty = identifier 79
 let UnnestedFunctionNames = identifier 80
 let NestedFunctionNames = identifier 81
-let UsedUnderscorePrefixedElements = identifier 82
+let UsedUnderscorePrefixedElements = identifier 83
 let UnneededRecKeyword = identifier 83
 let FavourNonMutablePropertyInitialization = identifier 84
 let EnsureTailCallDiagnosticsInRecursiveFunctions = identifier 85
 let FavourAsKeyword = identifier 86
 let InterpolatedStringWithNoSubstitution = identifier 87
 let IndexerAccessorStyleConsistency = identifier 88
```

- **Verdict:** Real gap
- **Evidence:** `usedUnderscorePrefixedElements`'s warning of a used `_x` has the identifier `FL0082`; with the mutant, `FL0083`, `UnneededRecKeyword`'s.

## 9. #2605 `src/FSharpLint.Core/Rules/Identifiers.fs:100:64`

- **Change:** Numeric, `93` → `94`
- **In:** `DiscourageStringInterpolationWithStringFormat`
- **Ran:** tests/FSharpLint.Console.Tests/FSharpLint.Console.Tests.fsproj: fresh process: reached from once-per-process code; 8 tests, 0 failed; tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: fresh process: reached from once-per-process code; 876 tests, 0 failed; tests/FSharpLint.FunctionalTest/FSharpLint.FunctionalTest.fsproj: fresh process: reached from once-per-process code; 11 tests, 0 failed
- **Tests that reach it:** FSharpLint.Console.Tests, 8: `Lint file, expected rules are triggered.`, `Lint file, warning prefix and project recommendation are output.`, `Lint source with error suppressed, no error is given.`, `Lint source with valid config to disable rule, disabled rule is not triggered for given source.`, `Lint source without any config, rule enabled in default config is triggered for given source.`, `Lint wildcard *.fs, warning prefix and project recommendation are output.`, `Lint wildcard *.fsx, warning prefix and project recommendation are NOT output.`, `Regression test: typePrefixing rule with old config format should still work`
- **Tests that reach it:** FSharpLint.Core.Tests, 861: `AbstractClassNameDoesNotBeginWithI`, `AbstractMemberNameIsCamelCase`, `AbstractMemberNameIsPascalCase`, `AbstractPropertyNameIsCamelCase`, `AbstractPropertyNameIsPascalCase`, `ActivePatternContainsUnderscore`, `ActivePatternDoesNotContainUnderscore`, `ActivePatternDoesNotGenerateWarning`, and 853 more
- **Tests that reach it:** FSharpLint.FunctionalTest, 11: `FunctionalTestConsoleApplication`, `FunctionalTestConsoleApplicationSolution`, `Lint multi-targeted project`, `Lint project via absolute path`, `SLN: lint solution (absolute path)`, `SLN: lint solution (relative path)`, `SLNF: lint solution (absolute path)`, `SLNF: lint solution (relative path)`, and 3 more

```diff
 let InterpolatedStringWithNoSubstitution = identifier 87
 let IndexerAccessorStyleConsistency = identifier 88
 let FavourSingleton = identifier 89
 let NoAsyncRunSynchronouslyInLibrary = identifier 90
 let FavourNestedFunctions = identifier 91
 let DisallowShadowing = identifier 92
-let DiscourageStringInterpolationWithStringFormat = identifier 93
+let DiscourageStringInterpolationWithStringFormat = identifier 94
 let FavourNamedMembers = identifier 94
 let SynchronousFunctionNames = identifier 95
 let AsynchronousFunctionNames = identifier 96
 let SimpleAsyncComplementaryHelpers = identifier 97
 let NoMutatorFunctions = identifier 98
 
```

- **Verdict:** Real gap
- **Evidence:** `Identifiers.DiscourageStringInterpolationWithStringFormat` is `FL0093`; with the mutant, `FL0094`, `FavourNamedMembers`'s.

## 10. #2733 `src/FSharpLint.Core/Rules/NamingHelper.fs:366:49`

- **Change:** Numeric, `0` → `1`
- **In:** `zeroLengthRange`
- **Ran:** tests/FSharpLint.Console.Tests/FSharpLint.Console.Tests.fsproj: 3 tests, 0 failed; tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: 2 tests, 0 failed; tests/FSharpLint.FunctionalTest/FSharpLint.FunctionalTest.fsproj: 10 tests, 0 failed
- **Tests that reach it:** FSharpLint.Console.Tests, 3: `Lint file, warning prefix and project recommendation are output.`, `Lint wildcard *.fs, warning prefix and project recommendation are output.`, `Lint wildcard *.fsx, warning prefix and project recommendation are NOT output.`
- **Tests that reach it:** FSharpLint.Core.Tests, 2: `ModuleNameIsCamelCase`, `ModuleNameIsPascalCase`
- **Tests that reach it:** FSharpLint.FunctionalTest, 10: `FunctionalTestConsoleApplication`, `FunctionalTestConsoleApplicationSolution`, `Lint multi-targeted project`, `Lint project via absolute path`, `SLN: lint solution (absolute path)`, `SLN: lint solution (relative path)`, `SLNF: lint solution (absolute path)`, `SLNF: lint solution (relative path)`, and 2 more

```diff
     | SynModuleOrNamespaceKind.DeclaredNamespace
     | SynModuleOrNamespaceKind.GlobalNamespace -> false
 
 /// Is module name implicitly created from file name?
 let isImplicitModule (SynModuleOrNamespace.SynModuleOrNamespace(longIdent, _, moduleKind, _, _, _, _, _range, _)) =
     let zeroLengthRange (range:Range) =
-        (range.EndColumn - range.StartColumn) = 0 && range.StartLine = range.EndLine
+        (range.EndColumn - range.StartColumn) = 1 && range.StartLine = range.EndLine
 
     // Check the identifiers in the module name have no length.
     // Not ideal but there's no attribute in the AST indicating the module is implicit from the file name.
     match moduleKind with
     | SynModuleOrNamespaceKind.AnonModule -> true
     | _ when isModule moduleKind -> 
```

- **Verdict:** Real gap
- **Evidence:** `moduleNames` warns of `module a` (`Consider changing a to PascalCase`); with the mutant it doesn't, as a one-letter name is taken for one made from the file name.

## Top-up for M6 D3

The draw above, 10 survivors a repository from all the new mutators together, sampled some mutators too thinly to
judge D3 by: across the four repositories, Empty 1, StringMethod 0, OperatorValue 0 and List 4. So, by the owner's choice
of 2026-12-21, each of these was topped up to 10 sampled survivors across the four (all of them where there are fewer),
drawn the same way (`sample-survivors.fsx`, seed 1) from that mutator's survivors less those already audited, and shared
between the repositories in proportion to their survivors.

- **Drawn here:** Empty 4 of 4 (ids 91 322 1085 2251); StringMethod 8 of 24 (ids 25 121 127 263 862 1410 1928 2698); OperatorValue 2 of 2 (ids 362 2271); List 5 of 36 (ids 1027 1722 1732 1733 1744)
- **Result:** 15 real gaps, 4 equivalent (all StringMethod), no tool errors
- **Probes:** `probe-new-mutators.fsx` (FSharpLint.Core.Tests), as above, and for #91 and #25, in FSharpLint.Console, `probe-console.fsx` (FSharpLint.Console.Tests), which runs the tool's `lint` command on files of its own

## 11. #91 `src/FSharpLint.Console/Program.fs:213:87`

- **Change:** Empty, `warning` → `[]`
- **In:** `warnings`
- **Ran:** tests/FSharpLint.Console.Tests/FSharpLint.Console.Tests.fsproj: 2 tests, 0 failed
- **Tests that reach it:** FSharpLint.Console.Tests, 2: `Lint wildcard *.fs, warning prefix and project recommendation are output.`, `Lint wildcard *.fsx, warning prefix and project recommendation are NOT output.`

```diff
                                 
                         let failures = 
                             results 
                             |> List.choose (function | LintResult.Failure failure -> Some failure | _ -> None)
                         let warnings = 
                             results 
-                            |> List.collect (function | LintResult.Success warning -> warning | _ -> List.empty)
+                            |> List.collect (function | LintResult.Success warning -> [] | _ -> List.empty)
             
                         match failures with
                         | firstFailure :: _ -> LintResult.Failure firstFailure
                         | [] -> LintResult.Success warnings
                 | FileType.Project
                 | _ -> Lint.asyncLintProject lintParams target toolsPath |> Async.RunSynchronously
```

- **Verdict:** Real gap
- **Evidence:** `lint <folder>/*.fs`, on a file a default hint matches, reports 1 warning and exits with -1; with the mutant, 0 warnings and exit code 0, as the wildcard's results lose their warnings.

## 12. #322 `src/FSharpLint.Core/Application/Lint.fs:413:28`

- **Change:** Empty, `string ex` → `""`
- **In:** `getConfig`
- **Ran:** tests/FSharpLint.FunctionalTest/FSharpLint.FunctionalTest.fsproj: 1 tests, 0 failed
- **Tests that reach it:** FSharpLint.FunctionalTest, 1: `InvalidConfig`

```diff
         | Configuration config -> Ok config
         | FromFile filePath ->
             try
                 Configuration.loadConfig filePath
                 |> Ok
             with
-            | ex -> Error (string ex)
+            | ex -> Error ("")
         | Default ->
             try
                 Configuration.loadConfig $"./{Configuration.SettingsFileName}"
                 |> Ok
             with
             | :? System.IO.FileNotFoundException ->
```

- **Verdict:** Real gap
- **Evidence:** Linting with a configuration file that isn't JSON fails with a description that names the exception (`FSharpLint.Framework.Configuration+ConfigurationException: ...`); with the mutant, with an empty one.

## 13. #1085 `src/FSharpLint.Core/Rules/Conventions/EnsureTailCallDiagnosticsInRecursiveFunctions.fs:23:17`

- **Change:** Empty, `message` → `""`
- **In:** `emitWarning`
- **Ran:** tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: 2 tests, 0 failed
- **Tests that reach it:** FSharpLint.Core.Tests, 2: `Should error when function is recursive, but has no [<TailCall>] attribute`, `Should error when functions are mutually recursive, but one of them has no [<TailCall>] attribute`

```diff
             )
         { Range = func.Range
           Message = 
             if isNested then 
                 sprintf "%s %s" message (Resources.GetString "RulesEnsureTailCallDiagnosticsInRecursiveFunctionsNested") 
             else
-                message
+                ""
           SuggestedFix = None
           TypeChecks = list.Empty }
 
     let processFunction isNested checkInfo funcs functionInfo =
         if UnneededRecKeyword.functionIsCalledInOneOf checkInfo functionInfo funcs then
             let hasTailCallAttribute =
```

- **Verdict:** Real gap
- **Evidence:** `ensureTailCallDiagnosticsInRecursiveFunctions` warns of a top-level `let rec f` with `The 'f' function has a "rec" keyword, but no [<TailCall>] attribute. ...`; with the mutant, with an empty message.

## 14. #2251 `src/FSharpLint.Core/Rules/Formatting/Typography/NoTabCharacters.fs:18:13`

- **Change:** Empty, `current` → `[]`
- **In:** `builder`
- **Ran:** tests/FSharpLint.Console.Tests/FSharpLint.Console.Tests.fsproj: 8 tests, 0 failed; tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: 876 tests, 0 failed; tests/FSharpLint.FunctionalTest/FSharpLint.FunctionalTest.fsproj: 10 tests, 0 failed
- **Tests that reach it:** FSharpLint.Console.Tests, 8: `Lint file, expected rules are triggered.`, `Lint file, warning prefix and project recommendation are output.`, `Lint source with error suppressed, no error is given.`, `Lint source with valid config to disable rule, disabled rule is not triggered for given source.`, `Lint source without any config, rule enabled in default config is triggered for given source.`, `Lint wildcard *.fs, warning prefix and project recommendation are output.`, `Lint wildcard *.fsx, warning prefix and project recommendation are NOT output.`, `Regression test: typePrefixing rule with old config format should still work`
- **Tests that reach it:** FSharpLint.Core.Tests, 861: `AbstractClassNameDoesNotBeginWithI`, `AbstractMemberNameIsCamelCase`, `AbstractMemberNameIsPascalCase`, `AbstractPropertyNameIsCamelCase`, `AbstractPropertyNameIsPascalCase`, `ActivePatternContainsUnderscore`, `ActivePatternDoesNotContainUnderscore`, `ActivePatternDoesNotGenerateWarning`, and 853 more
- **Tests that reach it:** FSharpLint.FunctionalTest, 10: `FunctionalTestConsoleApplication`, `FunctionalTestConsoleApplicationSolution`, `Lint multi-targeted project`, `Lint project via absolute path`, `SLN: lint solution (absolute path)`, `SLN: lint solution (relative path)`, `SLNF: lint solution (absolute path)`, `SLNF: lint solution (relative path)`, and 2 more

```diff
 
     let builder current astNode =
         match astNode with
         | Expression(SynExpr.Const(SynConst.String(value, _, _), range)) ->
             (value, range) :: current
         | _ ->
-            current
+            []
 
 let checkNoTabCharacters literalStrings (args:LineRuleParams) =
     let isInLiteralString range =
         Seq.exists (fun (_, literalRange) -> ExpressionUtilities.rangeContainsOtherRange literalRange range) literalStrings
 
     let indexOfTab = args.Line.IndexOf('\t')
```

- **Verdict:** Real gap
- **Evidence:** `noTabCharacters` doesn't warn of a tab in a string literal followed by other code; with the mutant it does, as the literals collected are dropped at the next node that isn't one.

## 15. #25 `src/FSharpLint.Console/Program.fs:67:15`

- **Change:** StringMethod, `normalizedPattern.IndexOf "**/"` → `normalizedPattern.LastIndexOf "**/"`
- **In:** `expandWildcard`
- **Ran:** tests/FSharpLint.Console.Tests/FSharpLint.Console.Tests.fsproj: 7 tests, 0 failed
- **Tests that reach it:** FSharpLint.Console.Tests, 7: `Lint wildcard *.fs, warning prefix and project recommendation are output.`, `Lint wildcard *.fsx, warning prefix and project recommendation are NOT output.`, `expandWildcard finds .fs files in current directory`, `expandWildcard finds .fsx files`, `expandWildcard finds project files`, `expandWildcard finds solution files`, `expandWildcard returns empty list for non-existent directory`

```diff
     let isValidTargetFile (filePath:string) =
         validTargetFileExtensions |> List.exists filePath.EndsWith
     
     let normalizedPattern = pattern.Replace('\\', '/')
     
     let directory, searchPattern, searchOption =
-        match normalizedPattern.IndexOf "**/" with
+        match normalizedPattern.LastIndexOf "**/" with
         | -1 ->
             // Non-recursive pattern
             match normalizedPattern.LastIndexOf '/' with
             | -1 -> (".", normalizedPattern, SearchOption.TopDirectoryOnly)
             | lastSeparator ->
                 let dir = normalizedPattern.Substring(0, lastSeparator)
```

- **Verdict:** Real gap
- **Evidence:** `lint` with a pattern with `**/` twice (`<folder>/**/deeper/**/*.fs`) fails with `Could not find a part of the path`, exit code -1; with the mutant, it finds no files and exits with 0, as the pattern is split at its last `**/`, not its first.

## 16. #121 `src/FSharpLint.Core/Application/Configuration.fs:86:45`

- **Change:** StringMethod, `StringSplitOptions.RemoveEmptyEntries` → `StringSplitOptions.None`
- **In:** `getRegexSegments`
- **Ran:** tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: 8 tests, 0 failed; tests/FSharpLint.FunctionalTest/FSharpLint.FunctionalTest.fsproj: 11 tests, 0 failed
- **Tests that reach it:** FSharpLint.Core.Tests, 8: `Ignore all files ignores any given file.`, `Ignoring a directory doesn't ignore a file.`, `Ignoring a file doesn't ignore a directory.`, `Ignoring a file name not inside a path does not ignore the path`, `Ignoring a file that does not exist inside a directory that does exist does not ignore the file.`, `Ignoring all files in a given directory ignores a given file from the directory.`, `Ignoring the contents of a directory and then negating a specific file ignores all files other than the negated file.`, `Ingoring a file that was previously negated ignores the file.`
- **Tests that reach it:** FSharpLint.FunctionalTest, 11: `FunctionalTestConsoleApplication`, `FunctionalTestConsoleApplicationSolution`, `Lint multi-targeted project`, `Lint project via absolute path`, `Lint project with default config tries to load fsharplint_json`, `SLN: lint solution (absolute path)`, `SLN: lint solution (relative path)`, `SLNF: lint solution (absolute path)`, and 3 more

```diff
                 $"""^{Regex.Escape(glob).Replace(@"\*", ".*").Replace(@"\?", ".")}$""",
                 RegexOptions.IgnoreCase ||| RegexOptions.Singleline)
 
         let isDirectory = path.EndsWith("/")
 
         let getRegexSegments (path:string) =
-            path.Split(Array.singleton '/', StringSplitOptions.RemoveEmptyEntries)
+            path.Split(Array.singleton '/', StringSplitOptions.None)
             |> Array.map globToRegex
 
         if path.StartsWith("!") then
             getRegexSegments (path.Substring(1))
             |> Array.toList
             |> fun segments -> Negate(segments, IsDirectory(isDirectory))
```

- **Verdict:** Real gap
- **Evidence:** `IgnoreFiles.shouldFileBeIgnored` with the ignore path `src/` ignores `src/a.fs` and `src/b/a.fs`, and with `src//a.fs` or `/src/a.fs` ignores `src/a.fs`; with the mutant, none of them, as the empty segments are kept.

## 17. #127 `src/FSharpLint.Core/Application/Configuration.fs:94:34`

- **Change:** StringMethod, `path.StartsWith(@"\!")` → `path.EndsWith(@"\!")`
- **In:** `parseIgnorePath`
- **Ran:** tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: 8 tests, 0 failed; tests/FSharpLint.FunctionalTest/FSharpLint.FunctionalTest.fsproj: 11 tests, 0 failed
- **Tests that reach it:** FSharpLint.Core.Tests, 8: `Ignore all files ignores any given file.`, `Ignoring a directory doesn't ignore a file.`, `Ignoring a file doesn't ignore a directory.`, `Ignoring a file name not inside a path does not ignore the path`, `Ignoring a file that does not exist inside a directory that does exist does not ignore the file.`, `Ignoring all files in a given directory ignores a given file from the directory.`, `Ignoring the contents of a directory and then negating a specific file ignores all files other than the negated file.`, `Ingoring a file that was previously negated ignores the file.`
- **Tests that reach it:** FSharpLint.FunctionalTest, 11: `FunctionalTestConsoleApplication`, `FunctionalTestConsoleApplicationSolution`, `Lint multi-targeted project`, `Lint project via absolute path`, `Lint project with default config tries to load fsharplint_json`, `SLN: lint solution (absolute path)`, `SLN: lint solution (relative path)`, `SLNF: lint solution (absolute path)`, and 3 more

```diff
 
         if path.StartsWith("!") then
             getRegexSegments (path.Substring(1))
             |> Array.toList
             |> fun segments -> Negate(segments, IsDirectory(isDirectory))
         else
-            getRegexSegments (if path.StartsWith(@"\!") then path.Substring(1) else path)
+            getRegexSegments (if path.EndsWith(@"\!") then path.Substring(1) else path)
             |> Array.toList
             |> fun segments -> Ignore(segments, IsDirectory(isDirectory))
 
     [<TailCall>]
     let rec private doesGlobSeqMatchPathSeq globs isDirectory remainingPath currentlyMatchingGlobs =
         let getRemainingGlobSeqForMatches (pathSegment:string) (globSeqs:Regex list list) =
```

- **Verdict:** Real gap
- **Evidence:** `IgnoreFiles.shouldFileBeIgnored` with the ignore path `\!a.fs` (an escaped `!`) ignores `!a.fs`; with the mutant, it doesn't.

## 18. #263 `src/FSharpLint.Core/Application/Configuration.fs:699:85`

- **Change:** StringMethod, `System.StringComparison.Ordinal` → `System.StringComparison.OrdinalIgnoreCase`
- **In:** `resourceName`
- **Ran:** tests/FSharpLint.Console.Tests/FSharpLint.Console.Tests.fsproj: fresh process: reached from once-per-process code; 8 tests, 0 failed; tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: fresh process: reached from once-per-process code; 9 tests, 0 failed; tests/FSharpLint.FunctionalTest/FSharpLint.FunctionalTest.fsproj: fresh process: reached from once-per-process code; 13 tests, 0 failed
- **Tests that reach it:** FSharpLint.Console.Tests, 8: `Lint file, expected rules are triggered.`, `Lint file, warning prefix and project recommendation are output.`, `Lint source with error suppressed, no error is given.`, `Lint source with valid config to disable rule, disabled rule is not triggered for given source.`, `Lint source without any config, rule enabled in default config is triggered for given source.`, `Lint wildcard *.fs, warning prefix and project recommendation are output.`, `Lint wildcard *.fsx, warning prefix and project recommendation are NOT output.`, `Regression test: typePrefixing rule with old config format should still work`
- **Tests that reach it:** FSharpLint.Core.Tests, 9: `Camel case JSON config correctly parsed into expected config records`, `Ignore all files ignores any given file.`, `Ignoring a directory doesn't ignore a file.`, `Ignoring a file doesn't ignore a directory.`, `Ignoring a file name not inside a path does not ignore the path`, `Ignoring a file that does not exist inside a directory that does exist does not ignore the file.`, `Ignoring all files in a given directory ignores a given file from the directory.`, `Ignoring the contents of a directory and then negating a specific file ignores all files other than the negated file.`, and 1 more
- **Tests that reach it:** FSharpLint.FunctionalTest, 13: `FunctionalTestConsoleApplication`, `FunctionalTestConsoleApplicationSolution`, `InvalidConfig`, `Lint multi-targeted project`, `Lint project via absolute path`, `Lint project with default config tries to load fsharplint_json`, `SLN: lint solution (absolute path)`, `SLN: lint solution (relative path)`, and 5 more

```diff
 /// A default configuration specifying every analyser and rule is included as a resource file in the framework.
 /// This function loads and returns this default configuration.
 let defaultConfiguration =
     let assembly = typeof<Rules.Rule>.GetTypeInfo().Assembly
     let resourceName = 
         Assembly.GetExecutingAssembly().GetManifestResourceNames()
-        |> Seq.tryFind (fun resourceFile -> resourceFile.EndsWith(SettingsFileName, System.StringComparison.Ordinal))
+        |> Seq.tryFind (fun resourceFile -> resourceFile.EndsWith(SettingsFileName, System.StringComparison.OrdinalIgnoreCase))
         |> Option.defaultWith (fun () -> failwith "Could not get resource name")
     use stream = assembly.GetManifestResourceStream(resourceName)
     match stream with
     | null -> failwithf "Resource '%s' not found in assembly '%s'" resourceName (assembly.FullName)
     | _ ->
         use reader = new System.IO.StreamReader(stream)
```

- **Verdict:** Equivalent
- **Evidence:** Of the assembly's manifest resources (`FSharpLint.Core.Text.resources`, `FSharpLint.Core.fsharplint.json` and the compiler's four `FSharp...CompressedData...` blobs, listed by the probe), only `FSharpLint.Core.fsharplint.json` ends with `fsharplint.json`, with or without case, so both comparisons find the same one. The resources are fixed when the assembly is built.

## 19. #862 `src/FSharpLint.Core/Framework/Utilities.fs:153:47`

- **Change:** StringMethod, `line.TrimStart()` → `line`
- **In:** `map`
- **Ran:** tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: 8 tests, 0 failed
- **Tests that reach it:** FSharpLint.Core.Tests, 8: `Error for missing space between module declarations`, `Error for no space between class members`, `Error for no space between module declarations`, `Error for too much spacing between class members`, `No error for correct spacing between class members`, `No error for correct spacing between class members with comment`, `No error for correct spacing between module declarations`, `No error for correct spacing between module declarations with comments`

```diff
                 precedingText.Split '\n'
                 |> Array.rev
                 |> FSharpx.Collections.Seq.tryHeadTail
             match maybeHeadTail with
             | Some(_, lines) ->
                 lines
-                |> Seq.takeWhile (fun line -> line.TrimStart().StartsWith("//"))
+                |> Seq.takeWhile (fun line -> line.StartsWith("//"))
                 |> Seq.length
             | None ->
                 0
 
         tryFindTextOfRange range text
         |> Option.map map
```

- **Verdict:** Real gap
- **Evidence:** `classMemberSpacing` doesn't warn of a record's two members separated by a blank line and an indented comment; with the mutant it does, as the indented comment isn't counted.

## 20. #1410 `src/FSharpLint.Core/Rules/Conventions/Naming/PublicValuesNames.fs:18:17`

- **Change:** StringMethod, `ident.idText.StartsWith("|")` → `ident.idText.EndsWith("|")`
- **In:** `isNotActivePattern`
- **Ran:** tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: 4 tests, 0 failed; tests/FSharpLint.FunctionalTest/FSharpLint.FunctionalTest.fsproj: 10 tests, 0 failed
- **Tests that reach it:** FSharpLint.Core.Tests, 4: `ActivePatternDoesNotGenerateWarning`, `PublicFunctionNameIsCamelCase`, `PublicFunctionNameIsPascalCase`, `PublicTupleIsPascalCase`
- **Tests that reach it:** FSharpLint.FunctionalTest, 10: `FunctionalTestConsoleApplication`, `FunctionalTestConsoleApplicationSolution`, `Lint multi-targeted project`, `Lint project via absolute path`, `SLN: lint solution (absolute path)`, `SLN: lint solution (relative path)`, `SLNF: lint solution (absolute path)`, `SLNF: lint solution (relative path)`, and 2 more

```diff
             let checkNotUnionCase ident = fun () -> 
                 typeChecker
                 |> Option.map (fun checker -> isNotUnionCase checker ident)
                 |> Option.defaultValue false
 
             let isNotActivePattern (ident:Ident) =
-                ident.idText.StartsWith("|")
+                ident.idText.EndsWith("|")
                 |> not
 
             match pattern with
             | SynPat.LongIdent(longIdent, _, _, _, _, _) ->
                 // If a pattern identifier is made up of more than one part then it's not binding a new value.
                 let singleIdentifier = List.length longIdent.LongIdent = 1
```

- **Verdict:** Equivalent
- **Evidence:** An identifier's text contains `|` only in an active pattern's name, which FCS writes as `|A|_|` (starting and ending with `|`, so `StartsWith` and `EndsWith` agree), or in a name quoted in double backticks; and the naming check skips quoted names (`NamingHelper.fs:212`, `isNotDoubleBackTickedIdent`). The probe's quoted function name ending with `|` gives no warning with or without the mutant.

## 21. #1928 `src/FSharpLint.Core/Rules/Conventions/RedundantNewKeyword.fs:42:44`

- **Change:** StringMethod, `fromText.TrimStart()` → `fromText.TrimEnd()`
- **In:** `withoutLeadingWhitespace`
- **Ran:** tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: fresh process: in a lazy value the warm process may have computed already; 10 tests, 0 failed
- **Tests that reach it:** FSharpLint.Core.Tests, 10: `Lint gives suggestion when new keyword is not required.`, `New keyword is required for known type that implements IDisposable`, `New keyword not considered unnecassery if used with a constructor of a type which implements IDisposable.`, `Quick fix for unnecassery new keyword.`, `new keyword is not required (1).`, `new keyword is not required (2).`, `new keyword is not required (3).`, `new keyword is required.`, and 2 more

```diff
         | Some _ -> false
         | None -> true
 
     let generateFix (text:string) range = lazy(
         ExpressionUtilities.tryFindTextOfRange range text
         |> Option.map (fun fromText ->
-            let withoutLeadingWhitespace = fromText.TrimStart()
+            let withoutLeadingWhitespace = fromText.TrimEnd()
             let newKeywordRemoved = withoutLeadingWhitespace.Substring(3).TrimStart()
             { FromText = fromText; FromRange = range; ToText = newKeywordRemoved }))
 
     match (args.AstNode, args.CheckInfo) with
     | AstNode.Expression(SynExpr.New(_, SynType.LongIdent(identifier), _, range)), Some checkInfo
     | AstNode.Expression(SynExpr.New(_, SynType.App(SynType.LongIdent(identifier), _, _, _, _, _, _), _, range)), Some checkInfo ->
```

- **Verdict:** Equivalent
- **Evidence:** `fromText` is the text of a `new` expression's range, which starts at `new` and ends at the constructor call's closing parenthesis, so it has no leading or trailing whitespace: `TrimStart` and `TrimEnd` both leave it as it is. The probe's fixes, with extra spaces around and inside the expression, are the same with and without the mutant.

## 22. #2698 `src/FSharpLint.Core/Rules/NamingHelper.fs:242:97`

- **Change:** StringMethod, `identifierSegment.Trim()` → `identifierSegment`
- **In:** `activePatternIdentifiers`
- **Ran:** tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: 6 tests, 0 failed
- **Tests that reach it:** FSharpLint.Core.Tests, 6: `ActivePatternContainsUnderscore`, `ActivePatternDoesNotContainUnderscore`, `PartialActivePatternContainsUnderscore`, `PartialActivePatternDoesNotContainUnderscore`, `PatternFunctionValidActivePattern`, `PatternFunctionValidPartialActivePattern`

```diff
 let isActivePattern (identifier:Ident) =
     PrettyNaming.IsActivePatternName identifier.idText
 
 let activePatternIdentifiers (identifier:Ident) =
     identifier.idText.Split('|')
     |> Seq.toArray
-    |> Array.filter (fun identifierSegment -> not <| String.IsNullOrEmpty(identifierSegment) && identifierSegment.Trim() <> "_")
+    |> Array.filter (fun identifierSegment -> not <| String.IsNullOrEmpty(identifierSegment) && identifierSegment <> "_")
 
 
 /// Specifies access control level as described in
 /// https://docs.microsoft.com/en-us/dotnet/fsharp/language-reference/access-control .
 /// Higher levels also include lower levels, so e.g. identifier marked with Public
 /// is also accessible in Internal and Private scopes.
```

- **Verdict:** Equivalent
- **Evidence:** FCS writes an active pattern's name without spaces however the source spaces it (`(| Even | _ |)` has the text `|Even|_|`, shown by a parse dump through FSharpLint's own FCS), so its segments have nothing to trim. A quoted name with spaces in it is skipped by the naming check (`NamingHelper.fs:212`), as the probe's ``` ``|Odd| _ |`` ``` shows.

## 23. #362 `src/FSharpLint.Core/Framework/AbstractSyntaxArray.fs:218:30`

- **Change:** Bitwise, `^^^` → `&&&`
- **In:** `fieldNamesHash`
- **Ran:** tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: 19 tests, 0 failed
- **Tests that reach it:** FSharpLint.Core.Tests, 19: `Can use pipe operator for multi-line first argument`, `Equality hint must not match an expression that's assigning a field within a constructor.`, `Error for incorrect record field indentation`, `FavourStaticEmptyFieldsShouldProduceError10`, `FavourStaticEmptyFieldsShouldProduceError11`, `FavourStaticEmptyFieldsShouldProduceError12`, `FavourStaticEmptyFieldsShouldProduceError13`, `FavourStaticEmptyFieldsShouldProduceError14`, and 11 more

```diff
                 recordFields
                 |> Seq.map 
                     (function 
                      | SynExprRecordField.SynExprRecordField((ident, _), _, Some(_), _, _) -> 
                         getIdentHash (ident.LongIdent |> List.map (fun each -> each.idText))
                      | _ -> 0)
-                |> Seq.fold (^^^) 0
+                |> Seq.fold (&&&) 0
             let fields =
                 recordFields
                 |> List.choose 
                     (function | SynExprRecordField.SynExprRecordField((_, _), _, maybeExpr, _, _) -> maybeExpr)
                 |> List.map Expression
             getHashCode fieldNamesHash (rest @ fields)
```

- **Verdict:** Real gap
- **Evidence:** The hint `a = a ===> true` doesn't match `{ r with A = 1 } = { r with B = 1 }`; with the mutant it does, as every record expression's field names hash to 0, so two that differ only in their fields look alike.

## 24. #2271 `src/FSharpLint.Core/Rules/Formatting/Typography/TrailingWhitespaceOnLine.fs:25:23`

- **Change:** Equality, `=` → `<>`
- **In:** `isSymbol`
- **Ran:** tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: 1 tests, 0 failed
- **Tests that reach it:** FSharpLint.Core.Tests, 1: `SingleSpaceOnEndOfLineAfterOperatorWithConfigPropertyOn`

```diff
 
     let isSymbol character =
         let symbols =
             [ '>';'<';'+';'-';'*';'=';'~';'%';'&';'|';'@'
               '#';'^';'!';'?';'/';'.';':';',';'(';')';'[';']';'{';'}' ]
 
-        List.exists ((=) character) symbols
+        List.exists ((<>) character) symbols
 
     let doesStringNotEndWithWhitespace (str:string) =
         match (config.NumberOfSpacesAllowed, config.OneSpaceAllowedAfterOperator) with
         | (numberOfSpacesAllowed, _) when numberOfSpacesAllowed > 0 ->
             str.Length - str.TrimEnd().Length <= numberOfSpacesAllowed
         | (_, isOneSpaceAllowedAfterOperator) when isOneSpaceAllowedAfterOperator ->
```

- **Verdict:** Real gap
- **Evidence:** `trailingWhitespaceOnLine`, allowing one space after an operator only, warns of `let x = 1 ` (a space after `1`); with the mutant it doesn't, as every character but one counts as an operator.

## 25. #1027 `src/FSharpLint.Core/Rules/Conventions/DisallowShadowing.fs:56:26`

- **Change:** List, `(definitions, rhs) :: rest` → `rest`
- **In:** `processPatterns`
- **Ran:** tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: 2 tests, 0 failed
- **Tests that reach it:** FSharpLint.Core.Tests, 2: `Should not produce error for bindings in match patterns that are not shadowing`, `Should produce error for shadowed variable (as match pattern)`

```diff
             definitions
             |> Array.filter (fun usage -> not <| ExpressionUtilities.rangeContainsOtherRange lhs.Range usage.Range)
         processPatterns ([ (definitionsExcludingLhs, lhs); (definitionsExcludingLhs, rhs) ] @ rest)
     | (definitions, SynPat.ArrayOrList(_, pats, _)) :: rest -> 
         processPatterns ((pats |> List.map (fun pat -> (definitions, pat))) @ rest)
     | (definitions, SynPat.As(_lhs, rhs, _)) :: rest -> 
-        processPatterns ((definitions, rhs) :: rest)
+        processPatterns (rest)
     | (definitions, SynPat.OptionalVal(ident, _)) :: rest ->
         rangeIncludesDefinitions definitions ident.idRange
         || processPatterns rest
     | (definitions, SynPat.Paren(pat, _)) :: rest ->
         processPatterns ((definitions, pat) :: rest)
     | (definitions, SynPat.Record(fieldPats, _)) :: rest ->
```

- **Verdict:** Real gap
- **Evidence:** `disallowShadowing` warns of `let x = 2` in a match clause whose pattern is `_ as x`; with the mutant it doesn't, as the `as` pattern's right side isn't searched for the value shadowed.

## 26. #1722 `src/FSharpLint.Core/Rules/Conventions/NoPartialFunctions.fs:103:39`

- **Change:** List, `inpExpr :: rest` → `rest`
- **In:** `tryFindTypedExpression`
- **Ran:** tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: 1 tests, 0 failed
- **Tests that reach it:** FSharpLint.Core.Tests, 1: `Regression found when parsing Console/Program_fs`

```diff
         tryFindTypedExpression range (lvalueExpr :: rvalueExpr :: rest)
     | FSharpExprPatterns.Application(funcExpr, _typeArgs, argExprs) :: rest -> 
         tryFindTypedExpression range (funcExpr :: argExprs @ rest)
     | FSharpExprPatterns.Call(objExprOpt, _memberOrFunc, _typeArgs1, _typeArgs2, argExprs) :: rest ->
         tryFindTypedExpression range ((Option.toList objExprOpt) @ argExprs @ rest)
     | FSharpExprPatterns.Coerce(_targetType, inpExpr) :: rest -> 
-        tryFindTypedExpression range (inpExpr :: rest)
+        tryFindTypedExpression range (rest)
     | FSharpExprPatterns.FastIntegerForLoop(startExpr, limitExpr, consumeExpr, _isUp, _, _) :: rest -> 
         tryFindTypedExpression range ([ startExpr; limitExpr; consumeExpr ] @ rest)
     | FSharpExprPatterns.ILAsm(_asmCode, _typeArgs, argExprs) :: rest -> 
         tryFindTypedExpression range (argExprs @ rest)
     | FSharpExprPatterns.ILFieldGet (objExprOpt, _fieldType, _fieldName) :: rest -> 
         tryFindTypedExpression range (Option.toList objExprOpt @ rest)
```

- **Verdict:** Real gap
- **Evidence:** `noPartialFunctions` warns of `(List.tryHead xs).Value` inside an upcast (`:> System.IComparable`); with the mutant it doesn't.

## 27. #1732 `src/FSharpLint.Core/Rules/Conventions/NoPartialFunctions.fs:113:39`

- **Change:** List, `[ guardExpr; thenExpr; elseExpr ] @ rest` → `[ guardExpr; thenExpr; elseExpr ]`
- **In:** `tryFindTypedExpression`
- **Ran:** tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: 1 tests, 0 failed
- **Tests that reach it:** FSharpLint.Core.Tests, 1: `Regression found when parsing Console/Program_fs`

```diff
         tryFindTypedExpression range (argExprs @ rest)
     | FSharpExprPatterns.ILFieldGet (objExprOpt, _fieldType, _fieldName) :: rest -> 
         tryFindTypedExpression range (Option.toList objExprOpt @ rest)
     | FSharpExprPatterns.ILFieldSet (objExprOpt, _fieldType, _fieldName, valueExpr) :: rest -> 
         tryFindTypedExpression range (Option.toList objExprOpt @ valueExpr :: rest)
     | FSharpExprPatterns.IfThenElse (guardExpr, thenExpr, elseExpr) :: rest -> 
-        tryFindTypedExpression range ([ guardExpr; thenExpr; elseExpr ] @ rest)
+        tryFindTypedExpression range ([ guardExpr; thenExpr; elseExpr ])
     | FSharpExprPatterns.Lambda(_lambdaVar, bodyExpr) :: rest -> 
         tryFindTypedExpression range (bodyExpr :: rest)
     | FSharpExprPatterns.Let((_bindingVar, bindingExpr, _), bodyExpr) :: rest -> 
         tryFindTypedExpression range (bindingExpr :: bodyExpr :: rest)
     | FSharpExprPatterns.LetRec(recursiveBindings, bodyExpr) :: rest ->
         let bindingExprs =
```

- **Verdict:** Real gap
- **Evidence:** `noPartialFunctions` warns of `(List.tryHead xs).Value` in a function declared before one whose body is an `if`; with the mutant it doesn't, as the walk stops at that `if`.

## 28. #1733 `src/FSharpLint.Core/Rules/Conventions/NoPartialFunctions.fs:113:39`

- **Change:** List, `[ guardExpr; thenExpr; elseExpr ] @ rest` → `rest`
- **In:** `tryFindTypedExpression`
- **Ran:** tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: 1 tests, 0 failed
- **Tests that reach it:** FSharpLint.Core.Tests, 1: `Regression found when parsing Console/Program_fs`

```diff
         tryFindTypedExpression range (argExprs @ rest)
     | FSharpExprPatterns.ILFieldGet (objExprOpt, _fieldType, _fieldName) :: rest -> 
         tryFindTypedExpression range (Option.toList objExprOpt @ rest)
     | FSharpExprPatterns.ILFieldSet (objExprOpt, _fieldType, _fieldName, valueExpr) :: rest -> 
         tryFindTypedExpression range (Option.toList objExprOpt @ valueExpr :: rest)
     | FSharpExprPatterns.IfThenElse (guardExpr, thenExpr, elseExpr) :: rest -> 
-        tryFindTypedExpression range ([ guardExpr; thenExpr; elseExpr ] @ rest)
+        tryFindTypedExpression range (rest)
     | FSharpExprPatterns.Lambda(_lambdaVar, bodyExpr) :: rest -> 
         tryFindTypedExpression range (bodyExpr :: rest)
     | FSharpExprPatterns.Let((_bindingVar, bindingExpr, _), bodyExpr) :: rest -> 
         tryFindTypedExpression range (bindingExpr :: bodyExpr :: rest)
     | FSharpExprPatterns.LetRec(recursiveBindings, bodyExpr) :: rest ->
         let bindingExprs =
```

- **Verdict:** Real gap
- **Evidence:** `noPartialFunctions` warns of `(List.tryHead xs).Value` in an `if`'s branch; with the mutant it doesn't.

## 29. #1744 `src/FSharpLint.Core/Rules/Conventions/NoPartialFunctions.fs:128:39`

- **Change:** List, `argExprs @ rest` → `rest`
- **In:** `tryFindTypedExpression`
- **Ran:** tests/FSharpLint.Core.Tests/FSharpLint.Core.Tests.fsproj: 1 tests, 0 failed
- **Tests that reach it:** FSharpLint.Core.Tests, 1: `Regression test for object expressions`

```diff
         tryFindTypedExpression range (bindingExprs @ bodyExpr :: rest)
     | FSharpExprPatterns.NewArray(_arrayType, argExprs) :: rest -> 
         tryFindTypedExpression range (argExprs @ rest)
     | FSharpExprPatterns.NewDelegate(_delegateType, delegateBodyExpr) :: rest -> 
         tryFindTypedExpression range (delegateBodyExpr :: rest)
     | FSharpExprPatterns.NewObject(_objType, _typeArgs, argExprs) :: rest -> 
-        tryFindTypedExpression range (argExprs @ rest)
+        tryFindTypedExpression range (rest)
     | FSharpExprPatterns.NewRecord(_recordType, argExprs) :: rest ->  
         tryFindTypedExpression range (argExprs @ rest)
     | FSharpExprPatterns.NewAnonRecord(_recordType, argExprs) :: rest ->  
         tryFindTypedExpression range (argExprs @ rest)
     | FSharpExprPatterns.NewTuple(_tupleType, argExprs) :: rest -> 
         tryFindTypedExpression range (argExprs @ rest)
```

- **Verdict:** Real gap
- **Evidence:** `noPartialFunctions` warns of `(List.tryHead xs).Value` as a constructor's argument (`System.Text.StringBuilder(...)`); with the mutant it doesn't.
