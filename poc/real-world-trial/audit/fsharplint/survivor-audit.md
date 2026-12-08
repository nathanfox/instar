# Survivor audit: FSharpLint

- **Sample:** 20 of the 171 survivors of the merged Console.Tests and FunctionalTest runs
  (`results/fsharplint/merged-console-functional`), drawn by `summarise.fsx` with `Random(1)`
- **Whole-suite check first:** those two runs each sampled 150 mutants, and Core.Tests (the 1,023-test suite) was
  stopped after 29. So a "survivor" had only survived the project that ran it: 151 of the 171 are also covered by
  Core.Tests. All 20 were rerun through all three test projects (`results/fsharplint/20261208-123533`, host option
  `--ids`).
- **Method for the rest:** [`probe.fsx`](probe.fsx) calls the *instrumented* `FSharpLint.Core` from the trial build,
  through the public lint API and the test project's own `TestAstNodeRuleBase`, once with no mutant and once with
  `INSTAR_ACTIVE=<id>` ([`../run-probe.sh`](../run-probe.sh)). Raw output: [`probe-output.txt`](probe-output.txt).

## Result

| Verdict | Count | Mutants |
|---|---|---|
| Not a survivor: detected by the whole suite | 9 | #290, #346, #434, #443, #580, #625, #1825, #1983 (Killed); #997 (Timeout) |
| Real test gap | 9 | #359, #415, #678, #685, #1213, #1215, #1223, #1955, #2112 |
| Equivalent | 2 | #72, #1231 |
| Tool error | 0 | |

The 9 detected ones were killed by Core.Tests (all 8 Killed) and, for #290, #443 and #1983, also by FunctionalTest or
Console.Tests. Sampling per test project, then merging, overstates survivors: per-project sampling is only sound if
every project that covers a mutant runs it. #997 (a rule name emptied) timed out in a 26-test selected run in
Core.Tests; that counts as detected, but wasn't investigated.

## Real test gaps (9)

| # | Site | Mutant | Observable difference (probe) |
|---|---|---|---|
| 359 | `AstInfo.fs:63` | `"op_LessThan"` → `""` in the operator table | `AstInfo.isOperator "op_LessThan"` is `false` |
| 415 | `AstInfo.fs:134` | `StartsWith "op_" && Length > 3` → `\|\|` | `isOperator "xyzPlus"`, `"abcLess"` and `"op_"` become `true` |
| 678 | `FavourAsKeyword.fs:54` | rule name `"FavourAsKeyword"` → `""` | The warning's `RuleName` is empty |
| 685 | `FavourIgnoreOverLetWild.fs:50` | rule name → `""` | Same for FavourIgnoreOverLetWild |
| 1213 | `NoMutatorFunctions.fs:23` | suggested replacement `"Array.sortBy"` → `""` | "Consider using '' instead of mutator function 'Array.sortInPlaceBy'" |
| 1215 | `NoMutatorFunctions.fs:24` | `Some "Array.sortWith"` → `None` | The replacement suggestion for `Array.sortInPlaceWith` disappears |
| 1223 | `NoMutatorFunctions.fs:29` | `Array.blit`: `None` → `Some null` | "Consider using '' instead of mutator function 'Array.blit'" |
| 1955 | `HintsHelper.fs:64` | `index + node.NumberOfChildren + 1` → `-` (a repeated hint variable that matched) | With hint `a + a + b`, `(g 1) + (g 1) + (h 2)` is reported twice; with `max a a + b` or `List.map a (List.map a b)` and a compound repeated argument the hint is missed or duplicated. Tests only use repeated variables bound to single identifiers, or at the end of a hint |
| 2112 | `NoAsyncRunSynchronouslyInLibrary.fs:37` | `"TestMethod"` → `""` | A member marked only `[<TestMethod>]` (no `[<TestClass>]`) is no longer treated as test code, so `Async.RunSynchronously` in it is flagged. The MSTest test always has both attributes |

The rule-name and message gaps (#678, #685, #1213, #1223) are what tests on rule *behaviour* miss: they check that a
warning exists and where, rarely its text or rule name.

## Equivalent (2)

| # | Site | Mutant | Why no test can kill it |
|---|---|---|---|
| 72 | `Configuration.fs:49` | `BindingFlags.Instance \|\|\| Public` → `&&&` (= 0) | `Activator.CreateInstance` falls back to `Instance \| Public` when no lookup flags are given ([`activator-flags.fsx`](activator-flags.fsx), [output](activator-flags-output.txt)). A runtime behaviour, not something FSharpLint states |
| 1231 | `NoMutatorFunctions.fs:36` | `Dictionary.*` entry: `None` → `Some null` | The value is a replacement suggestion, used only when a source identifier equals the key. No identifier can be `System.Collections.Generic.Dictionary.*`; wildcard keys are only used, by key, for the type check |
