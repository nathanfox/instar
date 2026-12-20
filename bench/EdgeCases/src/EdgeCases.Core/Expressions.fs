/// Computation expressions: seq, list comprehensions, async, task, a custom builder with
/// `and!`, `match!`, `use`, `yield!`, and an `if` without `else` inside a CE.
module EdgeCases.Core.Expressions

open System.Threading.Tasks

let evens (limit: int) =
    seq {
        for i in 0..limit do //@ numlit=killed
            if i % 2 = 0 then //@ numlit=killed; *=killed
                yield i
    }
    |> List.ofSeq

let squares (n: int) = [ for i in 1..n -> i * i ] //@ numlit=killed; *=killed

/// Planted gap: x = 10 is never tested.
let bigOnly (xs: int list) =
    [ for x in xs do
          if x > 10 then //@ boundary=survived; *=killed
              x ]

let fetchAsync (x: int) = async { return x * 10 } //@ *=killed

let combineAsync (a: int) (b: int) =
    async {
        let! x = fetchAsync a
        let! y = fetchAsync b
        return x + y //@ *=killed
    }

/// The boundary mutant is equivalent: adding 0 changes nothing.
let sumPositiveTask (xs: int list) =
    task {
        let mutable total = 0 //@ numlit=killed

        for x in xs do
            if x > 0 then //@ boundary=equiv; *=killed
                total <- total + x //@ *=killed

        do! Task.Delay 1 //@ numlit=equiv
        return total
    }

let firstPositiveDoubled (xs: int list) =
    task {
        match! Task.FromResult(List.tryFind (fun x -> x > 0) xs) with //@ *=killed
        | Some v -> return v * 2 //@ *=killed
        | None -> return -1 //@ numlit=killed; *=killed
    }

/// A minimal applicative builder, so `and!` can be tested.
type ValidationBuilder() =
    member _.Return(x) : Result<'a, string list> = Ok x
    member _.BindReturn(r: Result<'a, string list>, f: 'a -> 'b) = Result.map f r

    member _.MergeSources(a: Result<'a, string list>, b: Result<'b, string list>) =
        match a, b with
        | Ok x, Ok y -> Ok(x, y) //@ *=killed
        | Error e1, Error e2 -> Error(e1 @ e2) //@ list=killed; *=killed
        | Error e, _
        | _, Error e -> Error e //@ *=killed

let validation = ValidationBuilder()

let requirePositive (name: string) (v: int) =
    if v > 0 then Ok v else Error [ name + " must be positive" ] //@ arith=dropped|killed; *=killed

let makeArea (w: int) (h: int) =
    validation {
        let! w' = requirePositive "width" w
        and! h' = requirePositive "height" h
        return w' * h' //@ *=killed
    }

type Tracker(log: ResizeArray<string>) =
    interface System.IDisposable with
        member _.Dispose() = log.Add "disposed" //@ *=killed

let withTracker (log: ResizeArray<string>) =
    use _t = new Tracker(log)
    log.Add "working" //@ *=killed
    log.Count

type Tree =
    | Leaf of int
    | Node of Tree * Tree

let rec flatten (tree: Tree) =
    seq {
        match tree with
        | Leaf v -> yield v + 0 //@ arith=killed|equiv; *=killed
        | Node(l, r) ->
            yield! flatten l
            yield! flatten r
    }
