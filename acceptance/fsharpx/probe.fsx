// Shows the real gaps among the survivor audit's mutants in FSharpx.Collections (survivor-audit.md), through its public
// API. Run by acceptance/run-probe.sh on the first reference's instrumented build.
#r "Instar.MutantControl.dll"
#r "FSharpx.Collections.dll"

open System
open FSharpx.Collections
open FSharpx.Collections.Mutable

let scenario name (f: unit -> string) =
    printfn "== %s" name

    try
        printfn "%s" (f ())
    with
    | :? ArgumentException as e -> printfn "%s of '%s'" (e.GetType().Name) e.ParamName
    | e -> printfn "%s" (e.GetType().Name)

scenario "CircularBuffer.Enqueue: more than the source array has, and than the buffer holds" (fun () ->
    CircularBuffer<int>(3).Enqueue([| 1; 2; 3 |], 2, 4)
    "enqueued")

scenario "List.pad: by nothing" (fun () -> sprintf "%A" (List.pad 0 9 [ 1; 2 ]))

scenario "NonEmptyList.ofSeq: an empty sequence" (fun () -> sprintf "%A" (NonEmptyList.ofSeq Seq.empty<int>))

/// Keys whose hash codes are all the same.
[<CustomEquality; NoComparison>]
type Colliding =
    {
        Id: int
    }

    override this.Equals other =
        match other with
        | :? Colliding as o -> o.Id = this.Id
        | _ -> false

    override _.GetHashCode() = 7

scenario "PersistentHashMap.ofSeq: keys with one hash code" (fun () ->
    let map = PersistentHashMap.ofSeq [ for i in 1..6 -> { Id = i }, i * 10 ]
    [ for i in 1..6 -> PersistentHashMap.tryFind { Id = i } map ] |> sprintf "%A")

/// Keys in pairs that share a hash code: only a pair's nodes disappear from the map's tree with their last key.
[<CustomEquality; NoComparison>]
type Paired =
    {
        Number: int
    }

    override this.Equals other =
        match other with
        | :? Paired as o -> o.Number = this.Number
        | _ -> false

    override this.GetHashCode() = this.Number / 2

scenario "PersistentHashMap.remove: pairs of keys, from 40 down to none" (fun () ->
    let keys = [ for i in 0..39 -> { Number = i } ]

    ((List.fold (fun m k -> PersistentHashMap.add k k.Number m) PersistentHashMap.empty keys, []), keys)
    ||> List.fold (fun (m, seen) k ->
        let m = PersistentHashMap.remove k m

        m,
        (keys |> List.filter (fun k -> PersistentHashMap.containsKey k m) |> List.length)
        :: seen)
    |> snd
    |> sprintf "%A")

scenario "PersistentVector.conj: past 1,056 elements" (fun () ->
    let v =
        List.fold (fun v i -> PersistentVector.conj i v) PersistentVector.empty [ 0..2199 ]

    string (Seq.forall (fun i -> v.[i] = i) [ 0..2199 ]))

scenario "PersistentVector.rangedIterator: from the middle" (fun () ->
    PersistentVector.ofSeq [ 0..99 ]
    |> PersistentVector.rangedIterator 1 70
    |> List.ofSeq
    |> sprintf "%A")

scenario "PersistentVector.head: an empty vector" (fun () -> string (PersistentVector.head PersistentVector.empty<int>))

scenario "RandomAccessList.tail: from 1,100 elements down to none" (fun () ->
    (RandomAccessList.ofSeq [ 1..1100 ], [ 1..1100 ])
    ||> List.fold (fun l i ->
        if RandomAccessList.head l <> i then
            failwith "wrong head"

        RandomAccessList.tail l)
    |> Seq.length
    |> string)
