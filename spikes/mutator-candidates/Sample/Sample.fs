module Sample

let add a b = a + b // body: module-level function
let constant () = 42 // trivial body
let neg x = -x // unary minus
let check (n: int) : bool = not (n > 0) // `not`, bool return

let guard x =
    if x < 0 then
        failwith "negative" // guard + statement

    printfn "x = %d" x // logging statement
    let mutable total = 0
    total <- total + x // assignment statement

    for i in 0..x do
        total <- total + i // range + loop statement

    [ 1; 2; 3 ] |> List.iter ignore // collection literal + statement
    total

let pick o = defaultArg o 3 // defaulting
let m x = min x 10 // core math
let f r = { r with Name = "a"; Age = 2 } // two record update fields

let g x =
    match x with
    | 1 -> "one"
    | 2 -> "two"
    | _ -> "many" // 2 removable arms

type T() =
    member _.M(x: int) = x + 1 // member

let h () =
    task {
        do! System.Threading.Tasks.Task.Delay 1
        return 1
    }
