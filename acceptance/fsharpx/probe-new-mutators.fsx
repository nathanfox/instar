// Shows the real gaps among the new mutators' survivors in FSharpx.Collections and FSharpx.Collections.Experimental
// (new-mutators-audit.md), through their public APIs. Run by acceptance/run-probe.sh on an instrumented build of
// FSharpx.Collections.Experimental.Tests, which holds both assemblies.
#r "Instar.MutantControl.dll"
#r "FSharpx.Collections.dll"
#r "FSharpx.Collections.Experimental.dll"

open FSharpx.Collections
open FSharpx.Collections.Experimental

let scenario name (f: unit -> string list) =
    printfn "== %s" name

    try
        f () |> List.iter (printfn "%s")
    with e ->
        printfn "%s: %s" (e.GetType().Name) e.Message

// #2851: updating each element of lists of up to eight elements, whose binary digits include zeros, then reading the
// result and consing onto it.
scenario "BinaryRandomAccessList.tryUpdate" (fun () ->
    [
        for n in 1..8 do
            let xs = BinaryRandomAccessList.ofSeq [ 1..n ]

            for i in 0 .. n - 1 do
                match BinaryRandomAccessList.tryUpdate i 0 xs with
                | None -> $"{n}, {i}: None"
                | Some ys ->
                    let after = BinaryRandomAccessList.cons 9 ys
                    $"{n}, {i}: %A{List.ofSeq ys}, length {BinaryRandomAccessList.length ys}, then %A{List.ofSeq after}"
    ])

// #3031: Init with a block and one more element, and with two more.
scenario "BlockResizeArray.Init" (fun () ->
    let blockSize = 1 <<< (BlockResizeArray<int>()).Shift

    [
        for extra in [ 1; 2 ] do
            let xs = BlockResizeArray.Init (blockSize + extra) (fun i -> i + 1)
            $"{blockSize} + {extra}: last {xs.[blockSize + extra - 1]}"
    ])

// #386, #1094 and #1523: hash codes of the empty collections and of two that differ only in their first element.
scenario "hash codes" (fun () ->
    [
        $"Deque: {(FSharpx.Collections.Deque.ofSeq []: FSharpx.Collections.Deque<int>).GetHashCode()} {(FSharpx.Collections.Deque.ofSeq [ 1; 2 ]).GetHashCode()} {(FSharpx.Collections.Deque.ofSeq [ 5; 2 ]).GetHashCode()}"
        $"PersistentVector: {(FSharpx.Collections.PersistentVector.ofSeq []: FSharpx.Collections.PersistentVector<int>).GetHashCode()} {(PersistentVector.ofSeq [ 1; 2 ]).GetHashCode()} {(PersistentVector.ofSeq [ 5; 2 ]).GetHashCode()}"
        $"RandomAccessList: {(FSharpx.Collections.RandomAccessList.ofSeq []: FSharpx.Collections.RandomAccessList<int>).GetHashCode()} {(FSharpx.Collections.RandomAccessList.ofSeq [ 1; 2 ]).GetHashCode()} {(FSharpx.Collections.RandomAccessList.ofSeq [ 5; 2 ]).GetHashCode()}"
    ])

// #1291: forall where only the first element fails.
scenario "PersistentVector.forall" (fun () ->
    [
        $"{PersistentVector.forall (fun x -> x > 1) (PersistentVector.ofSeq [ 1; 2; 3 ])}"
    ])

// #1346: the length of a heap made from an empty sequence.
scenario "Heap.ofSeq" (fun () -> [ $"{Heap.length (Heap.ofSeq false ([]: int list))}" ])

// #1881: reduce of one and of three elements.
let reduced (xs: int list) =
    try
        string (ResizeArray.reduce (+) (ResizeArray xs))
    with e ->
        e.GetType().Name

scenario "ResizeArray.reduce" (fun () -> [ for xs in [ [ 1 ]; [ 1; 2; 3 ] ] -> $"%A{xs}: {reduced xs}" ])

// #1938: the index of the first element.
scenario "ResizeArray.tryFindIndex" (fun () -> [ $"%A{ResizeArray.tryFindIndex ((=) 1) (ResizeArray [ 1; 2 ])}" ])

// #2589 (the top-up for M6 D3): the initial part of deques of up to six elements, all in front.
scenario "BatchedDeque.tryGetInit" (fun () ->
    [
        for n in 1..6 do
            let q = BatchedDeque.ofList [ 1..n ]
            $"{n}: %A{BatchedDeque.tryGetInit q |> Option.map List.ofSeq}"
    ])
