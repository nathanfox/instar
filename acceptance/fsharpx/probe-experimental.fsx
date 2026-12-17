// Shows the real gaps among the survivor audit's mutants in FSharpx.Collections.Experimental (survivor-audit.md),
// through its public API. Run by acceptance/run-probe.sh on the first reference's instrumented build.
#r "FSharpx.Collections.dll"
#r "FSharpx.Collections.Experimental.dll"

open System
open System.Collections.Generic
open FSharpx.Collections.Experimental

let scenario name (f: unit -> string) =
    printfn "== %s" name

    try
        printfn "%s" (f ())
    with e ->
        printfn "%s" (e.GetType().Name)

// BankersDeque: every way to append two deques of up to six elements, each with its elements divided between front and
// rear in every way, and what every operation makes of the result.
let deques =
    [
        for n in 0..6 do
            for k in 0..n -> n, k
    ]

let operations (d: BankersDeque<int>) =
    let attempt f =
        try
            f ()
        with e ->
            e.GetType().Name

    let list (d: BankersDeque<int>) = $"%A{List.ofSeq d}/{d.Length}"

    [
        list d
        attempt (fun () -> string d.Head)
        attempt (fun () -> string d.Last)
        attempt (fun () -> list d.Tail)
        attempt (fun () -> list d.Init)
        attempt (fun () -> list d.Rev)

        for i in 0 .. d.Length do
            attempt (fun () -> string (d.Lookup i))
            attempt (fun () -> list (d.Remove i))
            attempt (fun () -> list (d.Update i 99))
    ]
    |> String.concat " "

let appended (f: BankersDeque<int> -> string) =
    [
        for n, k in deques do
            for m, l in deques do
                let xs = BankersDeque.ofCatLists [ 1..k ] [ k + 1 .. n ]
                let ys = BankersDeque.ofCatLists [ 11 .. 10 + l ] [ 11 + l .. 10 + m ]
                $"{n},{k}+{m},{l}: {f (BankersDeque.append xs ys)}"
    ]
    |> String.concat "\n"

scenario "BankersDeque.append: the length" (fun () -> appended (fun d -> string d.Length))
scenario "BankersDeque.append: every operation on the result" (fun () -> appended operations)

scenario "BatchedDeque.lookup: one past the end" (fun () ->
    string (BatchedDeque.lookup 3 (BatchedDeque.ofCatLists [ 1; 2 ] [ 3 ])))

scenario "BatchedDeque.update: the rear's first element" (fun () ->
    BatchedDeque.ofCatLists [ 1; 2 ] [ 3; 4 ]
    |> BatchedDeque.update 2 99
    |> List.ofSeq
    |> sprintf "%A")

/// Compared by its key only.
[<CustomEquality; CustomComparison>]
type Keyed =
    {
        Key: int
        Name: string
    }

    override this.Equals other =
        match other with
        | :? Keyed as o -> o.Key = this.Key
        | _ -> false

    override this.GetHashCode() = this.Key

    interface IComparable with
        member this.CompareTo other = compare this.Key (other :?> Keyed).Key

scenario "BinomialHeap: elements that compare equal" (fun () ->
    BinomialHeap.ofSeq false [ for n in [ "a"; "b"; "c"; "d" ] -> { Key = 1; Name = n } ]
    |> Seq.map _.Name
    |> String.concat " ")

scenario "BlockResizeArray: searched after a second block" (fun () ->
    let a = BlockResizeArray<int>()

    for i in 0..200000 do
        a.Add i

    string (a.Find(fun x -> x = 150000)))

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

scenario "ChampHashMap.tryGetValue: a missing key with a present one's hash code" (fun () ->
    let map = ChampHashMap<Colliding, string>().Add { Id = 1 } "one"
    sprintf "%A %A" (map.TryGetValue { Id = 1 }) ((map.TryGetValue { Id = 2 }).IsSome))

scenario "ChampHashMap.remove: the first and the last entry" (fun () ->
    let map =
        List.fold (fun (m: ChampHashMap<int, int>) i -> m.Add i i) (ChampHashMap<int, int>()) [ 1..5 ]

    [ 1; 5 ]
    |> List.map (fun i -> (map.Remove i).ToSeq |> Seq.map _.Key |> Seq.sort |> List.ofSeq)
    |> sprintf "%A")

/// A heap's nodes, through its public cases: enumerating it sorts its elements, which hides its shape.
let rec shape (heap: LeftistHeap<int>) =
    match heap with
    | LeftistHeap.E _ -> "."
    | LeftistHeap.T(_, _, rank, x, a, b) -> $"({x} rank {rank} {shape a} {shape b})"

scenario "LeftistHeap: its nodes and their ranks" (fun () ->
    [ 5; 3; 8; 1; 9; 2; 7; 4; 6; 0 ]
    |> List.scan (fun heap x -> LeftistHeap.insert x heap) (LeftistHeap.empty false)
    |> List.map shape
    |> String.concat "\n")

scenario "RingBuffer.Insert: a negative offset" (fun () ->
    let buffer = RingBuffer<int>(5)
    buffer.Insert(-1, [ 1; 2 ])
    sprintf "%A" (buffer.ToArray()))
