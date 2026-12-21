# New mutators' survivor audit: Argu

- **Run:** `.vm-runs/reference-20261220-172634/results/argu-estimate-first/runs/20261220-223053/mutation-report.json` (M6 reference session, 2026-12-20; not in git)
- **Sample:** 10 of the new mutators' 51 survivors (`--only new-mutants.tsv`), drawn by `acceptance/sample-survivors.fsx` with seed 1
- **Ids:** 150 221 422 512 549 559 564 594 686 701
- **Result:** 9 real gaps, 1 equivalent, no tool errors
- **By mutator:** Format 6 sampled, none equivalent; Numeric 4 sampled, 1 equivalent
- **Probe:** `probe.fsx` (Argu.Tests), run 2026-12-21 on a laptop rebuild of the run's instrumented build: the same commit, SDK and Instar (0.1.0-alpha.146, 0996975), with all 792 mutants at the same ids as in the run's report

Each survivor gets one verdict:

- **Real gap:** a test could kill it. Shown by a probe through the public API: the same calls, with and without the
  mutant, give different results (`acceptance/run-probe.sh`, on the run's own instrumented build).
- **Equivalent:** no test can. Argued from the code, naming what makes it so; a probe that shows no difference
  isn't an argument.
- **Tool error:** the tests do kill it, or the mutant isn't the change reported. Each is a bug to fix before the
  run can be a reference.

## 1. #150 `src/Argu/Parsers/Cli.fs:214:43`

- **Change:** Numeric, `5` → `6`
- **In:** `fields`
- **Ran:** fresh process: reached from once-per-process code; 14 tests, 0 failed
- **Tests that reach it:** Argu.Tests, 14: `Argu.Tests.Main.Main command parsing should allow trailing arguments`, `Argu.Tests.Main.Main command parsing should fail on missing parameters`, `Argu.Tests.Main.Main command parsing should not permit interstitial arguments`, `Argu.Tests.Main.Simple subcommand parsing 1`, `Argu.Tests.PrimitiveTests+Traps for defaulting and or post-processing functions.Trap defaulting function exceptions`, `Argu.Tests.PrimitiveTests+Traps for defaulting and or post-processing functions.Trap defaulting function exceptions (for overloads with parse functions)`, `Argu.Tests.PrimitiveTests+Traps for defaulting and or post-processing functions.Trap post processing exceptions for GetResult overloads with default values`, `Argu.Tests.PrimitiveTests+Traps for defaulting and or post-processing functions.Trap post processing exceptions for GetResult overloads with defaulting functions`, and 6 more

```diff
         | Primitives parsers ->
             // since main command syntax deals with a degree of implicitness
             // we need a way to backtrack in case of a parse error.
             // In that case, we pass any accumulated tokens to the regular
             // unrecognized argument resolution logic
             let tokens = ResizeArray<string>(5)
-            let fields = ResizeArray<obj>(5)
+            let fields = ResizeArray<obj>(6)
             let handleUnrecognized =
                 state.IgnoreUnrecognizedArgs ||
                 Option.isSome argInfo.UnrecognizedGatherParam.Value
 
             let parseSingleParameter isFirst =
                 tokens.Clear(); fields.Clear()
```

- **Verdict:** Equivalent
- **Evidence:** `5` is only the initial capacity of `fields`, which is used through `Clear`, `Add`, `Count` and `ToArray` alone; nothing reads its `Capacity`, and a `ResizeArray` grows as needed, so a capacity of 6 changes no result.

## 2. #221 `src/Argu/Parsers/Cli.fs:406:65`

- **Change:** Format, `"argument '%s' is assigned invalid value, should be <%s>."` → `"%s%s"`
- **In:** `argument`
- **Ran:** 1 tests, 0 failed
- **Tests that reach it:** Argu.Tests, 1: `Argu.Tests.Main.F# Enumeration parameter should fail on unsupported values`

```diff
                 | NoAssignment ->
                     parseOptionalWithoutAssignment<'T> field state argInfo
                 | Assignment(_,_,eqp) ->
                     let argument =
                         try field.Parser eqp
                         with _ ->
-                            error argInfo ErrorCode.CommandLine "argument '%s' is assigned invalid value, should be <%s>."
+                            error argInfo ErrorCode.CommandLine "%s%s"
                                 token field.Description
 
                     argument :?> 'T |> Some :> obj }
 
         aggregator.AppendResult caseInfo name [| optArgument |]
 
```

- **Verdict:** Real gap
- **Evidence:** Parsing `--level=abc` for `[<EqualsAssignment>] Level of int option` fails with `argument '--level=abc' is assigned invalid value, should be <int>.`; with the mutant, with `--level=abcint`.

## 3. #422 `src/Argu/PreCompute.fs:401:21`

- **Change:** Format, `"Inherit attribute in '%O' not supported for subcommands."` → `"%O"`
- **In:** `checkSubCommand`
- **Ran:** fresh process: reached from once-per-process code; 1 tests, 0 failed
- **Tests that reach it:** Argu.Tests, 1: `Argu.Tests.Main.Fail on inherited nested union cases`

```diff
             arguExn "Rest attribute in '%O' not supported for subcommands." uci
         if isMandatory then
             arguExn "Mandatory attribute in '%O' not supported for subcommands." uci
         if isMainCommand.Value then
             arguExn "MainCommand attribute in '%O' not supported for subcommands." uci
         if isInherited then
-            arguExn "Inherit attribute in '%O' not supported for subcommands." uci
+            arguExn "%O" uci
 
     // Children need access to parent levels, but parent levels can't be created until child layers visited ...
     let mutable current : UnionCaseArgInfo option = None
     // ... protocol is that access to parent levels is deferred via delaying calls to `getCurrent` via Lazy
     // i.e. if this get fails, it;s because the protocol has not been honored
     let getCurrent () = Option.get current
```

- **Verdict:** Real gap
- **Evidence:** Creating a parser whose subcommand is marked `[<Inherit>]` fails with `Inherit attribute in 'Inherited.Go' not supported for subcommands.`; with the mutant, with `Inherited.Go` alone.

## 4. #512 `src/Argu/PreCompute.fs:678:31`

- **Change:** Numeric, `0` → `1`
- **In:** `postProcess`
- **Ran:** fresh process: reached from once-per-process code; 1 tests, 0 failed
- **Tests that reach it:** Argu.Tests, 1: `Argu.Tests.Main.Identify conflicting AppSettings identifiers`

```diff
             |> Seq.choose(fun arg -> arg.AppSettingsName |> Option.map (fun name -> name, arg))
             |> Seq.groupBy fst
             |> Seq.tryFind(fun (_,args) -> Seq.length args > 1)
             |> Option.iter (fun (name,args) ->
                 let conflicts = args |> Seq.map snd |> Seq.toArray
                 arguExn "parameters '%O' and '%O' using conflicting AppSettings identifier '%s'."
-                    conflicts[0].UnionCaseInfo conflicts[1].UnionCaseInfo name)
+                    conflicts[1].UnionCaseInfo conflicts[1].UnionCaseInfo name)
 
         // Evaluate every remaining lazy property to ensure that their checks run.
         // (Strict boolean fields no longer need forcing here.)
         for case in argInfo.Cases.Value do
             // Name / CommandLineNames / AppSettingsName are now strict (no lazy)
             // so they no longer need force-evaluation here.
```

- **Verdict:** Real gap
- **Evidence:** Two cases with the same `CustomAppSettings` name fail with a message naming `Conflicting.First` and `Conflicting.Second`; with the mutant, it names `Conflicting.Second` twice.

## 5. #549 `src/Argu/UnParsers.fs:73:35`

- **Change:** Format, `" <%s>%s<%s>"` → `"%s%s%s"`
- **In:** `format`
- **Ran:** 15 tests, 0 failed
- **Tests that reach it:** Argu.Tests, 15: `Argu.Tests.Main.Enumeration parameter should fail on unsupported values`, `Argu.Tests.Main.F# Enumeration parameter should fail on unsupported values`, `Argu.Tests.Main.Fail on misplaced First parameter`, `Argu.Tests.Main.Fail on misplaced Last parameter`, `Argu.Tests.Main.First Parameter not placed at beginning`, `Argu.Tests.Main.Help String`, `Argu.Tests.Main.Missing Mandatory parameter`, `Argu.Tests.Main.Should fail when Usage, Mandatory and raiseOnUsage = true`, and 7 more

```diff
             | Primitives parsers ->
                 match aI.CustomAssignmentSeparator.Value with
                 | Some {Separator = sep} when parsers.Length = 1 ->
                     yield sprintf "%s<%s>" sep parsers[0].Description
                 | Some {Separator = sep} ->
                     assert(parsers.Length = 2)
-                    yield sprintf " <%s>%s<%s>" parsers[0].Description sep parsers[1].Description
+                    yield sprintf "%s%s%s" parsers[0].Description sep parsers[1].Description
                 | None ->
                     for p in parsers do
                         yield sprintf " <%s>" p.Description
 
                 if aI.IsRest then yield "..."
 
```

- **Verdict:** Real gap
- **Evidence:** `PrintUsage`'s syntax line shows `[--define <key>=<value>]` for `[<EqualsAssignment>] Define of key: string * value: string`; with the mutant, `[--definekey=value]`.

## 6. #559 `src/Argu/UnParsers.fs:87:53`

- **Change:** Format, `" [<%s>...]"` → `"%s"`
- **In:** `format`
- **Ran:** 15 tests, 0 failed
- **Tests that reach it:** Argu.Tests, 15: `Argu.Tests.Main.Enumeration parameter should fail on unsupported values`, `Argu.Tests.Main.F# Enumeration parameter should fail on unsupported values`, `Argu.Tests.Main.Fail on misplaced First parameter`, `Argu.Tests.Main.Fail on misplaced Last parameter`, `Argu.Tests.Main.First Parameter not placed at beginning`, `Argu.Tests.Main.Help String`, `Argu.Tests.Main.Missing Mandatory parameter`, `Argu.Tests.Main.Should fail when Usage, Mandatory and raiseOnUsage = true`, and 7 more

```diff
                 match aI.CustomAssignmentSeparator.Value with
                 | Some {Separator = sep} -> yield sprintf "[%s<%s>]" sep parser.Description
                 | None -> yield sprintf " [<%s>]" parser.Description
 
             | SubCommand (label = None) -> yield " <options>"
             | SubCommand (label = Some label) -> yield sprintf " <%s>" label
-            | ListParam (_,parser) -> yield sprintf " [<%s>...]" parser.Description
+            | ListParam (_,parser) -> yield sprintf "%s" parser.Description
             | NullarySubCommand -> ()
 
             if not aI.IsMandatory then yield ']'
         }
 
         let formatCase = format() |> StringExpr.build
```

- **Verdict:** Real gap
- **Evidence:** `PrintUsage`'s syntax line shows `[--values [<int>...]]` for `Values of int list`; with the mutant, `[--valuesint]`.

## 7. #564 `src/Argu/UnParsers.fs:116:31`

- **Change:** Format, `"<%s>"` → `"%s"`
- **In:** `formatMainCommand`
- **Ran:** 4 tests, 0 failed
- **Tests that reach it:** Argu.Tests, 4: `Argu.Tests.Main.Main command parsing should fail on missing parameters`, `Argu.Tests.Main.Main command parsing should not permit interstitial arguments`, `Argu.Tests.PrimitiveTests.First Parameter not placed at beginning`, `Argu.Tests.PrimitiveTests.Help String`

```diff
         let formatMainCommand() = stringExpr {
             yield ' '
             if not mc.IsMandatory then yield '['
             match mc.ParameterInfo.Value with
             | Primitives parsers ->
                 assert(parsers.Length > 0)
-                yield sprintf "<%s>" parsers[0].Description
+                yield sprintf "%s" parsers[0].Description
                 for i = 1 to parsers.Length - 1 do
                     yield sprintf " <%s>" parsers[i].Description
 
             | ListParam(_, parser) ->
                 yield sprintf "<%s>..." parser.Description
 
```

- **Verdict:** Real gap
- **Evidence:** `PrintUsage`'s syntax line shows `[<path>]` for `[<MainCommand>] File of path: string`; with the mutant, `[path]`.

## 8. #594 `src/Argu/UnParsers.fs:164:51`

- **Change:** Format, `"[%s<%s>]"` → `"%s%s"`
- **In:** `mkArgUsage`
- **Ran:** 13 tests, 0 failed
- **Tests that reach it:** Argu.Tests, 13: `Argu.Tests.Main.Enumeration parameter should fail on unsupported values`, `Argu.Tests.Main.F# Enumeration parameter should fail on unsupported values`, `Argu.Tests.Main.Fail on misplaced First parameter`, `Argu.Tests.Main.Fail on misplaced Last parameter`, `Argu.Tests.Main.First Parameter not placed at beginning`, `Argu.Tests.Main.Help String`, `Argu.Tests.Main.Missing Mandatory parameter`, `Argu.Tests.Main.Should fail when Usage, Mandatory and raiseOnUsage = true`, and 5 more

```diff
                 yield sprintf " <%s>" p.Description
 
         if aI.IsRest then yield "..."
 
     | OptionalParam (_,parser) ->
         match aI.CustomAssignmentSeparator.Value with
-        | Some {Separator = sep} -> yield sprintf "[%s<%s>]" sep parser.Description
+        | Some {Separator = sep} -> yield sprintf "%s%s" sep parser.Description
         | None -> yield sprintf " [<%s>]" parser.Description
 
     | ListParam (_,parser) when aI.IsMainCommand ->
         yield sprintf "<%s>..." parser.Description
 
     | ListParam (_,parser) ->
```

- **Verdict:** Real gap
- **Evidence:** `PrintUsage`'s line for `[<EqualsAssignment>] Level of int option` shows `--level[=<int>]`; with the mutant, `--level=int`.

## 9. #686 `src/Argu/Utils.fs:118:76`

- **Change:** Numeric, `200` → `201`
- **In:** `originalExprExcerpt`
- **Ran:** 1 tests, 0 failed
- **Tests that reach it:** Argu.Tests, 1: `Argu.Tests.Main.Fail on malformed case constructors`

```diff
     | null -> AppDomain.CurrentDomain.FriendlyName
     | a -> a.GetName().Name
 
 /// recognize exprs that strictly contain DU constructors
 /// e.g. <@ Case @> is valid but <@ fun x y -> Case y x @> is invalid
 let expr2Uci (e : Expr) =
-    let originalExprExcerpt () = sprintf "%A" e |> String.trimWithEllipsis 200
+    let originalExprExcerpt () = sprintf "%A" e |> String.trimWithEllipsis 201
     let (|Vars|_|) (exprs : Expr list) =
         let vars = exprs |> List.choose (|Var|_|)
         if vars.Length = exprs.Length then Some vars
         else None
 
     let rec aux (tupledArg : Var option) vars (e : Expr) =
```

- **Verdict:** Real gap
- **Evidence:** `Contains` with a query that isn't a union constructor, whose text is longer than 200 characters, fails with an excerpt cut at 200 characters; with the mutant, at 201 (one more `x` before the ellipsis).

## 10. #701 `src/Argu/Utils.fs:138:36`

- **Change:** Numeric, `0` → `1`
- **In:** `invalidChars`
- **Ran:** fresh process: reached from once-per-process code; 141 tests, 0 failed
- **Tests that reach it:** Argu.Tests, 141: `Argu.Tests.CoverageTests.AppSettings: dictionary reader returns parsed value`, `Argu.Tests.CoverageTests.AppSettings: ignoreMissing=true skips mandatory check`, `Argu.Tests.CoverageTests.AppSettings: invalid type-parse raises with key in message`, `Argu.Tests.CoverageTests.AppSettings: missing mandatory key raises`, `Argu.Tests.CoverageTests.AppSettings: null or empty value is treated as absent`, `Argu.Tests.CoverageTests.Deep subcommand: mandatory at level 3 missing surfaces in error`, `Argu.Tests.CoverageTests.Deep subcommand: providing the leaf mandatory parses cleanly`, `Argu.Tests.CoverageTests.ErrorCode.CommandLine: missing argument value message`, and 133 more

```diff
 
     aux None [] e
 
 //let private whitespaceRegex = new Regex(@"\s", RegexOptions.Compiled)
 
 /// these chars can't be roundtripped through a cmd-line -> should fail with an exception
-let private invalidChars = [| char 0 |]
+let private invalidChars = [| char 1 |]
 /// these chars require quoting or escaping
 let private peskyChars = [| '"' ; '\t' ; ' ' ; '\\' |]
 
 let private doesStringContain chars (s:string) =
     s |> Seq.exists (fun c -> chars |> Seq.exists (fun cc -> cc = c))
 
```

- **Verdict:** Real gap
- **Evidence:** `PrintCommandLineArgumentsFlat` of a string with the character 0 fails with `The string can not be roundtripped.`, and prints one with the character 1; with the mutant, the reverse.

## Top-up for M6 D3

The draw above, 10 survivors a repository from all the new mutators together, sampled some mutators too thinly to
judge D3 by: across the four repositories, Empty 1, StringMethod 0, OperatorValue 0 and List 4. So, by the owner's choice
of 2026-12-21, each of these was topped up to 10 sampled survivors across the four (all of them where there are fewer),
drawn the same way (`sample-survivors.fsx`, seed 1) from that mutator's survivors less those already audited, and shared
between the repositories in proportion to their survivors.

- **Drawn here:** Empty 5 of 5 (ids 190 370 454 476 678); StringMethod 2 of 5 (ids 267 266)
- **Result:** 6 real gaps, 1 equivalent, no tool errors
- **Probe:** `probe.fsx`, as above

## 11. #190 `src/Argu/Parsers/Cli.fs:294:33`

- **Change:** Empty, `args` → `[]`
- **In:** `gather`
- **Ran:** 2 tests, 0 failed
- **Tests that reach it:** Argu.Tests, 2: `Argu.Tests.Main.Ignore Unrecognized parameters`, `Argu.Tests.Main.Unrecognized CLI params`

```diff
                                 gather false (token :: args)
                             elif isFirst then
                                 match argInfo.UnrecognizedGatherParam.Value with
                                 | Some ugp -> aggregator.AppendResult ugp token [|token|]
                                 | None when state.IgnoreUnrecognizedArgs -> aggregator.AppendUnrecognized token
                                 | None -> error argInfo ErrorCode.CommandLine "unrecognized argument: '%s'." token
-                                args
+                                []
                             else args
                         | CliParam _ ->
                             // If the main type is string, then the gathered arguments here might not be main commands.
                             // Can detect this by observing a subsequent argument that IS recognized
                             if mcp.IsLast && state.IgnoreUnrecognizedArgs
                             then List.iter aggregator.AppendUnrecognized args; []
```

- **Verdict:** Equivalent
- **Evidence:** `args` in that branch is always empty: the branch runs only when `isFirst` is true, and `gather` is called with `isFirst` true once, as `gather true []` (`Cli.fs:304`); every recursive call passes false.

## 12. #370 `src/Argu/PreCompute.fs:307:23`

- **Change:** Empty, `name` → `""`
- **In:** `mainCommandName`
- **Ran:** fresh process: reached from once-per-process code; 141 tests, 0 failed
- **Tests that reach it:** Argu.Tests, 141: `Argu.Tests.CoverageTests.AppSettings: dictionary reader returns parsed value`, `Argu.Tests.CoverageTests.AppSettings: ignoreMissing=true skips mandatory check`, `Argu.Tests.CoverageTests.AppSettings: invalid type-parse raises with key in message`, `Argu.Tests.CoverageTests.AppSettings: missing mandatory key raises`, `Argu.Tests.CoverageTests.AppSettings: null or empty value is treated as absent`, `Argu.Tests.CoverageTests.Deep subcommand: mandatory at level 3 missing surfaces in error`, `Argu.Tests.CoverageTests.Deep subcommand: providing the leaf mandatory parses cleanly`, `Argu.Tests.CoverageTests.ErrorCode.CommandLine: missing argument value message`, and 133 more

```diff
         | None -> None
         | Some _ when isNoCommandLine -> arguExn "parameter '%O' contains conflicting attributes 'MainCommand' and 'NoCommandLine'." uci
         | Some _ when types.Length = 0 -> arguExn "parameter '%O' contains MainCommand attribute but has unsupported arity 0." uci
         | Some attr ->
             match attr.ArgumentName with
             | null -> generateCommandName uci
-            | name -> name
+            | name -> ""
             |> Some)
 
     let isMainCommand = lazy(Option.isSome mainCommandName.Value)
 
     let cliPosition = lazy(
         match tryGetAttribute<CliPositionAttribute> attrs with
```

- **Verdict:** Real gap
- **Evidence:** `PrintUsage` for `[<MainCommand("FILES")>] Files of path: string list` heads the main command's section `FILES:`; with the mutant, `:`.

## 13. #454 `src/Argu/PreCompute.fs:488:50`

- **Change:** Empty, `name` → `""`
- **In:** `defaultName`
- **Ran:** fresh process: reached from once-per-process code; 141 tests, 0 failed
- **Tests that reach it:** Argu.Tests, 141: `Argu.Tests.CoverageTests.AppSettings: dictionary reader returns parsed value`, `Argu.Tests.CoverageTests.AppSettings: ignoreMissing=true skips mandatory check`, `Argu.Tests.CoverageTests.AppSettings: invalid type-parse raises with key in message`, `Argu.Tests.CoverageTests.AppSettings: missing mandatory key raises`, `Argu.Tests.CoverageTests.AppSettings: null or empty value is treated as absent`, `Argu.Tests.CoverageTests.Deep subcommand: mandatory at level 3 missing surfaces in error`, `Argu.Tests.CoverageTests.Deep subcommand: providing the leaf mandatory parses cleanly`, `Argu.Tests.CoverageTests.ErrorCode.CommandLine: missing argument value message`, and 133 more

```diff
         match commandLineArgs with
         | h :: _ -> h
         | [] when isMainCommand.Value ->
             match parsers.Value with
             | Primitives ps ->
                 let name = ps |> Seq.map (fun p -> "<" + p.Description + ">" ) |> String.concat " "
-                if isRest then name + "..." else name
+                if isRest then name + "..." else ""
             | ListParam(_,p) -> "<" + p.Description + ">..."
             | _ -> arguExn "internal error in argu parser representation %O." uci
         | _ when Option.isSome appSettingsName -> appSettingsName.Value
         | _ -> arguExn "parameter '%O' needs to have at least one parse source." uci
 
     let fieldReader = lazy Helpers.fieldReader uci
```

- **Verdict:** Real gap
- **Evidence:** Parsing no arguments for `[<MainCommand; Mandatory>] Target of path: string` fails with `missing parameter '<path>'.`; with the mutant, `missing parameter ''.`.

## 14. #476 `src/Argu/PreCompute.fs:569:27`

- **Change:** Empty, `defaultHelpDescription` → `""`
- **In:** `description`
- **Ran:** fresh process: reached from once-per-process code; 141 tests, 0 failed
- **Tests that reach it:** Argu.Tests, 141: `Argu.Tests.CoverageTests.AppSettings: dictionary reader returns parsed value`, `Argu.Tests.CoverageTests.AppSettings: ignoreMissing=true skips mandatory check`, `Argu.Tests.CoverageTests.AppSettings: invalid type-parse raises with key in message`, `Argu.Tests.CoverageTests.AppSettings: missing mandatory key raises`, `Argu.Tests.CoverageTests.AppSettings: null or empty value is treated as absent`, `Argu.Tests.CoverageTests.Deep subcommand: mandatory at level 3 missing surfaces in error`, `Argu.Tests.CoverageTests.Deep subcommand: providing the leaf mandatory parses cleanly`, `Argu.Tests.CoverageTests.ErrorCode.CommandLine: missing argument value message`, and 133 more

```diff
                 | Some hf ->
                     for f in hf.Names do validateCliParam f
                     Array.toList hf.Names
 
             let description =
                 match t.TryGetAttribute<HelpDescriptionAttribute> () with
-                | None -> defaultHelpDescription
+                | None -> ""
                 | Some attr -> attr.Description
 
             { Flags = helpSwitches ; Description = description }
 
     // Children need access to parent levels, but parent levels can't be created until child layers visited ...
     let mutable current : UnionArgInfo option = None
```

- **Verdict:** Real gap
- **Evidence:** `PrintUsage` describes `--help` as `display this list of options.`; with the mutant, it gives no description.

## 15. #678 `src/Argu/Utils.fs:39:98`

- **Change:** Empty, `s` → `""`
- **In:** `trimWithEllipsis`
- **Ran:** 1 tests, 0 failed
- **Tests that reach it:** Argu.Tests, 1: `Argu.Tests.Main.Fail on malformed case constructors`

```diff
 
         l.ToArray(), r.ToArray()
 
 [<RequireQualifiedAccess>]
 module String =
     let inline mkWhiteSpace (length : int) = String(' ', length)
-    let trimWithEllipsis len (s: string) = if s.Length > len then s.Substring(0, len) + "…" else s
+    let trimWithEllipsis len (s: string) = if s.Length > len then s.Substring(0, len) + "…" else ""
 
 [<AbstractClass>]
 type Existential internal () =
     static let genTy = typedefof<Existential<_>>
     abstract Type : Type
     abstract Accept : IFunc<'R> -> 'R
```

- **Verdict:** Real gap
- **Evidence:** `Contains` with a short query that isn't a union constructor fails with a message ending in the query's text (`Got: Lambda (s, NewUnionCase (Name, ...))`); with the mutant, with nothing after `Got:`.

## 16. #267 `src/Argu/PreCompute.fs:55:5`

- **Change:** StringMethod, `uci.Name.ToUpperInvariant()` → `uci.Name`
- **In:** `generateCommandName`
- **Ran:** fresh process: reached from once-per-process code; 141 tests, 0 failed
- **Tests that reach it:** Argu.Tests, 141: `Argu.Tests.CoverageTests.AppSettings: dictionary reader returns parsed value`, `Argu.Tests.CoverageTests.AppSettings: ignoreMissing=true skips mandatory check`, `Argu.Tests.CoverageTests.AppSettings: invalid type-parse raises with key in message`, `Argu.Tests.CoverageTests.AppSettings: missing mandatory key raises`, `Argu.Tests.CoverageTests.AppSettings: null or empty value is treated as absent`, `Argu.Tests.CoverageTests.Deep subcommand: mandatory at level 3 missing surfaces in error`, `Argu.Tests.CoverageTests.Deep subcommand: providing the leaf mandatory parses cleanly`, `Argu.Tests.CoverageTests.ErrorCode.CommandLine: missing argument value message`, and 133 more

```diff
 /// construct an App.Config param from UCI name
 let generateAppSettingsName (uci : UnionCaseInfo) =
     uci.Name.ToLowerInvariant().Replace('_',' ')
 
 /// construct a command identifier from UCI name
 let generateCommandName (uci : UnionCaseInfo) =
-    uci.Name.ToUpperInvariant().Replace('_', ' ')
+    uci.Name.Replace('_', ' ')
 
 let private defaultLabelRegex = lazy Regex(@"^Item[0-9]*$", RegexOptions.Compiled)
 /// Generates an argument label name from given PropertyInfo
 let tryExtractUnionParameterLabel (p : PropertyInfo) =
     if defaultLabelRegex.Value.IsMatch p.Name then None
     else Some(p.Name.Replace('_',' '))
```

- **Verdict:** Real gap
- **Evidence:** `PrintUsage` heads the section of `[<MainCommand>] File of path: string` `FILE:`; with the mutant, `File:`.

## 17. #266 `src/Argu/PreCompute.fs:55:5`

- **Change:** StringMethod, `uci.Name.ToUpperInvariant()` → `uci.Name.ToLowerInvariant()`
- **In:** `generateCommandName`
- **Ran:** fresh process: reached from once-per-process code; 141 tests, 0 failed
- **Tests that reach it:** Argu.Tests, 141: `Argu.Tests.CoverageTests.AppSettings: dictionary reader returns parsed value`, `Argu.Tests.CoverageTests.AppSettings: ignoreMissing=true skips mandatory check`, `Argu.Tests.CoverageTests.AppSettings: invalid type-parse raises with key in message`, `Argu.Tests.CoverageTests.AppSettings: missing mandatory key raises`, `Argu.Tests.CoverageTests.AppSettings: null or empty value is treated as absent`, `Argu.Tests.CoverageTests.Deep subcommand: mandatory at level 3 missing surfaces in error`, `Argu.Tests.CoverageTests.Deep subcommand: providing the leaf mandatory parses cleanly`, `Argu.Tests.CoverageTests.ErrorCode.CommandLine: missing argument value message`, and 133 more

```diff
 /// construct an App.Config param from UCI name
 let generateAppSettingsName (uci : UnionCaseInfo) =
     uci.Name.ToLowerInvariant().Replace('_',' ')
 
 /// construct a command identifier from UCI name
 let generateCommandName (uci : UnionCaseInfo) =
-    uci.Name.ToUpperInvariant().Replace('_', ' ')
+    uci.Name.ToLowerInvariant().Replace('_', ' ')
 
 let private defaultLabelRegex = lazy Regex(@"^Item[0-9]*$", RegexOptions.Compiled)
 /// Generates an argument label name from given PropertyInfo
 let tryExtractUnionParameterLabel (p : PropertyInfo) =
     if defaultLabelRegex.Value.IsMatch p.Name then None
     else Some(p.Name.Replace('_',' '))
```

- **Verdict:** Real gap
- **Evidence:** `PrintUsage` heads the section of `[<MainCommand>] File of path: string` `FILE:`; with the mutant, `file:`.
