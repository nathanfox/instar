/// Signature file. No tool should generate mutants in a .fsi file; the comparison
/// script flags any that do.
module EdgeCases.Sig.Text

/// Trim, collapse inner whitespace and lower-case.
val normalize: s: string -> string

/// Score for a word: 1 point per letter, 2 extra for each vowel.
val score: word: string -> int
