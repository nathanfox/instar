module EdgeCases.Sig.Text

open System

let normalize (s: string) =
    let parts = s.Split(' ', StringSplitOptions.RemoveEmptyEntries) //@ stringmethod=killed; *=killed
    String.Join(" ", parts).ToLowerInvariant() //@ stringmethod=killed; *=killed

/// Not in the signature file, so it's hidden from callers and only tested through `score`.
let isVowel (c: char) = "aeiou".Contains(Char.ToLowerInvariant c) //@ stringmethod=none; *=killed

let score (word: string) =
    word |> Seq.sumBy (fun c -> if isVowel c then 3 else 1) //@ numlit=killed; *=killed
