/// Option and Result: the constructors and module functions Mutato didn't mutate in the first trial.
module EdgeCases.Core.OptionResult

let tryParseInt (s: string) =
    match System.Int32.TryParse s with
    | true, v -> Some v //@ *=killed
    | _ -> None //@ *=killed

let parsePositive (s: string) : Result<int, string> =
    match tryParseInt s with
    | Some v when v > 0 -> Ok v //@ *=killed
    | Some v -> Error(sprintf "not positive: %d" v) //@ format=killed; string=dropped|killed; *=killed
    | None -> Error "not a number" //@ *=killed

let nextAge (age: int option) =
    age |> Option.map (fun a -> a + 1) |> Option.defaultValue 0 //@ numlit=killed; *=killed

let nameOrDefault (name: string option) = defaultArg name "anonymous" //@ format=none; *=killed

/// Planted gap: no test uses x = 0, so the boundary mutant survives.
/// Swapping Ok and Error inside the fold doesn't type-check, because the two sides have different types.
let validateAll (xs: int list) : Result<int list, int> =
    xs
    |> List.map (fun x -> if x >= 0 then Ok x else Error x) //@ boundary=survived; *=killed
    |> List.fold
        (fun acc r ->
            match acc, r with
            | Ok ys, Ok y -> Ok(y :: ys) //@ list=killed; result=dropped|killed; *=killed
            | Error e, _ -> Error e //@ result=dropped|killed; *=killed
            | _, Error e -> Error e) //@ result=dropped|killed; *=killed
        (Ok [])
    |> Result.map List.rev //@ *=killed

let withContext (r: Result<int, string>) =
    r |> Result.mapError (fun e -> "ctx: " + e) //@ arith=dropped|killed; *=killed

let isSet (o: int option) = Option.isSome o //@ *=killed
