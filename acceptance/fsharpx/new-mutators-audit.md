# New mutators' survivor audit: FSharpx.Collections

- **Run:** `.vm-runs/reference-20261220-172634/results/fsharpx-estimate-first/runs/20261220-230031/mutation-report.json` (M6 reference session, 2026-12-20; not in git)
- **Sample:** 10 of the new mutators' 81 survivors (`--only new-mutants.tsv`), drawn by `acceptance/sample-survivors.fsx` with seed 1
- **Ids:** 2851 3031 305 386 1094 1291 1346 1523 1881 1938
- **Result:** 9 real gaps, 1 equivalent, no tool errors
- **By mutator:** Numeric 9 sampled, 1 equivalent; List 1 sampled, none equivalent
- **Probe:** `probe-new-mutators.fsx` (FSharpx.Collections.Experimental.Tests, whose build holds both libraries), run 2026-12-21 on a laptop rebuild of the run's instrumented build: the same commit, SDK and Instar (0.1.0-alpha.146, 0996975), with all 4,396 mutants at the same ids as in the run's report
- **Hash seeds:** #386 and #1523 change only the seed of a hash code. Equal collections still get equal hash codes, so only a test that pins a hash code's value kills them. They're real gaps by this audit's rule, as the public API gives a different result, but a weak kind; counted as equivalent, Numeric would have 3 of 9.

Each survivor gets one verdict:

