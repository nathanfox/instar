/// Layout stress: code a tool must rewrite without breaking F#'s indentation rules.
module EdgeCases.Core.Layout

let pipeline (xs: int list) =
    xs
    |> List.filter (fun x -> x % 2 = 1) //@ numlit=killed; *=killed
    |> List.map (fun x ->
        let doubled = x * 2 //@ *=killed
        doubled + 1) //@ *=killed
    |> List.sum

let backPipe (n: int) = string <| n * 3 //@ empty=none; *=killed

let interpolated (name: string) (count: int) = $"{name} has {count + 1} items" //@ format=killed; *=killed

let tripleQuoted (x: int) = $"""value: "{x * 2}" """ //@ format=killed; *=killed

let verbatimPath = @"C:\data\file.txt" //@ *=killed

/// Planted gap: a score of exactly 70 is never tested.
let grade (score: int) =
    if score >= 90 then "A" //@ *=killed
    elif score >= 80 then "B" //@ *=killed
    elif score >= 70 then "C" //@ boundary=survived; *=killed
    else if score >= 50 then //@ *=killed
        "D" //@ *=killed
    else
        "F" //@ *=killed
