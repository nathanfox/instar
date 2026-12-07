/// Tested ONLY by the FsCheck project (property-based tests), plus Arithmetic.fs.
/// Shows whether a tool's runner handles property tests and their random inputs.
module EdgeCases.Core.Properties

/// For ints, elements equal to x can't be told apart, so `y <= x` is equivalent to `y < x`.
let insertSorted (x: int) (xs: int list) =
    let smaller, larger = xs |> List.partition (fun y -> y < x) //@ boundary=equiv; *=killed
    smaller @ [ x ] @ larger //@ *=killed

let dedupe (xs: int list) = xs |> List.distinct //@ *=killed

let reverse (xs: 'a list) =
    let rec go acc rest =
        match rest with
        | [] -> acc //@ *=killed
        | h :: t -> go (h :: acc) t //@ *=killed

    go [] xs
