# New mutators' survivor audit: FsToolkit.ErrorHandling

- **Run:** `.vm-runs/reference-20261220-172634/results/fstoolkit-estimate-first/runs/20261220-223650/mutation-report.json` (M6 reference session, 2026-12-20; not in git)
- **Sample:** all 3 of the new mutators' survivors (`--only new-mutants.tsv`), drawn by `acceptance/sample-survivors.fsx` with seed 1
- **Ids:** 2 17 397
- **Result:** 3 real gaps, none equivalent, no tool errors
- **By mutator:** Numeric 3 sampled, none equivalent
- **Probe:** `probe.fsx` (FsToolkit.ErrorHandling.Tests), run 2026-12-21 on a laptop rebuild of the run's instrumented build: the same commit, SDK and Instar (0.1.0-alpha.146, 0996975), with all 703 mutants at the same ids as in the run's report

Each survivor gets one verdict:

- **Real gap:** a test could kill it. Shown by a probe through the public API: the same calls, with and without the
  mutant, give different results (`acceptance/run-probe.sh`, on the run's own instrumented build).
- **Equivalent:** no test can. Argued from the code, naming what makes it so; a probe that shows no difference
  isn't an argument.
- **Tool error:** the tests do kill it, or the mutant isn't the change reported. Each is a bug to fix before the
  run can be a reference.

## 1. #2 `src/FsToolkit.ErrorHandling/Array.fs:11:24`

- **Change:** Numeric, `0` → `1`
- **In:** `traverseResultM`
- **Ran:** tests/FsToolkit.ErrorHandling.Tests/FsToolkit.ErrorHandling.Tests.fsproj: 5 tests, 0 failed
- **Tests that reach it:** FsToolkit.ErrorHandling.Tests, 5: `All Tests.Array Tests.Array.sequenceResultM Tests.sequenceResultM with few invalid data`, `All Tests.Array Tests.Array.sequenceResultM Tests.traverseResult with an array of valid data`, `All Tests.Array Tests.Array.traverseResultM Tests.traverseResult with an array of valid data`, `All Tests.Array Tests.Array.traverseResultM Tests.traverseResultM with few invalid data`, `All Tests.Array Tests.Array.traverseResultM Tests.traverseResultM with few invalid data should exit early`

```diff
 [<RequireQualifiedAccess>]
 module Array =
     let inline traverseResultM
         ([<InlineIfLambda>] f: 'okInput -> Result<'okOutput, 'error>)
         (xs: 'okInput[])
         =
-        if xs.Length = 0 then
+        if xs.Length = 1 then
             Ok Array.empty
         else
             let oks = ResizeArray<'okOutput>(xs.Length)
             let mutable error: 'error voption = ValueNone
             let mutable index = 0
 
```

- **Verdict:** Real gap
- **Evidence:** `Array.traverseResultM` of a one-element array returns `Ok [|10|]`; with the mutant, `Ok [||]`.

## 2. #17 `src/FsToolkit.ErrorHandling/Array.fs:60:24`

- **Change:** Numeric, `0` → `1`
- **In:** `traverseResultA`
- **Ran:** tests/FsToolkit.ErrorHandling.Tests/FsToolkit.ErrorHandling.Tests.fsproj: 4 tests, 0 failed
- **Tests that reach it:** FsToolkit.ErrorHandling.Tests, 4: `All Tests.Array Tests.Array.sequenceResultA Tests.sequenceResultM with few invalid data`, `All Tests.Array Tests.Array.sequenceResultA Tests.traverseResult with an array of valid data`, `All Tests.Array Tests.Array.traverseResultA Tests.traverseResultA with an array of valid data`, `All Tests.Array Tests.Array.traverseResultA Tests.traverseResultA with few invalid data`

```diff
     let sequenceAsyncResultM xs = traverseAsyncResultM id xs
 
     let inline traverseResultA
         ([<InlineIfLambda>] f: 'okInput -> Result<'okOutput, 'error>)
         (xs: 'okInput[])
         =
-        if xs.Length = 0 then
+        if xs.Length = 1 then
             Ok Array.empty
         else
             let oks = ResizeArray<'okOutput>(xs.Length)
 #if FABLE_COMPILER
             let mutable errors: ResizeArray<'error> voption = ValueNone
 #else
```

- **Verdict:** Real gap
- **Evidence:** `Array.traverseResultA` of a one-element array returns `Ok [|10|]`; with the mutant, `Ok [||]`.

## 3. #397 `src/FsToolkit.ErrorHandling/Task.FSharpCore11.fs:298:33`

- **Change:** Numeric, `1` → `2`
- **In:** `parallelLimit`
- **Ran:** tests/FsToolkit.ErrorHandling.Tests/FsToolkit.ErrorHandling.Tests.fsproj: 1 tests, 0 failed
- **Tests that reach it:** FsToolkit.ErrorHandling.Tests, 1: `All Tests.FSharp.Core 11 shim behavior.Task.parallelLimit and Task.parallelDoLimit.parallelLimit 2 keeps two factories running`

```diff
             // materialize first so exceptions from enumeration can't trigger ObjectDisposedException
             // from started children touching semaphore or innerCts
             match Seq.toArray computations with
             | [||] -> result [||]
             | req when
                 maxDegreeOfParallelism = 1
-                || req.Length = 1
+                || req.Length = 2
                 ->
                 sequential ct req
             | req ->
                 task {
                     let mutable pos = -1
                     let res = Array.zeroCreate<'T> req.Length
```

- **Verdict:** Real gap
- **Evidence:** `Task.parallelLimit 4` gives a single computation the outer token (`CancellationToken.None`, which can't be canceled) and each of two computations a linked token, as its documentation says; with the mutant, the reverse: one computation gets a linked token and two get the outer token, run one after another.
