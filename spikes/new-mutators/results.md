# New mutators: spikes and counts (M6 T1)

Run on 2026-12-19 with `spikes/new-mutators/run.sh` (SDK 10.0.405, FCS 43.14.102, the four acceptance repositories at
their pins, the benchmark at 8f927c6). Three parts:

- `Count/` parses the code the acceptance runs mutate and walks its syntax tree as the generator does
  (`ParsedInput.fold`; quotations and `[<Literal>]` values skipped; attribute arguments and patterns aren't visited),
  and counts where each new mutator would apply. Numeric literals are classified by M6 decision D2's rule; a literal
  counts as once per process when it's in a module-level or static value or a module-level `do`, with no function,
  lambda, object expression, member or computation expression in between (an approximation: a module-level
  `task { }` runs once, but counts as per use).
- `Count typed probe.fsx` type-checks `probe.fsx` and prints what the typed tree records at each kind of new site.
- `Shapes/` is code instrumented by hand as the generator would render each new mutant (the switch operators in an
  operator module, the `(if instarOn n then ... else ...)` wraps), in a library built in Debug with warnings as errors,
  called from another assembly with no mutant active and with each mutant active.

## The count

Numeric literals by D2's rule, and the other groups. The numeric counts are exact for the syntax tree; the typed
filters (a literal's type, resumable code) can only lower them. "Untyped" counts are upper bounds.

| | Mutants now | Literals: operands of a mutated operator (left alone) | Literals in value positions, per call or per object | Literals in value positions, once per process | Operators as values | `string x` | Match arms returning a bare name (Empty, untyped) | `a @ b` | `h :: t` | Format strings with text to remove | Interpolated strings with text to remove | String method names (untyped) | Enum arguments |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Argu | 569 | 64 | 54 | 1 | 1 | 1 | 40 | 0 | 4 | 26 | 3 | 6 | 2 |
| FsToolkit | 609 | 12 | 14 | 0 | 0 | 0 | 38 | 33 | 10 | 1 | 0 | 0 | 0 |
| FSharpx.Collections | 3,623 | 993 | 381 | 13 | 4 | 1 | 469 | 5 | 158 | 8 | 0 | 0 | 0 |
| FSharpLint | 2,206 | 107 | 106 | 143 | 8 | 4 | 187 | 42 | 108 | 11 | 60 | 74 | 6 |
| EdgeCases | 231 | 59 | 21 | 4 | 1 | 2 | 3 | 3 | 2 | 4 | 2 | 3 | 2 |

- **D2 holds.** Its rule leaves 394 of FSharpx's literals (the lexical count was 1,452; 993 are operands of operators
  already mutated), 249 of FSharpLint's, 55 of Argu's and 14 of FsToolkit's: about 11% more mutants on FSharpx,
  FSharpLint, Argu and the benchmark, 2% on FsToolkit.
- **FSharpLint's literals cost more than their number.** 143 of its 249 run once per process, so each mutant needs a
  process of its own (M2 D2), the dearest kind. 97 are in `Rules/Identifiers.fs`
  (`let TupleCommaSpacing = identifier 1`, a numbered identifier for each rule), and 39 are operator precedences in
  `Framework/HintParser.fs`'s module-level `do` (`addInfixOperator ":=" 3 Associativity.Right`), code M2 already found
  expensive (15 minutes for its 42 mutants). Whether the tests notice a change there is for the audit to say; the
  volume session measures the cost.
- **Empty can't be counted without types.** 469 of FSharpx's match arms end in a bare name, but Empty only applies where
  that name is a list, an array, a sequence or a string; the typed rule decides, and the volume session after T3
  counts what it gives.
- **The rest are small:** operators as values 0 to 8 a repository, mostly `(=)` passed to a function; `::` 158 on
  FSharpx and 108 on FSharpLint; format and interpolated strings 71 on FSharpLint; string method names 74 on FSharpLint
  (an upper bound: the receiver's type isn't known here). Format strings passed through a parameter (Argu's
  `Printf.ksprintf ... fmt`) aren't literals, so they get no mutant and aren't counted.

## What the typed tree records

From `probe.fsx`:

| Site | Recorded |
|---|---|
| `List.fold (+) Money.Zero xs` | A compiler-generated lambda around a call to `Money.op_Addition (Money, Money)` (and FSharp.Core's `Operators.op_Addition`), at the range of the `+` itself |
| `List.fold (+) 0 xs` | `Operators.op_Addition (int, int)` at the `+` |
| `List.fold (+) LanguagePrimitives.GenericZero xs` in an inline function | `Operators.op_Addition (^b, ^a)`: generic operands |
| `List.reduce (+) [ "a"; "b" ]` | `Operators.op_Addition (string, string)` |
| `List.fold (+) 0 xs` under `open Checked` | `Operators.Checked.op_Addition (int, int)` |
| `List.filter ((<) 0)` | `Operators.op_LessThan (int, int)` |
| `s.ToUpperInvariant()`, `s.Trim().TrimStart('x')`, `s.IndexOf("ab", StringComparison.Ordinal)`, `s.StartsWith "a"` | `System.String.<method>` with the overload's argument types, over the call's range |
| `acc`, `xs`, `words` returned from a match arm or branch | Their types: `'a list`, `int array`, `int seq`, `string array` |
| `a @ b` | `Operators.op_Append ('a list, 'a list)` |
| `h :: t` | The union case `op_ColonColon` of `List<'a>`, over the whole expression |

So an operator used as a value gets the same typed facts, at the same range, as an infix operator: the generator's
operand-type filter (no `-` on `Money` or strings) and its `open Checked` handling apply unchanged. String methods can
be confirmed by their declaring type, and Empty can choose `[]`, `[||]`, `Seq.empty` or `""` by type.

## The shapes

40 of 40 as expected (`Shapes/Run`): each shape compiles in Debug with warnings as errors, returns what the original
code returns with no mutant active, and changes with its mutant active, called from another assembly.

| Mutator | Shapes checked |
|---|---|
| Numeric | `-1` to `0`; `0` to `1` in a match arm; `1.0<m>` to `2.0<m>`; `1.5m` to `2.5m`; `1uy` to `2uy`; a range bound; an index; a constructor argument |
| Empty | `string n` to `""`; a list to `[]` in a recursive function; an array to `[\|\|]`; a sequence to `Seq.empty`; a string array to `[\|\|]` |
| List | `a @ b` to `a` and to `b` through a generated operator `@.!`, which keeps `@`'s precedence and associativity in `smaller @ [ x ] @ larger`; `h :: acc` to `acc`; the inner `::` of a chain to its tail |
| Format | `sprintf "one: %d"` to `"%d"`, `"two: %d,%d"` to `"%d%d"` and `failwithf "bad: %s"` to `"%s"`, by switching the literal where the format goes: F# still types it as a format; interpolated strings, typed (`$"%d{x} items"`) included |
| Operators as values | `(+)` to `(-)` at `int`, through the same generated operator as an infix site; in an inline generic function used from another assembly at `int` and `float`; under `open Checked`, where overflow is still checked with no mutant active; `((<) 0)` to `((<=) 0)` and `((>=) 0)`; `((=) 3)` to `((<>) 3)`; `(+)` on `Money` left alone |
| StringMethod | `ToUpperInvariant()` and `Trim()` removed (in a chain too); `TrimStart` to `TrimEnd`; `IndexOf` to `LastIndexOf` with a `StringComparison`; `StartsWith` to `EndsWith` without parentheses; `OrdinalIgnoreCase` to `Ordinal` and `RemoveEmptyEntries` to `None` as switched arguments, which still pick the right overload, one flag of two included |

**Found on the way:** a literal in a module-level value (`let width = 1.0<m>`) is computed once, when the module
initializes, so switching its mutant on later changes nothing in that process. The first run of the shapes failed on
five such values for that reason; as functions they pass. The generator must mark such literals as once per process,
as it already marks module-level code for the other mutators (M2 D2), or their mutants would survive falsely.

## For the tasks

- **T2 (Numeric):** D2's rule as decided; literals in module-level and static values run in a fresh process.
- **T3 (Empty):** decide by the typed tree's type at the result; count with types in the volume session.
- **T4 (List):** `@` as a generated operator with its operands as replacements; `::` as a wrap. When `::` chains
  (`1 :: 2 :: rest`), the outer site's replacement (`2 :: rest`) holds the inner site, but the renderer inserts a
  replacement as plain text (`switchChain`), rendering only the original with its nested sites: T4 must render the
  replacement's sites too, or mutate only the innermost `::` of a chain. The shapes checked the inner site alone.
- **T5 (Format):** switch the format literal in place.
- **T6 (operators as values):** the existing operator splice and typed facts, unchanged.
- **T7 (StringMethod):** confirm `System.String` as the declaring type before switching a method; enum arguments
  switched in place.
