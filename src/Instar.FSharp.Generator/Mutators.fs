/// The mutator registry. M1 ports PoC 2's mutators unchanged (decision D1); T4 attaches their implementations, and
/// `instar.json`'s `mutators` object switches them by these names, which are also the reports' `mutatorName`.
module Instar.FSharp.Generator.Mutators

/// Every mutator's name, as PoC 2 and the trial's reports use them.
let names =
    set
        [
            // + - * / %
            "Arithmetic"
            // &&& ||| ^^^ <<< >>>
            "Bitwise"
            // true <-> false
            "Boolean"
            // < <= > >=, boundary and negation
            "Comparison"
            // an if condition negated
            "Conditional"
            // = <>
            "Equality"
            // && ||
            "Logical"
            // List.min <-> max, head <-> last, filter removed, and others
            "ModuleFunction"
            // Some x -> None
            "Option"
            // Ok <-> Error
            "Result"
            // a string literal emptied
            "String"
        ]
