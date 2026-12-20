/// The mutator registry: PoC 2's eleven mutators, ported unchanged in M1 (decision D1), and M6's. The names, what each
/// replaces, and the replacement tables. `instar.json`'s `mutators` object switches them by these names, which are also
/// the reports' `mutatorName`.
module Instar.FSharp.Generator.Mutators

/// One mutator: its name and a one-line description of what it changes.
type Mutator = { Name: string; Description: string }

/// Every mutator, in name order.
let all =
    [
        {
            Name = "Arithmetic"
            Description =
                "+ - * / % swapped (+ and -, * and /, % to *), filtered by the operand types; passed as values too ((+))"
        }
        {
            Name = "Bitwise"
            Description = "&&& and ||| swapped, ^^^ to &&&, <<< and >>> swapped; passed as values too ((|||))"
        }
        {
            Name = "Boolean"
            Description = "true and false swapped"
        }
        {
            Name = "Comparison"
            Description = "< <= > >= moved across the boundary and negated; passed as values too ((<) 0)"
        }
        {
            Name = "Conditional"
            Description = "an if, elif, while or when condition negated, unless it's already a comparison or logic"
        }
        {
            Name = "Empty"
            Description =
                "string x to \"\", and a list, array, sequence or string name returned from a match arm or branch to the empty value of its type ([], [||], Seq.empty, \"\")"
        }
        {
            Name = "Equality"
            Description = "= and <> swapped; passed as values too ((=) x)"
        }
        {
            Name = "Logical"
            Description = "&& and || swapped"
        }
        {
            Name = "Format"
            Description =
                "a format string's or an interpolated string's text removed, its placeholders kept in order (\"one: %d\" to \"%d\", $\"n: {x}\" to $\"{x}\")"
        }
        {
            Name = "List"
            Description = "a @ b to a and to b, and h :: t to t"
        }
        {
            Name = "ModuleFunction"
            Description = "List, Seq and Array functions swapped (min and max, head and last, filter removed, ...)"
        }
        {
            Name = "Numeric"
            Description =
                "a numeric literal where a value goes increased by one (0 to 1, -1 to 0, 1.5 to 2.5, 1<m> to 2<m>), not an operand of an operator Arithmetic, Comparison or Bitwise changes"
        }
        {
            Name = "Option"
            Description = "Some x to None, and None to Some"
        }
        {
            Name = "Result"
            Description = "Ok x to Error, and Error x to Ok"
        }
        {
            Name = "String"
            Description = "a string literal emptied, or an empty one filled"
        }
        {
            Name = "StringMethod"
            Description =
                "System.String methods swapped (ToUpper and ToLower, TrimStart and TrimEnd, StartsWith and EndsWith, PadLeft and PadRight, IndexOf and LastIndexOf), case and trim calls removed (s.Trim() to s), and a String method's StringComparison and StringSplitOptions arguments swapped (OrdinalIgnoreCase and Ordinal, RemoveEmptyEntries and None)"
        }
    ]

/// Every mutator's name, as reports use them.
let names = all |> List.map _.Name |> set

/// PoC 2's eleven mutators, which M1 ported: `tools/poc-parity` compares the generator with PoC 2 on these alone.
let classic =
    set
        [
            "Arithmetic"
            "Bitwise"
            "Boolean"
            "Comparison"
            "Conditional"
            "Equality"
            "Logical"
            "ModuleFunction"
            "Option"
            "Result"
            "String"
        ]

/// Infix operator -> its replacements, in the order their mutants are numbered. A comparison gets a boundary
/// mutant and a negation mutant.
let operatorReplacements: Map<string, string list> =
    Map
        [
            "+", [ "-" ]
            "-", [ "+" ]
            "*", [ "/" ]
            "/", [ "*" ]
            "%", [ "*" ]
            "&&&", [ "|||" ]
            "|||", [ "&&&" ]
            "^^^", [ "&&&" ]
            "<<<", [ ">>>" ]
            ">>>", [ "<<<" ]
            "<", [ "<="; ">=" ]
            "<=", [ "<"; ">" ]
            ">", [ ">="; "<=" ]
            ">=", [ ">"; "<" ]
            "=", [ "<>" ]
            "<>", [ "=" ]
        ]

/// The arithmetic operators, whose swaps are filtered by operand type.
let arithmeticOperators = set [ "+"; "-"; "*"; "/"; "%" ]

