/// Tested ONLY by the FsCheck project (property-based tests), plus Arithmetic.fs.
/// Shows whether a tool's runner handles property tests and their random inputs.
module EdgeCases.Core.Properties

/// Given sorted input, ints equal to x can't be told apart, so `y <= x` is equivalent to `y < x` (unsorted input differs).
let insertSorted (x: int) (xs: int list) =
    let smaller, larger = xs |> List.partition (fun y -> y < x) //@ boundary=equiv-given; *=killed
    smaller @ [ x ] @ larger //@ list=killed; *=killed

let dedupe (xs: int list) = xs |> List.distinct //@ *=killed

let reverse (xs: 'a list) =
    let rec go acc rest =
        match rest with
        | [] -> acc //@ empty=killed; *=killed
        | h :: t -> go (h :: acc) t //@ list=killed; *=killed

    go [] xs
