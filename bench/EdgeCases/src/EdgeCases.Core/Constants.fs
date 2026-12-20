/// Constants that must stay compile-time constants. A tool that inserts a runtime switch
/// here produces a compile error. A tool that rebuilds per mutant can mutate them, and the
/// tests would kill those mutants, so `none|killed` is accepted.
module EdgeCases.Core.Constants

[<Literal>]
let MaxRetries = 3 //@ numlit=none; *=none|killed

[<Literal>]
let Greeting = "hello" //@ format=none; *=none|killed

type Level =
    | Low = 1 //@ numlit=none
    | High = 2 //@ numlit=none; *=none|equiv

/// Attribute arguments must be constants, and changing this one has no observable effect.
[<System.Obsolete("use something else")>] //@ *=none|equiv
let oldApi () = 1 //@ numlit=nocover

let retryAllowed (attempt: int) = attempt < MaxRetries //@ *=killed

let isGreeting (s: string) =
    match s with
    | Greeting -> true //@ *=killed
    | _ -> false //@ *=killed

let levelName (l: Level) =
    match l with
    | Level.Low -> "low" //@ *=killed
    | Level.High -> "high" //@ *=killed
    | _ -> "unknown" //@ *=killed

/// Character constants in patterns (Mutato only mutates these with --pattern-constants).
let charKind (c: char) =
    match c with
    | 'a'
    | 'e'
    | 'i'
    | 'o'
    | 'u' -> "vowel" //@ *=killed
    | ' ' -> "space" //@ *=killed
    | _ -> "other" //@ *=killed

let statusText (code: int) =
    match code with
    | 200 -> "ok" //@ *=killed
    | 404 -> "not found" //@ *=killed
    | _ -> "other" //@ *=killed