/// The compiled name of each arithmetic operator: a non-primitive operand type must define the replacement's.
let compiledName: Map<string, string> =
    Map
        [
            "+", "op_Addition"
            "-", "op_Subtraction"
            "*", "op_Multiply"
            "/", "op_Division"
            "%", "op_Modulus"
        ]

/// The mutator that owns an infix operator in `operatorReplacements`.
let operatorMutator (op: string) =
    if arithmeticOperators.Contains op then
        "Arithmetic"
    elif op = "&&&" || op = "|||" || op = "^^^" || op = "<<<" || op = ">>>" then
        "Bitwise"
    elif op = "=" || op = "<>" then
        "Equality"
    else
        "Comparison"

/// The comparison and logic operators: a condition built from one is left to Comparison, Equality or Logical, not
/// negated as a whole by Conditional.
let relationalOperators = set [ "<"; "<="; ">"; ">="; "="; "<>" ]

/// `&&` and `||`, each to the other.
let logicalReplacements: Map<string, string> = Map [ "&&", "||"; "||", "&&" ]

/// Module function -> replacement, the same type by construction.
let moduleFunctionReplacements: Map<string, string> =
    let pairs =
        [
            "min", "max"
            "minBy", "maxBy"
            "head", "last"
            "tryHead", "tryLast"
            "sort", "sortDescending"
            "sortBy", "sortByDescending"
            "exists", "forall"
            "tryFind", "tryFindBack"
            "find", "findBack"
            "take", "skip"
            "takeWhile", "skipWhile"
        ]

    Map
        [
            for m in [ "List"; "Seq"; "Array" ] do
                for a, b in pairs do
                    yield $"{m}.{a}", $"{m}.{b}"
                    yield $"{m}.{b}", $"{m}.{a}"

                yield $"{m}.truncate", $"{m}.skip"
                yield $"{m}.rev", "id"
                yield $"{m}.distinct", "id"
                yield $"{m}.sum", $"{m}.max"
                yield $"{m}.filter", "(fun _ xs -> xs)"
            yield "Option.isSome", "Option.isNone"
            yield "Option.isNone", "Option.isSome"
        ]

/// M6's StringMethod: a `System.String` method -> the method it's swapped for, as Stryker.NET's StringMethodMutator
/// swaps them. The swap is kept only where the replacement has an overload with the same parameter types.
let stringMethodSwaps: Map<string, string> =
    let pairs =
        [
            "ToUpper", "ToLower"
            "ToUpperInvariant", "ToLowerInvariant"
            "TrimStart", "TrimEnd"
            "StartsWith", "EndsWith"
            "PadLeft", "PadRight"
            "IndexOf", "LastIndexOf"
        ]

    Map
        [
            for a, b in pairs do
                yield a, b
                yield b, a
        ]

/// The case and trim methods, whose call StringMethod also removes: `s.ToUpperInvariant()` to `s`, `s.Trim()` to `s`.
let stringMethodRemovals =
    set
        [
            "ToUpper"
            "ToLower"
            "ToUpperInvariant"
            "ToLowerInvariant"
            "Trim"
            "TrimStart"
            "TrimEnd"
        ]

/// M6's StringMethod: an enum value passed to a `System.String` method -> (its enum's full name, the value it's swapped
/// for). `StringComparison`'s ignore-case values and their case-sensitive ones, and `StringSplitOptions`'
/// `RemoveEmptyEntries` and `None`, each to the other.
let enumArgumentSwaps: Map<string, string * string> =
    let pairs =
        [
            "System.StringComparison", "OrdinalIgnoreCase", "Ordinal"
            "System.StringComparison", "CurrentCultureIgnoreCase", "CurrentCulture"
            "System.StringComparison", "InvariantCultureIgnoreCase", "InvariantCulture"
            "System.StringSplitOptions", "RemoveEmptyEntries", "None"
        ]

    Map
        [
            for enum, a, b in pairs do
                yield a, (enum, b)
                yield b, (enum, a)
        ]

/// The `Seq` functions that take only the sequence (the others take one argument before it). They're rendered
/// through `instarSeq1`, the rest through `instarSeq2`.
let seqUnaryFunctions =
    set
        [
            "min"
            "max"
            "head"
            "last"
            "tryHead"
            "tryLast"
            "sort"
            "sortDescending"
            "rev"
            "distinct"
            "sum"
        ]