- **Real gap:** a test could kill it. Shown by a probe through the public API: the same calls, with and without the
  mutant, give different results (`acceptance/run-probe.sh`, on the run's own instrumented build).
- **Equivalent:** no test can. Argued from the code, naming what makes it so; a probe that shows no difference
  isn't an argument.
- **Tool error:** the tests do kill it, or the mutant isn't the change reported. Each is a bug to fix before the
  run can be a reference.

## 1. #2851 `src/FSharpx.Collections.Experimental/BinaryRandomAccessList.fs:144:30`

- **Change:** List, `Zero :: BinaryRandomAccessList.update i y ts` → `BinaryRandomAccessList.update i y ts`
- **In:** `tryUpdate`
- **Ran:** tests/FSharpx.Collections.Experimental.Tests/FSharpx.Collections.Experimental.Tests.fsproj: 5 tests, 0 failed
- **Tests that reach it:** FSharpx.Collections.Experimental.Tests, 5: `Experimental BinaryRandomAccessList.BinaryRandomAccessList.tryUpdate BinaryRandomAccessList.length 10`, `Experimental BinaryRandomAccessList.BinaryRandomAccessList.tryUpdate BinaryRandomAccessList.length 2`, `Experimental BinaryRandomAccessList.BinaryRandomAccessList.tryUpdate BinaryRandomAccessList.length 4`, `Experimental BinaryRandomAccessList.BinaryRandomAccessList.tryUpdate BinaryRandomAccessList.length 6`, `Experimental BinaryRandomAccessList.BinaryRandomAccessList.tryUpdate BinaryRandomAccessList.length 8`

```diff
             else
                 (One t) :: BinaryRandomAccessList.update (i - size) y ts
 
     static member tryUpdate i y : list<TreeBRALDigit<'T>> -> list<TreeBRALDigit<'T>> option =
         function
         | [] -> None
-        | Zero :: ts -> Some(Zero :: BinaryRandomAccessList.update i y ts)
+        | Zero :: ts -> Some(BinaryRandomAccessList.update i y ts)
         | One t :: ts ->
             let size = BinaryRandomAccessList.size t
 
             if i < size then
                 let a = One <| BinaryRandomAccessList.updateTree(i, y, t)
                 Some(a :: ts)
```

- **Verdict:** Real gap
- **Evidence:** `BinaryRandomAccessList.tryUpdate` on a list of two elements returns `[0; 2]` (length 2) for index 0; with the mutant, an empty list of length 1, and consing onto it gives `[9]`.

## 2. #3031 `src/FSharpx.Collections.Experimental/BlockResizeArray.fs:129:34`

- **Change:** Numeric, `0` → `1`
- **In:** `Init`
- **Ran:** tests/FSharpx.Collections.Experimental.Tests/FSharpx.Collections.Experimental.Tests.fsproj: 11 tests, 0 failed
- **Tests that reach it:** FSharpx.Collections.Experimental.Tests, 11: `Experimental BlockResizeArray.filter function test`, `Experimental BlockResizeArray.find function test`, `Experimental BlockResizeArray.find performance`, `Experimental BlockResizeArray.fold function test`, `Experimental BlockResizeArray.fold performance`, `Experimental BlockResizeArray.init function test`, `Experimental BlockResizeArray.iter function test`, `Experimental BlockResizeArray.iter performance`, and 3 more

```diff
                 Array.init l (fun i ->
                     if i < blocksCount then
                         Array.init blockSize (fun j -> f(blockSize * i + j))
                     else
                         Array.zeroCreate<'T> blockSize)
 
-            if smallPartCount <> 0 then
+            if smallPartCount <> 1 then
                 for i in 0 .. smallPartCount - 1 do
                     newArr.[blocksCount].[i] <- f(blockSize * blocksCount + i)
 
             bra.SetArrays newArr
 
         bra.SetActive(blocksCount + 1)
```

- **Verdict:** Real gap
- **Evidence:** `BlockResizeArray.Init` of one block and one more element (131,073) with `fun i -> i + 1` has 131,073 as its last element; with the mutant, 0: the element after the last full block is never set.

## 3. #305 `src/FSharpx.Collections/Collections.fs:594:60`

- **Change:** Numeric, `1` → `2`
- **In:** `equalsWith`
- **Ran:** tests/FSharpx.Collections.Tests/FSharpx.Collections.Tests.fsproj: 1 tests, 0 failed
- **Tests that reach it:** FSharpx.Collections.Tests, 1: `ListExtensions.equalsWith returns false for unequal lists`

```diff
             (c1, cons y c2)
 
         List.foldBack (choice choice1 choice2) xs ([], [])
 
     /// Compares two lists for equality using the given comparison function, element by element.
     let inline equalsWith eq xs ys =
-        List.compareWith (fun x y -> if eq x y then 0 else 1) xs ys = 0
+        List.compareWith (fun x y -> if eq x y then 0 else 2) xs ys = 0
 
 /// Extensions for System.Collections.Generic.Dictionary.
 [<RequireQualifiedAccess>]
 module Dictionary =
     let tryFind key (d: IDictionary<_, _>) =
         match d.TryGetValue key with
```

- **Verdict:** Equivalent
- **Evidence:** `List.compareWith` returns the first non-zero result of the comparer, or a length comparison, and `equalsWith` only tests that result against 0. The comparer gives 0 when `eq` holds and 1, or with the mutant 2, when it doesn't, so the test against 0 has the same outcome.

## 4. #386 `src/FSharpx.Collections/Deque.fs:17:32`

- **Change:** Numeric, `1` → `2`
- **In:** `hash`
- **Ran:** tests/FSharpx.Collections.Tests/FSharpx.Collections.Tests.fsproj: 1 tests, 0 failed
- **Tests that reach it:** FSharpx.Collections.Tests, 1: `Deque.structural equality`

```diff
     member internal this.front = front
     member internal this.rBack = rBack
 
     override this.GetHashCode() =
         match hashCode with
         | None ->
-            let mutable hash = 1
+            let mutable hash = 2
 
             for x in this do
                 hash <- 31 * hash + Unchecked.hash x
 
             hashCode <- Some hash
             hash
```

- **Verdict:** Real gap
- **Evidence:** `Deque`'s hash codes for `[]`, `[1; 2]` and `[5; 2]` are 1, 994 and 1118; with the mutant, 2, 1955 and 2079. A hash seed only (see above).

## 5. #1094 `src/FSharpx.Collections/PersistentVector.fs:217:42`

- **Change:** Numeric, `0` → `1`
- **In:** `GetHashCode`
- **Ran:** tests/FSharpx.Collections.Tests/FSharpx.Collections.Tests.fsproj: 3 tests, 0 failed
- **Tests that reach it:** FSharpx.Collections.Tests, 3: `PersistentVector.vector with 3 elements can be compared`, `PersistentVector.vector with 3 elements can compute hashcodes`, `PersistentVector.windowSeq should keep every value from its original list`

```diff
 
     override this.GetHashCode() =
         match hashCode with
         | None ->
             let mutable hash = 1
 
-            for x in this.rangedIterator(0, count) do
+            for x in this.rangedIterator(1, count) do
                 hash <- 31 * hash + Unchecked.hash x
 
             hashCode <- Some hash
             hash
         | Some hash -> hash
 
```

- **Verdict:** Real gap
- **Evidence:** `PersistentVector`'s hash codes for `[1; 2]` and `[5; 2]` are 994 and 1118; with the mutant, both are 33, as the first element is left out.

## 6. #1291 `src/FSharpx.Collections/PersistentVector.fs:653:25`

- **Change:** Numeric, `0` → `1`
- **In:** `i`
- **Ran:** tests/FSharpx.Collections.Tests/FSharpx.Collections.Tests.fsproj: 3 tests, 0 failed
- **Tests that reach it:** FSharpx.Collections.Tests, 3: `PersistentVector.forall on empty returns true`, `PersistentVector.forall returns false when some element does not match`, `PersistentVector.forall returns true when all elements match`

```diff
         match tryFindIndex f vector with
         | Some i -> Some vector.[i]
         | None -> None
 
     let forall (f: 'T -> bool) (vector: PersistentVector<'T>) =
         let mutable allMatch = true
-        let mutable i = 0
+        let mutable i = 1
 
         while allMatch && i < vector.Length do
             if not(f vector.[i]) then
                 allMatch <- false
 
             i <- i + 1
```

- **Verdict:** Real gap
- **Evidence:** `PersistentVector.forall (fun x -> x > 1)` of `[1; 2; 3]` is false; with the mutant, true, as the first element is skipped.

## 7. #1346 `src/FSharpx.Collections/PriorityQueue.fs:99:32`

- **Change:** Numeric, `0` → `1`
- **In:** `ofSeq`
- **Ran:** tests/FSharpx.Collections.Tests/FSharpx.Collections.Tests.fsproj: 3 tests, 0 failed
- **Tests that reach it:** FSharpx.Collections.Tests, 3: `Heap property tests.choose all None returns empty heap`, `Heap property tests.filter empty heap returns empty heap`, `Heap.rev empty`

```diff
 
     static member internal ofSeq (isDescending: bool) (s: seq<'T>) : Heap<'T> =
         let arr = Array.ofSeq s
         let n = arr.Length
 
         if n = 0 then
-            Heap(isDescending, 0, E)
+            Heap(isDescending, 1, E)
         else
             // Bottom-up heap construction: start with n singleton heaps and repeatedly
             // merge adjacent pairs. This produces a balanced tree so that the first
             // Tail() call costs O(log n) rather than O(n) (which the previous sequential-
             // insert approach could incur on sorted input).
             let merge = Heap.mergeData isDescending
```

- **Verdict:** Real gap
- **Evidence:** `Heap.length (Heap.ofSeq false [])` is 0; with the mutant, 1.

## 8. #1523 `src/FSharpx.Collections/RandomAccessList.fs:191:32`

- **Change:** Numeric, `1` → `2`
- **In:** `hash`
- **Ran:** tests/FSharpx.Collections.Tests/FSharpx.Collections.Tests.fsproj: 2 tests, 0 failed
- **Tests that reach it:** FSharpx.Collections.Tests, 2: `RandomAccessList.RandomAccessList.windowSeq should keep every value from its original list`, `RandomAccessList.structural equality`

```diff
 
         ret.persistent()
 
     override this.GetHashCode() =
         match hashCode with
         | None ->
-            let mutable hash = 1
+            let mutable hash = 2
 
             for x in this.rangedIterator(0, count) do
                 hash <- 31 * hash + Unchecked.hash x
 
             hashCode <- Some hash
             hash
```

- **Verdict:** Real gap
- **Evidence:** `RandomAccessList`'s hash codes for `[]`, `[1; 2]` and `[5; 2]` are 1, 994 and 1118; with the mutant, 2, 1955 and 2079. A hash seed only (see above).

## 9. #1881 `src/FSharpx.Collections/ResizeArray.fs:341:28`

- **Change:** Numeric, `0` → `1`
- **In:** `reduce`
- **Ran:** tests/FSharpx.Collections.Tests/FSharpx.Collections.Tests.fsproj: 1 tests, 0 failed
- **Tests that reach it:** FSharpx.Collections.Tests, 1: `ResizeArray.ra_reduce_left`

```diff
     let reduce f (arr: ResizeArray<_>) =
         let arrn = length arr
 
         if arrn = 0 then
             invalidArg "arr" "the input array may not be empty"
         else
-            foldSub f arr.[0] arr 1 (arrn - 1)
+            foldSub f arr.[1] arr 1 (arrn - 1)
 
     let reduceBack f (arr: ResizeArray<_>) =
         let arrn = length arr
 
         if arrn = 0 then
             invalidArg "arr" "the input array may not be empty"
```

- **Verdict:** Real gap
- **Evidence:** `ResizeArray.reduce (+)` of `[1]` is 1 and of `[1; 2; 3]` is 6; with the mutant, `ArgumentOutOfRangeException` and 7.

## 10. #1938 `src/FSharpx.Collections/ResizeArray.fs:451:12`

- **Change:** Numeric, `0` → `1`
- **In:** `tryFindIndex`
- **Ran:** tests/FSharpx.Collections.Tests/FSharpx.Collections.Tests.fsproj: 2 tests, 0 failed
- **Tests that reach it:** FSharpx.Collections.Tests, 2: `ResizeArray.ra_tryfind_index`, `ResizeArray.ra_tryfind_index_b`

```diff
     let tryFindIndex f (arr: ResizeArray<'T>) =
         let rec go n =
             if n >= length arr then None
             elif f arr.[n] then Some n
             else go(n + 1)
 
-        go 0
+        go 1
 
     let tryFindIndexi f (arr: ResizeArray<'T>) =
         let rec go n =
             if n >= length arr then None
             elif f n arr.[n] then Some n
             else go(n + 1)
```

- **Verdict:** Real gap
- **Evidence:** `ResizeArray.tryFindIndex ((=) 1)` of `[1; 2]` is `Some 0`; with the mutant, `None`, as the search starts at index 1.

## Top-up for M6 D3

The draw above, 10 survivors a repository from all the new mutators together, sampled some mutators too thinly to
judge D3 by: across the four repositories, Empty 1, StringMethod 0, OperatorValue 0 and List 4. So, by the owner's choice
of 2026-12-21, each of these was topped up to 10 sampled survivors across the four (all of them where there are fewer),
drawn the same way (`sample-survivors.fsx`, seed 1) from that mutator's survivors less those already audited, and shared
between the repositories in proportion to their survivors.

- **Drawn here:** List 1 of 4 (id 2589)
- **Result:** 1 real gap, none equivalent, no tool errors
- **Probe:** `probe-new-mutators.fsx`, as above

## 11. #2589 `src/FSharpx.Collections.Experimental/BatchedDeque.fs:78:37`

- **Change:** List, `e :: reartop` → `reartop`
- **In:** `TryGetInit`
- **Ran:** tests/FSharpx.Collections.Experimental.Tests/FSharpx.Collections.Experimental.Tests.fsproj: 1 tests, 0 failed
- **Tests that reach it:** FSharpx.Collections.Experimental.Tests, 1: `Experimental BatchDeque.BatchedDeque.tryGetInit on q`

```diff
         | _, x :: xs -> Some(BatchedDeque(front, xs))
         | _, [] -> //splits front in two, favoring frontbot for odd length
             let _, fronttop, frontbot =
                 List.fold
                     (fun (i, reartop, rearbot) e ->
                         if i < front.Length / 2 then
-                            (i + 1, e :: reartop, rearbot)
+                            (i + 1, reartop, rearbot)
                         else
                             (i + 1, reartop, e :: rearbot))
                     (0, [], [])
                     front
 
             let front', rear' = fronttop |> List.rev, frontbot
```

- **Verdict:** Real gap
- **Evidence:** `BatchedDeque.tryGetInit` of `BatchedDeque.ofList [1..4]` is `Some [1; 2; 3]`; with the mutant, `Some [3]`, as the front half's elements are dropped.
