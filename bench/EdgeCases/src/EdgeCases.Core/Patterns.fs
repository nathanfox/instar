/// Pattern matching: arms, guards, active patterns, list and `as` patterns, `function`.
module EdgeCases.Core.Patterns

type Shape =
    | Circle of radius: float
    | Rect of w: float * h: float
    | Triangle of a: float * b: float * c: float

let area shape =
    match shape with
    | Circle r -> System.Math.PI * r * r //@ *=killed
    | Rect(w, h) -> w * h //@ *=killed
    | Triangle(a, b, c) ->
        let s = (a + b + c) / 2.0 //@ *=killed
        sqrt (s * (s - a) * (s - b) * (s - c)) //@ *=killed

/// The guard's boundary mutant (`n <= 0`) is equivalent, because the `0` arm matches first.
let classify (n: int) =
    match n with
    | 0 -> "zero" //@ *=killed
    | n when n < 0 -> "negative" //@ boundary=equiv; *=killed
    | n when n % 2 = 0 -> "even" //@ numlit=killed; *=killed
    | _ -> "odd" //@ *=killed

let (|Even|_|) (n: int) = if n % 2 = 0 then Some n else None //@ numlit=killed; *=killed

/// Planted gap: `fizz` ignores the value this pattern returns, so mutating `n / d` survives.
let (|DivisibleBy|_|) (d: int) (n: int) =
    if n % d = 0 then //@ numlit=killed; *=killed
        Some(n / d) //@ arith=survived; *=killed
    else
        None //@ *=killed

let fizz (n: int) =
    match n with
    | DivisibleBy 15 _ -> "FizzBuzz" //@ *=killed
    | DivisibleBy 3 _ -> "Fizz" //@ *=killed
    | DivisibleBy 5 _ -> "Buzz" //@ *=killed
    | _ -> string n //@ empty=killed; *=killed

let halfIfEven (n: int) =
    match n with
    | Even h -> Some(h / 2) //@ *=killed
    | _ -> None //@ *=killed

/// Emptying these format strings (String) is a type error, as the format then takes no int; Format's mutants compile.
let describeList (xs: int list) =
    match xs with
    | [] -> "empty" //@ *=killed
    | [ x ] -> sprintf "one: %d" x //@ format=killed; string=dropped|killed; *=killed
    | x :: _ :: _ as all when List.length all > 2 -> sprintf "many from %d" x //@ format=killed; list=none; string=dropped|killed; *=killed
    | [ x; y ] -> sprintf "two: %d,%d" x y //@ format=killed; string=dropped|killed; *=killed
    | _ -> "unreachable" //@ *=nocover

let sign =
    function
    | n when n > 0 -> 1 //@ numlit=killed; *=killed
    | n when n < 0 -> -1 //@ numlit=killed; *=killed
    | _ -> 0 //@ numlit=killed; *=killed
