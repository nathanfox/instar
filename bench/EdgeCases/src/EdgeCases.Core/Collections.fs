/// List, Seq and Array module functions: targets for function-swap operators (ModuleFn).
module EdgeCases.Core.Collections

/// Planted gap: x = 100 is never tested.
let bigOnes (xs: int list) = xs |> List.filter (fun x -> x > 100) //@ boundary=survived; *=killed

let anyNegative (xs: int list) = List.exists (fun x -> x < 0) xs //@ *=killed
let allEven (xs: int list) = List.forall (fun x -> x % 2 = 0) xs //@ *=killed
let smallest (xs: int list) = List.min xs //@ *=killed
let largest (xs: int list) = List.max xs //@ *=killed
let firstItem (xs: string list) = List.head xs //@ *=killed
let lastItem (xs: string list) = List.last xs //@ *=killed
let ascending (xs: int list) = List.sort xs //@ *=killed
let descending (xs: int list) = List.sortDescending xs //@ *=killed

let page (n: int) (size: int) (xs: 'a list) =
    xs |> List.skip (n * size) |> List.truncate size //@ *=killed

/// IDs are unique in every test, so tryFind and tryFindBack are equivalent here.
let findById (id: int) (items: (int * string) list) =
    items |> List.tryFind (fun (i, _) -> i = id) //@ modulefn=equiv; *=killed

let countWhere (pred: int -> bool) (xs: int list) = xs |> Seq.filter pred |> Seq.length //@ *=killed
let total (xs: float array) = Array.sum xs //@ *=killed
