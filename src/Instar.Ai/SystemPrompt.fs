/// The judge's system prompt (M4 decision D4): PoC 4's, with the code's language named.
module Instar.Ai.SystemPrompt

/// The language of the code a survivor is in.
type Language =
    | FSharp
    | CSharp

/// Recorded with every verdict, so the output says which prompt gave it. Changes whenever the text does.
let version = 1

let private languageName =
    function
    | FSharp -> "an F#"
    | CSharp -> "a C#"

/// PoC 4's text (`poc/ai-judge/judge.fsx`), which judged an F# code base, with the language named.
let forLanguage (language: Language) =
    $"You review mutation-testing results for {languageName language} code base. A mutant is a small change to the "
    + "code. The mutant you are shown was run against the test suite and no test failed. Decide which of two cases it "
    + "is:\n"
    + "- equivalent: the mutated code behaves exactly like the original for every possible input and call sequence "
    + "(same return values, same exceptions, same side effects), so no test could ever fail on it.\n"
    + "- not_equivalent: some input or call sequence makes the behaviour differ, so a test could be written that fails "
    + "on the mutant. Give such an input.\n"
    + "Reason about the code itself, not only about the tests shown. Answer only through the structured output."
