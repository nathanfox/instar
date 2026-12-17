# Survivor audit: FSharpx.Collections

- **Run:** `.vm-runs/20261217-120304/results/fsharpx-estimate-first/runs/20261217-140833/mutation-report.json` (VM session 15, 2026-12-17; not in git)
- **Sample:** 20 of 415 survivors, drawn by `acceptance/sample-survivors.fsx` with seed 1
- **Ids:** 1926 1930 1953 2141 2231 2376 2448 2573 2589 3129 3420 104 237 475 559 707 913 945 1073 1292
- **Result:** 16 real gaps, 4 equivalent, no tool errors
- **Probes:** `probe.fsx` (FSharpx.Collections.Tests) and `probe-experimental.fsx` (FSharpx.Collections.Experimental.Tests), run 2026-12-17 on the run's own instrumented builds

Each survivor gets one verdict:

- **Real gap:** a test could kill it. Shown by a probe through the public API: the same calls, with and without the
  mutant, give different results (`acceptance/run-probe.sh`, on the run's own instrumented build).
- **Equivalent:** no test can. Argued from the code, naming what makes it so; a probe that shows no difference
  isn't an argument.
- **Tool error:** the tests do kill it, or the mutant isn't the change reported. Each is a bug to fix before the
  run can be a reference.

## 1. #1926 `src/FSharpx.Collections.Experimental/BankersDeque.fs:50:37`

- **Change:** Arithmetic, `+` → `-`
- **In:** `front3`
- **Ran:** tests/FSharpx.Collections.Experimental.Tests/FSharpx.Collections.Experimental.Tests.fsproj: 13 tests, 0 failed
- **Tests that reach it:** FSharpx.Collections.Experimental.Tests, 13: `Experimental BankersDeque.appending BankersDeque.empty and BankersDeque.length 1`, `Experimental BankersDeque.appending BankersDeque.empty and BankersDeque.length 2`, `Experimental BankersDeque.appending BankersDeque.empty dqueus`, `Experimental BankersDeque.appending BankersDeque.length 1 and BankersDeque.length 2`, `Experimental BankersDeque.appending BankersDeque.length 1 and BankersDeque.length 3`, `Experimental BankersDeque.appending BankersDeque.length 1 and BankersDeque.length 4`, `Experimental BankersDeque.appending BankersDeque.length 1 and BankersDeque.length 5`, `Experimental BankersDeque.appending BankersDeque.length 2 and BankersDeque.length 2`, and 5 more

```diff
             new BankersDeque<'T>(q.c, i, f', j, r')
         else
             q
 
     static member internal AppendC cC (xs: BankersDeque<'T>) (ys: BankersDeque<'T>) =
         let front2 = xs.frontLength + xs.rBackLength
-        let front3 = xs.frontLength + xs.rBackLength + ys.frontLength
+        let front3 = xs.frontLength - xs.rBackLength + ys.frontLength
         let back2 = ys.frontLength + ys.rBackLength
         let back3 = xs.rBackLength + ys.frontLength + ys.rBackLength
 
         match (front2, front3, back2, back3) with
         | a, b, c, d when
             (abs(xs.frontLength - d) <= abs(a - c))
```

- **Verdict:** Equivalent
- **Evidence:** `front3` is only the second value of the tuple that the `match` takes apart, as `b`, and no guard or branch uses `b`. The probe's 784 appends, with every operation on their results, show no difference.

## 2. #1930 `src/FSharpx.Collections.Experimental/BankersDeque.fs:52:53`

- **Change:** Arithmetic, `+` → `-`
- **In:** `back3`
- **Ran:** tests/FSharpx.Collections.Experimental.Tests/FSharpx.Collections.Experimental.Tests.fsproj: 13 tests, 0 failed
- **Tests that reach it:** FSharpx.Collections.Experimental.Tests, 13: `Experimental BankersDeque.appending BankersDeque.empty and BankersDeque.length 1`, `Experimental BankersDeque.appending BankersDeque.empty and BankersDeque.length 2`, `Experimental BankersDeque.appending BankersDeque.empty dqueus`, `Experimental BankersDeque.appending BankersDeque.length 1 and BankersDeque.length 2`, `Experimental BankersDeque.appending BankersDeque.length 1 and BankersDeque.length 3`, `Experimental BankersDeque.appending BankersDeque.length 1 and BankersDeque.length 4`, `Experimental BankersDeque.appending BankersDeque.length 1 and BankersDeque.length 5`, `Experimental BankersDeque.appending BankersDeque.length 2 and BankersDeque.length 2`, and 5 more

```diff
             q
 
     static member internal AppendC cC (xs: BankersDeque<'T>) (ys: BankersDeque<'T>) =
         let front2 = xs.frontLength + xs.rBackLength
         let front3 = xs.frontLength + xs.rBackLength + ys.frontLength
         let back2 = ys.frontLength + ys.rBackLength
-        let back3 = xs.rBackLength + ys.frontLength + ys.rBackLength
+        let back3 = xs.rBackLength + ys.frontLength - ys.rBackLength
 
         match (front2, front3, back2, back3) with
         | a, b, c, d when
             (abs(xs.frontLength - d) <= abs(a - c))
             && (abs(xs.frontLength - d) <= abs(a - ys.rBackLength)
                 && (xs.frontLength > 0))
```

- **Verdict:** Equivalent
- **Evidence:** `back3` only chooses, as `d` in the guards, which of three branches builds the result. All three hold the same elements in the same order, each with its own lengths right, and `check` then balances them, so the front is empty only for a deque of at most one element, as the other members need. Only the private split between front and rear can differ. The probe's 784 appends, with every operation on their results, show no difference.

## 3. #1953 `src/FSharpx.Collections.Experimental/BankersDeque.fs:83:33`

- **Change:** Arithmetic, `+` → `-`
- **In:** `AppendC`
- **Ran:** tests/FSharpx.Collections.Experimental.Tests/FSharpx.Collections.Experimental.Tests.fsproj: 9 tests, 0 failed
- **Tests that reach it:** FSharpx.Collections.Experimental.Tests, 9: `Experimental BankersDeque.appending BankersDeque.empty and BankersDeque.length 1`, `Experimental BankersDeque.appending BankersDeque.empty and BankersDeque.length 2`, `Experimental BankersDeque.appending BankersDeque.length 1 and BankersDeque.length 2`, `Experimental BankersDeque.appending BankersDeque.length 1 and BankersDeque.length 3`, `Experimental BankersDeque.appending BankersDeque.length 1 and BankersDeque.length 4`, `Experimental BankersDeque.appending BankersDeque.length 1 and BankersDeque.length 5`, `Experimental BankersDeque.appending BankersDeque.length 2 and BankersDeque.length 3`, `Experimental BankersDeque.appending BankersDeque.length 2 and BankersDeque.length 4`, and 1 more

```diff
                 (LazyList.append ys.rBack (LazyList.rev ys.front))
             )
             |> BankersDeque.check
         | a, b, c, d ->
             new BankersDeque<'T>(
                 cC,
-                (xs.frontLength + xs.rBackLength + ys.frontLength),
+                (xs.frontLength - xs.rBackLength + ys.frontLength),
                 (LazyList.append (LazyList.append xs.front (LazyList.rev xs.rBack)) ys.front),
                 ys.rBackLength,
                 ys.rBack
             )
             |> BankersDeque.check
 
```

- **Verdict:** Real gap
- **Evidence:** `BankersDeque.append` gives a deque whose `Length` is wrong when the first one has elements in its rear: the tests check the elements, never the length with such a split.

## 4. #2141 `src/FSharpx.Collections.Experimental/BatchedDeque.fs:113:57`

- **Change:** Arithmetic, `-` → `+`
- **In:** `Lookup`
- **Ran:** tests/FSharpx.Collections.Experimental.Tests/FSharpx.Collections.Experimental.Tests.fsproj: 10 tests, 0 failed
- **Tests that reach it:** FSharpx.Collections.Experimental.Tests, 10: `Experimental BatchDeque.BatchedDeque.lookup BatchedDeque.length 1`, `Experimental BatchDeque.BatchedDeque.lookup BatchedDeque.length 10`, `Experimental BatchDeque.BatchedDeque.lookup BatchedDeque.length 2`, `Experimental BatchDeque.BatchedDeque.lookup BatchedDeque.length 3`, `Experimental BatchDeque.BatchedDeque.lookup BatchedDeque.length 4`, `Experimental BatchDeque.BatchedDeque.lookup BatchedDeque.length 5`, `Experimental BatchDeque.BatchedDeque.lookup BatchedDeque.length 6`, `Experimental BatchDeque.BatchedDeque.lookup BatchedDeque.length 7`, and 2 more

```diff
     ///O(1). Returns the count of elements.
     member this.Length = front.Length + rBack.Length
 
     ///O(n), worst case. Returns element by index.
     member this.Lookup(i: int) =
         match (List.length front), front, (List.length rBack), rBack with
-        | lenF, front, lenR, rear when i > (lenF + lenR - 1) -> raise Exceptions.OutOfBounds
+        | lenF, front, lenR, rear when i > (lenF + lenR + 1) -> raise Exceptions.OutOfBounds
         | lenF, front, lenR, rear when i < lenF ->
             let rec loopF =
                 function
                 | xs, i' when i' = 0 -> List.head xs
                 | xs, i' -> loopF((List.tail xs), (i' - 1))
 
```

- **Verdict:** Real gap
- **Evidence:** `BatchedDeque.lookup` one past the end raises `ArgumentException`, not `OutOfBounds`' `IndexOutOfRangeException`. No test looks up an index outside the deque.

## 5. #2231 `src/FSharpx.Collections.Experimental/BatchedDeque.fs:273:42`

- **Change:** Comparison, `<` → `<=`
- **In:** `Update`
- **Ran:** tests/FSharpx.Collections.Experimental.Tests/FSharpx.Collections.Experimental.Tests.fsproj: 6 tests, 0 failed
- **Tests that reach it:** FSharpx.Collections.Experimental.Tests, 6: `Experimental BatchDeque.BatchedDeque.update elements BatchedDeque.length 1`, `Experimental BatchDeque.BatchedDeque.update elements BatchedDeque.length 2`, `Experimental BatchDeque.BatchedDeque.update elements BatchedDeque.length 3`, `Experimental BatchDeque.BatchedDeque.update elements BatchedDeque.length 4`, `Experimental BatchDeque.BatchedDeque.update elements BatchedDeque.length 5`, `Experimental BatchDeque.BatchedDeque.update elements BatchedDeque.length 6`

```diff
         | _, _ -> Some(this.Init, this.Last)
 
     ///O(n), worst case. Returns deque with element updated by index.
     member this.Update (i: int) (y: 'T) =
         match (List.length front), front, (List.length rBack), rBack with
         | lenF, front, lenR, rear when i > (lenF + lenR - 1) -> raise Exceptions.OutOfBounds
-        | lenF, front, lenR, rear when i < lenF ->
+        | lenF, front, lenR, rear when i <= lenF ->
             let newFront =
                 if (i = 0) then
                     y :: (List.tail front)
                 else
                     let left, right = loop2Array (Array.create i (List.head front)) front (i - 1)
                     loopFromArray ((Seq.length left) - 1) left (y :: right) 0
```

- **Verdict:** Real gap
- **Evidence:** `BatchedDeque.update` of the rear's first element raises `ArgumentException` instead of updating it.

## 6. #2376 `src/FSharpx.Collections.Experimental/BinomialHeap.fs:38:15`

- **Change:** Comparison, `<=` → `<`
- **In:** `link`
- **Ran:** tests/FSharpx.Collections.Experimental.Tests/FSharpx.Collections.Experimental.Tests.fsproj: 44 tests, 0 failed
- **Tests that reach it:** FSharpx.Collections.Experimental.Tests, 44: `Experimental BinomialHeap property tests.BinomialHeap.uncons 1 element 0`, `Experimental BinomialHeap property tests.BinomialHeap.uncons 1 element 1`, `Experimental BinomialHeap property tests.BinomialHeap.uncons 1 element 2`, `Experimental BinomialHeap property tests.BinomialHeap.uncons 1 element 3`, `Experimental BinomialHeap property tests.BinomialHeap.uncons 1 element 4`, `Experimental BinomialHeap property tests.BinomialHeap.uncons 1 element 5`, `Experimental BinomialHeap property tests.head should return 0`, `Experimental BinomialHeap property tests.head should return 1`, and 36 more

```diff
 
     static member private rank((Node(r, _, _)): BinomialTree<'T>) = r
 
     static member private root((Node(_, x, _)): BinomialTree<'T>) = x
 
     static member private link isDescending (Node(r, x1, xs1) as n1) (Node(_, x2, xs2) as n2) : BinomialTree<'T> =
-        if x1 <= x2 then
+        if x1 < x2 then
             if isDescending then
                 Node(r + 1, x2, n1 :: xs2)
             else
                 Node(r + 1, x1, n2 :: xs1)
         else if isDescending then
             Node(r + 1, x1, n2 :: xs1)
```

- **Verdict:** Real gap
- **Evidence:** With elements that compare equal but differ (a record compared by its key), they come out in another order. The order of equal elements isn't documented, so a test of it would pin what the code does today.

## 7. #2448 `src/FSharpx.Collections.Experimental/BlockResizeArray.fs:62:30`

- **Change:** Arithmetic, `+` → `-`
- **In:** `Add`
- **Ran:** tests/FSharpx.Collections.Experimental.Tests/FSharpx.Collections.Experimental.Tests.fsproj: 3 tests, 0 failed
- **Tests that reach it:** FSharpx.Collections.Experimental.Tests, 3: `Experimental BlockResizeArray.allocation performance`, `Experimental BlockResizeArray.random access performance`, `Experimental BlockResizeArray.sequential access performance`

```diff
                     arrays.[i] <- oldArrays.[i]
 
                 cap <- blockSize * arrays.Length
 
             arrays.[count >>> shift] <- Array.zeroCreate blockSize
             nextAllocate <- nextAllocate + blockSize
-            active <- active + 1
+            active <- active - 1
 
         arrays.[count >>> shift].[count &&& smallPart] <- x
         count <- count + 1
 
     ///Allows to get-set element to block resize array.
     member this.Item
```

- **Verdict:** Real gap
- **Evidence:** `BlockResizeArray.Find` raises `IndexOutOfRangeException` once a second block is in use (over 131,072 elements). The tests that add that many only read by index.

## 8. #2573 `src/FSharpx.Collections.Experimental/ChampHashMap.fs:76:19`

- **Change:** Comparison, `>` → `>=`
- **In:** `removeAt`
- **Ran:** tests/FSharpx.Collections.Experimental.Tests/FSharpx.Collections.Experimental.Tests.fsproj: 2 tests, 0 failed
- **Tests that reach it:** FSharpx.Collections.Experimental.Tests, 2: `Experimental ChampHashMap tests.Insert 1000 elements and then remove the first 500 elements`, `Experimental ChampHashMap tests.Two maps with removed values but containing the same values should be equal`

```diff
         newItems
 
     //Returns a new array with the item at index removed
     let removeAt (array: array<'T>) index =
         let newItems = Array.zeroCreate(array.Length - 1)
 
-        if (index > 0) then
+        if (index >= 0) then
             Array.blit array 0 newItems 0 index
 
         if (index + 1 < array.Length) then
             Array.blit array (index + 1) newItems index (array.Length - index - 1)
 
         newItems
```

- **Verdict:** Equivalent
- **Evidence:** `index` is never negative, so only 0 differs: it adds `Array.blit array 0 newItems 0 0`, which copies nothing. An empty array fails one line earlier, in `Array.zeroCreate -1`.

## 9. #2589 `src/FSharpx.Collections.Experimental/ChampHashMap.fs:121:21`

- **Change:** Option, `None` → `Some(Unchecked.defaultof<_>)`
- **In:** `tryGetValue`
- **Ran:** tests/FSharpx.Collections.Experimental.Tests/FSharpx.Collections.Experimental.Tests.fsproj: 1 tests, 0 failed
- **Tests that reach it:** FSharpx.Collections.Experimental.Tests, 1: `Experimental ChampHashMap tests.Insert 1000 elements and then remove the first 500 elements`

```diff
             if (entryMap.[mask]) then
                 let entryIndex = index entryMap mask
 
                 if ((Array.get items entryIndex).Key = key) then
                     Some (Array.get items entryIndex).Value
                 else
-                    None
+                    Some(Unchecked.defaultof<_>)
             elif (nodeMap.[mask]) then
                 let subNode = Array.get nodes <| index nodeMap mask
                 tryGetValue subNode key hash (BitVector32.CreateSection(PartitionMaxValue, section))
             else
                 None
         | EmptyNode -> None
```

- **Verdict:** Real gap
- **Evidence:** `TryGetValue` of a missing key whose hash code is a present key's returns `Some null` instead of `None`.

## 10. #3129 `src/FSharpx.Collections.Experimental/LeftistHeap.fs:22:79`

- **Change:** Arithmetic, `+` → `-`
- **In:** `make`
- **Ran:** tests/FSharpx.Collections.Experimental.Tests/FSharpx.Collections.Experimental.Tests.fsproj: 40 tests, 0 failed
- **Tests that reach it:** FSharpx.Collections.Experimental.Tests, 40: `Experimental LeftistHeap properties.max LeftistHeap OfSeq head should return`, `Experimental LeftistHeap properties.max LeftistHeap OfSeq seq enumerate matches build list int`, `Experimental LeftistHeap properties.max LeftistHeap OfSeq tail should return`, `` Experimental LeftistHeap properties.max LeftistHeap OfSeq tryGetHead should return` ``, `Experimental LeftistHeap properties.max LeftistHeap OfSeq tryUncons 1 element`, `Experimental LeftistHeap properties.max LeftistHeap OfSeq uncons 1 element`, `Experimental LeftistHeap properties.max LeftistHeap from Insert head should return`, `Experimental LeftistHeap properties.max LeftistHeap from Insert seq enumerate matches build list int`, and 32 more

```diff
         function
         | E(_) -> 0
         | T(_, _, r, _, _, _) -> r
 
     static member private make (x: 'T) (a: LeftistHeap<'T>) (b: LeftistHeap<'T>) : LeftistHeap<'T> =
         if LeftistHeap.rank a > LeftistHeap.rank b then
-            T((a.IsDescending), (a.Length + b.Length + 1), LeftistHeap.rank b + 1, x, a, b)
+            T((a.IsDescending), (a.Length + b.Length + 1), LeftistHeap.rank b - 1, x, a, b)
         else
             T((a.IsDescending), (a.Length + b.Length + 1), LeftistHeap.rank a + 1, x, b, a)
 
     static member private merge (h1: LeftistHeap<'T>) (h2: LeftistHeap<'T>) : LeftistHeap<'T> =
         if (h1.IsDescending) = (h2.IsDescending) then
             match h1, h2 with
```

- **Verdict:** Real gap
- **Evidence:** The rank of a node is wrong, which shows through the type's public cases (`T(_, _, rank, _, _, _)`). Sorting hides the heap's shape from everything else: `GetEnumerator` sorts, and `Head` and `Tail` don't depend on ranks. The rank only keeps merges fast.

## 11. #3420 `src/FSharpx.Collections.Experimental/RingBuffer.fs:30:24`

- **Change:** Logical, `&&` → `||`
- **In:** `Insert`
- **Ran:** tests/FSharpx.Collections.Experimental.Tests/FSharpx.Collections.Experimental.Tests.fsproj: 16 tests, 0 failed
- **Tests that reach it:** FSharpx.Collections.Experimental.Tests, 16: `Experimental RingBuffer.I can insert values at 0 offset`, `Experimental RingBuffer.I can insert with an operation into the buffer`, `Experimental RingBuffer.I should not be able to insert more values than the size of the buffer`, `Experimental RingBuffer.Insert should not fail if an empty sequence is inserted`, `Experimental TimeSeries.I should be able to insert a set of values offset from the timeseries start without wrapping round beyond the timeseries position`, `Experimental TimeSeries.I should be able to insert a set of values with a zero offset from the timeseries start applying an operation between existing and new values`, `Experimental TimeSeries.I should be able to insert a set of values with the different date and larger granularity`, `Experimental TimeSeries.I should be able to insert a set of values with the different date and same granularity`, and 8 more

```diff
 
     member x.ToArray() =
         [| for i in 0 .. x.Buffer.Length - 1 do
                yield x.Buffer.[x.IndexOffset(x.Position, i)] |]
 
     member x.Insert(op, offset, items) =
-        if offset >= 0 && offset < x.Buffer.Length then
+        if offset >= 0 || offset < x.Buffer.Length then
             let values = Seq.toArray items
             let startIndex = x.IndexOffset(x.Position, offset)
 
             for i in 0 .. (min (x.Buffer.Length - offset) values.Length) - 1 do
                 let insetIndex = x.IndexOffset(startIndex, i)
                 x.Buffer.[insetIndex] <- op x.Buffer.[insetIndex] values.[i]
```

- **Verdict:** Real gap
- **Evidence:** `RingBuffer.Insert` at a negative offset raises `IndexOutOfRangeException` instead of doing nothing.

## 12. #104 `src/FSharpx.Collections/CircularBuffer.fs:60:19`

- **Change:** Arithmetic, `+` → `-`
- **In:** `Enqueue`
- **Ran:** tests/FSharpx.Collections.Tests/FSharpx.Collections.Tests.fsproj: 14 tests, 0 failed
- **Tests that reach it:** FSharpx.Collections.Tests, 14: `CircularBuffer.Consider a large array with various, incoming array segments`, `CircularBuffer.Enqueue(array, offset) 2-arg overload enqueues from offset to end`, `CircularBuffer.IReadOnlyCollection Count matches after wrap`, `CircularBuffer.Printing after multiple enqueue circles`, `CircularBuffer.Printing from a queue 1..5, all`, `CircularBuffer.Printing from a queue 1..5, partial`, `CircularBuffer.Printing from a queue 1..8 and dequeue 5, then enqueue 1..3 and dequeue 3`, `CircularBuffer.Printing from a queue 1..8 and dequeue 5, then enqueue 1..3 and dequeue 3, from array`, and 6 more

```diff
         if offset < 0 then
             invalidArg "offset" "offset must not be negative."
 
         if count < 0 then
             invalidArg "count" "count must not be negative."
 
-        if offset + count > value.Length then
+        if offset - count > value.Length then
             invalidArg "count" "offset and count exceed the length of the source array."
 
         if count > bufferSize then
             invalidOp "Requested count is too large."
 
         let mutable offset = offset
```

- **Verdict:** Real gap
- **Evidence:** `Enqueue` of more than both the source array and the buffer hold raises `InvalidOperationException` instead of `ArgumentException` for `count`.

## 13. #237 `src/FSharpx.Collections/Collections.fs:547:16`

- **Change:** Comparison, `>=` → `>`
- **In:** `pad`
- **Ran:** tests/FSharpx.Collections.Tests/FSharpx.Collections.Tests.fsproj: 2 tests, 0 failed
- **Tests that reach it:** FSharpx.Collections.Tests, 2: `ListExtensions property tests.fill a list`, `ListExtensions property tests.pad a list`

```diff
     /// Merges two sequences by the default comparer for 'T
     let merge a b =
         mergeBy id a b
 
 
     let pad (amt: int) (elem: 'a) (list: 'a list) : 'a list =
-        if amt >= 0 then list @ (List.replicate amt elem) else list
+        if amt > 0 then list @ (List.replicate amt elem) else list
 
     let fill (total: int) (elem: 'a) (list: 'a list) =
         if List.length list >= total then
             list
         else
             pad (total - List.length list) elem list
```

- **Verdict:** Equivalent
- **Evidence:** Only `amt` = 0 differs: `list @ List.replicate 0 elem` is `list @ []`, which returns `list` itself, as the other branch does.

## 14. #475 `src/FSharpx.Collections/NonEmptyList.fs:82:24`

- **Change:** String, `"e"` → `""`
- **In:** `ofSeq`
- **Ran:** tests/FSharpx.Collections.Tests/FSharpx.Collections.Tests.fsproj: 1 tests, 0 failed
- **Tests that reach it:** FSharpx.Collections.Tests, 1: `NonEmptyList.ofSeq`

```diff
         | head :: tail -> create head tail
         | _ -> invalidArg "l" "List is empty"
 
     [<CompiledName("OfSeq")>]
     let ofSeq(e: _ seq) =
         if Seq.isEmpty e then
-            invalidArg "e" "Sequence is empty"
+            invalidArg "" "Sequence is empty"
         else
             { List = List.ofSeq e }
 
     [<CompiledName("Select")>]
     let map f list =
         { List = List.map f list.List }
```

- **Verdict:** Real gap
- **Evidence:** The exception's `ParamName` is empty instead of `e`.

## 15. #559 `src/FSharpx.Collections/PersistentHashMap.fs:199:49`

- **Change:** Arithmetic, `+` → `-`
- **In:** `assoc`
- **Ran:** tests/FSharpx.Collections.Tests/FSharpx.Collections.Tests.fsproj: 1 tests, 0 failed
- **Tests that reach it:** FSharpx.Collections.Tests, 1: `TransientHashMap.can add lots of keys with colliding hashes to empty map`

```diff
                     editable.count <- editable.count + 1
                     editable :> INode
                 else
                     let newArray = Array.create (this.array.Length + 2) null
                     System.Array.Copy(this.array, 0, newArray, 0, this.array.Length)
                     newArray.[this.array.Length] <- key
-                    newArray.[this.array.Length + 1] <- value
+                    newArray.[this.array.Length - 1] <- value
                     addedLeaf.Value <- addedLeaf :> obj
                     this.ensureEditable(thread1, this.count + 1, newArray) :> INode
             else
                 // nest it in a bitmap node
                 (BitmapIndexedNode(thread1, bitpos(hashCollisionKey, shift), [| null; this; null; null |]) :> INode)
                     .assoc(thread1, shift, hashKey, key, value, addedLeaf)
```

- **Verdict:** Real gap
- **Evidence:** `PersistentHashMap.ofSeq` with six keys of one hash code loses values: looking them up raises `NullReferenceException`. The one test that reaches this line doesn't look up the values it replaced.

## 16. #707 `src/FSharpx.Collections/PersistentHashMap.fs:555:43`

- **Change:** Arithmetic, `+` → `-`
- **In:** `assoc`
- **Ran:** tests/FSharpx.Collections.Tests/FSharpx.Collections.Tests.fsproj: 3 tests, 0 failed
- **Tests that reach it:** FSharpx.Collections.Tests, 3: `PersistentHashMap.can PersistentHashMap.add tons of integers to PersistentHashMap.empty map`, `PersistentHashMap.can find tons of integers in a map`, `PersistentHashMap.can find tons of strings in a map`

```diff
                                 nodes.[i] <-
                                     (BitmapIndexedNode() :> INode)
                                         .assoc(shift + 5, hash(this.array.[j]), this.array.[j], this.array.[j + 1], addedLeaf)
 
                             j <- j + 2
 
-                    ArrayNode(ref null, n + 1, nodes) :> INode
+                    ArrayNode(ref null, n - 1, nodes) :> INode
                 else
                     let newArray = Array.create (2 * (n + 1)) null
                     System.Array.Copy(this.array, 0, newArray, 0, idx')
                     newArray.[idx'] <- key
                     addedLeaf.Value <- addedLeaf
                     newArray.[idx' + 1] <- value
```

- **Verdict:** Real gap
- **Evidence:** Removing keys raises `IndexOutOfRangeException`: the node's count is two too low, so it's packed into an array too small for it. It takes pairs of keys with one hash code to empty a child node.

## 17. #913 `src/FSharpx.Collections/PersistentVector.fs:261:22`

- **Change:** Equality, `=` → `<>`
- **In:** `nodeToInsert`
- **Ran:** tests/FSharpx.Collections.Tests/FSharpx.Collections.Tests.fsproj: 6 tests, 0 failed
- **Tests that reach it:** FSharpx.Collections.Tests, 6: `PersistentVector.300 cons to an PersistentVector.empty vector should create a vector`, `PersistentVector.vector should allow map`, `PersistentVector.vector should allow mapi`, `PersistentVector.vector with 300 elements should allow assocN`, `PersistentVector.vector with 300 elements should allow pop`, `PersistentVector.vector with 300 elements should be convertable to a seq`

```diff
         let ret = Node(parent.Thread, Array.copy parent.Array)
 #else
         let ret = Node(Array.copy parent.Array)
 #endif
 
         let nodeToInsert =
-            if level = Literals.blockSizeShift then
+            if level <> Literals.blockSizeShift then
                 tailnode
             else
 
                 let child = parent.Array.[subidx]
 
                 if child <> null then
```

- **Verdict:** Real gap
- **Evidence:** A vector grown by `conj` past 1,056 elements, where its tree gets a third level, raises `InvalidCastException` when read. The tests' vectors have at most 300.

## 18. #945 `src/FSharpx.Collections/PersistentVector.fs:338:32`

- **Change:** Arithmetic, `%` → `*`
- **In:** `b`
- **Ran:** tests/FSharpx.Collections.Experimental.Tests/FSharpx.Collections.Experimental.Tests.fsproj: 8 tests, 0 failed; tests/FSharpx.Collections.Tests/FSharpx.Collections.Tests.fsproj: 29 tests, 0 failed
- **Tests that reach it:** FSharpx.Collections.Experimental.Tests, 8: `Experimental IndexedRoseTree.bind`, `Experimental IndexedRoseTree.fold via preOrder`, `Experimental IndexedRoseTree.functor laws`, `Experimental IndexedRoseTree.map`, `Experimental IndexedRoseTree.monad laws`, `Experimental IndexedRoseTree.postOrder works`, `Experimental IndexedRoseTree.preOrder works`, `Experimental IndexedRoseTree.unfold`
- **Tests that reach it:** FSharpx.Collections.Tests, 29: `PersistentVector.appending two vectors keeps order of items`, `PersistentVector.choose returns mapped Some values`, `PersistentVector.filter all excluded returns empty`, `PersistentVector.filter empty vector returns empty`, `PersistentVector.filter should return elements satisfying predicate`, `PersistentVector.iter applies function to each element`, `PersistentVector.iter on empty vector does nothing`, `PersistentVector.iteri passes correct indices`, and 21 more

```diff
 #endif
             ret.Array.[subidx] <- null
             ret
 
     member this.rangedIterator<'T>(startIndex, endIndex) : 'T seq =
         let mutable i = startIndex
-        let mutable b = i - (i % Literals.blockSize)
+        let mutable b = i - (i * Literals.blockSize)
 
         let mutable array = if startIndex < count then (this.ArrayFor i) else null
 
         seq {
             while i < endIndex do
                 if i - b = Literals.blockSize then
```

- **Verdict:** Real gap
- **Evidence:** `PersistentVector.rangedIterator 1 70` yields 0 in place of 32 and 32 in place of 64. The tests' ranges end within the first 32 elements.

## 19. #1073 `src/FSharpx.Collections/PersistentVector.fs:665:24`

- **Change:** String, `"vector"` → `""`
- **In:** `head`
- **Ran:** tests/FSharpx.Collections.Tests/FSharpx.Collections.Tests.fsproj: 1 tests, 0 failed
- **Tests that reach it:** FSharpx.Collections.Tests, 1: `PersistentVector.head throws on empty`

```diff
             i <- i + 1
 
         allMatch
 
     let inline head(vector: PersistentVector<'T>) =
         if vector.IsEmpty then
-            invalidArg "vector" "The input vector was empty."
+            invalidArg "" "The input vector was empty."
         else
             vector.[0]
 
     let inline tryHead(vector: PersistentVector<'T>) =
         if vector.IsEmpty then None else Some vector.[0]
 
```

- **Verdict:** Real gap
- **Evidence:** The exception's `ParamName` is empty instead of `vector`.

## 20. #1292 `src/FSharpx.Collections/RandomAccessList.fs:269:46`

- **Change:** Bitwise, `&&&` → `|||`
- **In:** `subidx`
- **Ran:** tests/FSharpx.Collections.Tests/FSharpx.Collections.Tests.fsproj: 6 tests, 0 failed
- **Tests that reach it:** FSharpx.Collections.Tests, 6: `RandomAccessList property tests.get RandomAccessList.tail from RandomAccessList 0`, `RandomAccessList property tests.get RandomAccessList.tail from RandomAccessList 1`, `RandomAccessList property tests.get RandomAccessList.tail from RandomAccessList 2`, `RandomAccessList property tests.get RandomAccessList.tail from RandomAccessList safely 0`, `RandomAccessList property tests.get RandomAccessList.tail from RandomAccessList safely 1`, `RandomAccessList property tests.get RandomAccessList.tail from RandomAccessList safely 2`

```diff
             let subidx = (i >>> level) &&& Literals2.blockIndexMask
             ret.Array.[subidx] <- this.doAssoc(level - Literals2.blockSizeShift, node.Array.[subidx] :?> NodeR, i, x) :> obj
 
         ret
 
     member internal this.PopTail(level, node: NodeR) : NodeR =
-        let subidx = ((count - 2) >>> level) &&& Literals2.blockIndexMask
+        let subidx = ((count - 2) >>> level) ||| Literals2.blockIndexMask
 
         if level > Literals2.blockSizeShift then
             let newchild =
                 this.PopTail(level - Literals2.blockSizeShift, node.Array.[subidx] :?> NodeR)
 
             if newchild = Unchecked.defaultof<NodeR> && subidx = 0 then
```

- **Verdict:** Real gap
- **Evidence:** `RandomAccessList.tail`, from 1,100 elements down, raises `NullReferenceException`: a tree of three levels is walked at the wrong index. The tests' lists have at most 300.
