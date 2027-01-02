# Mutators

Instar has sixteen mutators, all on by default. Each one makes a fixed set of changes, from the tables on this page.
Nothing is random and nothing is searched for: the same code always gets the same mutants, in the same order. The
report names each mutant's mutator (`mutatorName`).

- [Switching a mutator off](#switching-a-mutator-off)
- [How a mutant is chosen](#how-a-mutant-is-chosen)
- [Code that's never mutated](#code-thats-never-mutated)
- [Operators](#operators): Arithmetic, Bitwise, Comparison, Equality, Logical
- [Conditions](#conditions): Boolean, Conditional
- [Literals](#literals): Numeric, String, Format
- [Values](#values): Empty, List, Option, Result
- [Functions and methods](#functions-and-methods): ModuleFunction, StringMethod
- [How this compares with other tools](#how-this-compares-with-other-tools)

## Switching a mutator off

In `instar.json`, by name. Names are case-sensitive; an unknown name is an error that lists the known ones.

```json
{
  "mutators": { "Numeric": false, "String": false }
}
```

A mutator left out of `mutators` stays on.

## How a mutant is chosen

- **A fixed table.** Each site's mutants come from its mutator's table. Most sites get one mutant; a comparison gets
  two (`<` to `<=` and to `>=`), and so does `a @ b` (to `a` and to `b`).
- **The compiler confirms the site.** Instar reads the typed tree as well as the syntax, so it changes only what it's
  sure of: an operator must be FSharp.Core's (a `+` you define, or one opened from another module, is left alone);
  `Some`, `None`, `Ok`, `Error` and `::` must be FSharp.Core's cases, not your own of the same name; a literal must
  be a constant the compiler sees.
- **Types filter some changes.** Arithmetic keeps a swap only where the operand types support the replacement (see
  [Arithmetic's types](#arithmetics-types)); StringMethod keeps a swap only where the other method has an overload
  with the same parameter types; Empty changes only the types it has an empty value for.
- **One line.** Most sites get a mutant only when they fit on one line: a literal, an interpolated string, a
  condition, a union case, `h :: t`, `string x`, a module function's name, a String method's call, and the whole of
  `a && b` or `a || b`. The other operators, `a @ b` included, are also mutated in an expression that spans lines.
- **What doesn't compile is rolled back.** Instar compiles every mutant into one instrumented build. A mutant that
  breaks the build anyway (code in an `inline` function used from another assembly, say) is removed and reported as a
  compile error, and the rest build without it.

## Code that's never mutated

No mutator changes:

- quotations (`<@ ... @>`);
- `[<Literal>]` values;
- patterns, attributes and enum case values, which must stay constants;
- bindings that define resumable code (task-like builders written with `__stateMachine`, `__resumeAt`,
  `ResumableCode` and the other intrinsics), which compile to a state machine only as written. Code that uses
  `task { }` or a builder like it is mutated as usual;
- the argument of a `raise` whose value is used (`return raise e`, `f (raise e)`): F#'s compiler turns a branch there
  into invalid IL. A `raise` that is a statement or a function's result is mutated as usual.

## Operators

| Operator | Mutants | Mutator |
|---|---|---|
| `+` | `-` | Arithmetic |
| `-` | `+` | Arithmetic |
| `*` | `/` | Arithmetic |
| `/` | `*` | Arithmetic |
| `%` | `*` | Arithmetic |
| `&&&` | `\|\|\|` | Bitwise |
| `\|\|\|` | `&&&` | Bitwise |
| `^^^` | `&&&` | Bitwise |
| `<<<` | `>>>` | Bitwise |
| `>>>` | `<<<` | Bitwise |
| `<` | `<=`, `>=` | Comparison |
| `<=` | `<`, `>` | Comparison |
| `>` | `>=`, `<=` | Comparison |
| `>=` | `>`, `<` | Comparison |
| `=` | `<>` | Equality |
| `<>` | `=` | Equality |
| `&&` | `\|\|` | Logical |
| `\|\|` | `&&` | Logical |

A comparison's first mutant moves the boundary (`<` to `<=`); its second negates it (`<` to `>=`).

**Operators passed as values** get the same mutants from the same mutators: `List.fold (+) 0 xs` to
`List.fold (-) 0 xs`, `List.filter ((<) 0)` to `(<=)` and to `(>=)`, `List.filter ((=) x)` to `(<>)`. Switching
Arithmetic off switches `(+)` off too. `(&&)` and `(||)` as values aren't mutated, nor is a qualified
`Operators.(+)`.

### Arithmetic's types

| Operand types | Swaps kept |
|---|---|
| Primitive numbers (`int`, `float`, `decimal`, `bigint`, ...) | All |
| Numbers with a unit of measure (`float<m>`) | `+` and `-` only, as `*` and `/` change the unit |
| Other types | Only where the type defines the replacement: `+` to `-` needs `op_Subtraction`. So a string's `+` is left alone, and so is a `Money` type that defines only `+` |
| Generic (an `inline` function's `^T`) | All; the compiler decides at each call, and a mutant that doesn't compile is rolled back |

Under `open Checked`, the replacement is checked too: `a + b` to `a - b` still throws on overflow.

## Conditions

| Mutator | Original | Mutant |
|---|---|---|
| Boolean | `true` | `false` |
| Boolean | `false` | `true` |
| Conditional | `if c`, `elif c`, `while c`, `when c` | `not (c)` in its place |

Conditional leaves a condition alone when it's already a comparison, an equality or a logical expression
(`if x < 0`, `if a && b`): Comparison, Equality and Logical mutate those, and negating the whole would test the same
thing again. It also leaves `true`, `false` and a condition that starts with `not` alone. What's inside the `not` gets
its own mutants, as in `if not (x < 0)`, but `if not found` or `if not (isValid x)` gets none: a [known
limit](../CHANGELOG.md#known-limits).

## Literals

### Numeric

A number in a value position goes up by one and keeps its type. Value positions are wherever an expression goes: a
binding's value, a branch's or match arm's result, a function or method argument, a record or union field, a
collection element, an index (`xs[2]`) and a range's ends (`[ 3 .. 8 ]`). Patterns and attributes aren't.

| Type | Example | Mutant | No mutant when |
|---|---|---|---|
| `int` | `0`, `-1`, `41` | `1`, `0`, `42` | `Int32.MaxValue` |
| `int64` | `5L` | `6L` | the type's largest value |
| `uint32` | `5u` | `6u` | the type's largest value |
| `uint64` | `5UL` | `6UL` | the type's largest value |
| `int16` | `5s` | `6s` | the type's largest value |
| `uint16` | `5us` | `6us` | the type's largest value |
| `byte` | `5uy` | `6uy` | `255uy` |
| `sbyte` | `5y` | `6y` | the type's largest value |
| `nativeint`, `unativeint` | `5n`, `5un` | `6n`, `6un` | the type's largest value |
| `float` | `1.5`, `2.0e3` | `2.5`, `2001.0` | adding one gives infinity or changes nothing (`1e300`) |
| `float32` | `1.5f` | `2.5f` | as `float` |
| `decimal` | `1.5m` | `2.5m` | `Decimal.MaxValue` |
| With a unit of measure | `1.0<m>` | `2.0<m>` | as its number type; the unit is kept as written |
| `bigint`, `BigRational` | `1I`, `1N` | none | always |

The mutant is written in decimal, so `0x1F` becomes `32`.

A number that's an operand of an operator Arithmetic, Comparison or Bitwise changes is left to that operator:
`n - 1` gets `n + 1`, not `n - 2`, and `i < 0` gets `i <= 0` and `i >= 0`, not `i < 1`. The operator's mutants test
the same thing. If that mutator is off, or the operator gets no mutant (`2.0 * d` where `d` has a unit), the number
gets its own. Equality's operands always do: `n = 0` gets `n <> 0` from Equality and `n = 1` from Numeric, which test
different things.

### String

| Original | Mutant |
|---|---|
| `"text"` | `""` |
| `""` | `"Instar was here"` |

Verbatim and triple-quoted strings likewise. A format string is Format's, not String's.

### Format

A format string (a literal the compiler types as a format, as `sprintf`, `printfn`, `failwithf` and the like take)
loses its text and keeps its placeholders, in order. So does an interpolated string.

| Original | Mutant |
|---|---|
| `sprintf "one: %d" n` | `sprintf "%d" n` |
| `sprintf "two: %d,%d" a b` | `sprintf "%d%d" a b` |
| `printfn "done"` | `printfn ""` |
| `$"n: {x}!"` | `$"{x}"` |
| `$"%d{n} items"` | `$"%d{n}"` |

`%%` is text and goes with the rest. A string with nothing but placeholders gets no mutant. In a string that starts
with `$$`, the holes stay but a placeholder before one goes (`$$"""n: %%d{{n}}"""` to `$$"""{{n}}"""`).

## Values

### Empty

| Original | Mutant |
|---|---|
| `string x` | `""` (`System.String.Empty` inside an interpolated string's hole) |
| A list named as a branch's or match arm's result (`\| [] -> acc`) | `[]` |
| A one-dimensional array, likewise | `[\|\|]` |
| A `seq`, likewise | `Seq.empty` |
| A string, likewise | `""` |

Only a name is replaced, not a call's result or an expression. Other types (`ResizeArray`, `Map`, `Set`, arrays of
more than one dimension) get no mutant.

### List

| Original | Mutants |
|---|---|
| `a @ b` | `a`, `b` |
| `h :: t` | `t` |

### Option and Result

| Mutator | Original | Mutant |
|---|---|---|
| Option | `Some x` | `None` |
| Option | `None` | `Some(Unchecked.defaultof<_>)` |
| Result | `Ok x` | `Error(Unchecked.defaultof<_>)` |
| Result | `Error e` | `Ok(Unchecked.defaultof<_>)` |

`Unchecked.defaultof<_>` is the type's default value: `0`, `false`, or `null` for a reference type. Only the short
names are mutated, not `Option.Some x`, and `ValueSome` and `ValueNone` aren't.

## Functions and methods

### ModuleFunction

For each of `List`, `Seq` and `Array`, written with the module's name (`List.min xs`, `xs |> Seq.head`):

| Original | Mutant |
|---|---|
| `min`, `max` | each other |
| `minBy`, `maxBy` | each other |
| `head`, `last` | each other |
| `tryHead`, `tryLast` | each other |
| `sort`, `sortDescending` | each other |
| `sortBy`, `sortByDescending` | each other |
| `exists`, `forall` | each other |
| `tryFind`, `tryFindBack` | each other |
| `find`, `findBack` | each other |
| `take`, `skip` | each other |
| `takeWhile`, `skipWhile` | each other |
| `truncate` | `skip` |
| `rev` | `id` |
| `distinct` | `id` |
| `sum` | `max` |
| `filter` | removed (everything is kept) |

And `Option.isSome` and `Option.isNone`, each to the other.

### StringMethod

For methods `System.String` declares:

| Original | Mutant |
|---|---|
| `ToUpper`, `ToLower` | each other |
| `ToUpperInvariant`, `ToLowerInvariant` | each other |
| `TrimStart`, `TrimEnd` | each other |
| `StartsWith`, `EndsWith` | each other |
| `PadLeft`, `PadRight` | each other |
| `IndexOf`, `LastIndexOf` | each other |
| `s.ToUpper()`, `s.ToLower()`, their invariant forms, `s.Trim()`, `s.TrimStart()`, `s.TrimEnd()` | `s`: the call removed, a mutant beside the swap |
| `StringComparison.OrdinalIgnoreCase`, `Ordinal` | each other |
| `StringComparison.CurrentCultureIgnoreCase`, `CurrentCulture` | each other |
| `StringComparison.InvariantCultureIgnoreCase`, `InvariantCulture` | each other |
| `StringSplitOptions.RemoveEmptyEntries`, `None` | each other |

A swap is kept only where the other method has an overload with the same parameter types: `IndexOf(char,
StringComparison)` has no `LastIndexOf` counterpart, so it isn't swapped. The enum values are changed only as an
argument of a `System.String` method.

Of the mutators added in M6, StringMethod made the most equivalent mutants in the acceptance audit (4 of 10 sampled
survivors): a trim or a case change on text that has no whitespace or case to change. Expect to mark some of its
survivors as equivalent, or switch it off.

## How this compares with other tools

Read from each tool's documentation on 2026-12-26 ([sources](#sources)).

### Operators

| Change | Instar | Stryker (JS, .NET, Scala) | PIT (Java) | cargo-mutants (Rust) |
|---|---|---|---|---|
| Arithmetic | `+`↔`-`, `*`↔`/`, `%`→`*` | the same | the same (MATH, on by default) | two each: `+`→`-` and `*`, `/`→`%` and `*`, ... |
| `<` | `<=` and `>=` | the same | the same, as two default mutators | `==` and `>` |
| `=`, `<>` | swapped | swapped | swapped | swapped |
| `&&`, `\|\|` | swapped | swapped | none of its own | swapped |
| `true`, `false` | swapped | swapped | in PIT's ALL group only | none |
| A condition | negated | Stryker.NET negates it; StrykerJS replaces it with `true` and `false` | none of its own | a match guard to `true` and to `false` |
| `^` (bitwise) | `^^^`→`&&&` | Stryker.NET: `a^b`→`~(a^b)` | `^`→`&` | `^`→`&` and `\|` |

The operator tables agree almost everywhere, and Instar's matches PIT's MATH mutator and Stryker's Equality mutator
row for row. cargo-mutants makes no boundary mutant (`<` to `<=`), and doesn't replace `==` with a comparison: its
documentation says that gave false positives, as when an unsigned number is compared with 0.

### Literals

| Tool | Numbers | Strings |
|---|---|---|
| Instar | `n` to `n + 1`, on by default, in value positions only | `"x"` to `""`, `""` to `"Instar was here"` |
| Stryker (all three) | not mutated | `"x"` to `""`, `""` to `"Stryker was here!"` |
| PIT | INLINE_CONSTS, in the ALL group only: an `int` `1` to `0`, `-1` to `1`, `5` to `-1`, others `+ 1`; a `long` `1` to `0`, others `+ 1`; a `float` or `double` to `1.0`, or to `0.0` from `1.0` | a returned `String` to `""` (EMPTY_RETURNS) |
| PIT CRCR (experimental) | six mutants a constant: `1`, `0`, `-1`, `-c`, `c + 1`, `c - 1` | none |
| mutmut (Python) | `n` to `n + 1` | the text wrapped in `XX`: `"Foo"` to `"XXFooXX"` |
| cargo-mutants | not mutated; a function's whole body is replaced instead, by `0`, `1`, `-1` (signed), `0`, `1` (unsigned), `0.0`, `1.0`, `-1.0` (floats) | `""` and `"xyzzy"` |

String literals follow Stryker's convention. Numbers are where tools differ most: Stryker doesn't change them, PIT
does only when asked, and only mutmut does by default, with the same rule as Instar. A project coming from
Stryker.NET will see more mutants on literals than it's used to. M6 kept Numeric on by default after an audit: 2 of 22
sampled survivors were equivalent.

### What other tools do that Instar doesn't (yet)

- **Removing statements or bodies.** Stryker empties blocks and removes statements, PIT removes calls to `void`
  methods by default, and cargo-mutants' main kind of mutant replaces a function's body with a value of its return
  type. Statement removal is planned for v0.2.
- **Replacing a return value by its type.** PIT does it by default (a returned value to `""`, an empty collection,
  `false`, `true`, `null` or `0`), as does cargo-mutants (`Default::default()`, empty collections, `None`). Instar's
  Empty does it for lists, arrays, sequences and strings returned from a branch or match arm.
- **Unary operators.** PIT removes a negation by default (`-i` to `i`); Stryker swaps `-a` and `+a`.
- **Regular expressions.** All three Stryker implementations change regex patterns. F# code with regexes is rare in
  the repositories Instar is tested on, so it isn't planned.
- **More string methods.** Stryker.NET also replaces `Substring()` with `""` and `ElementAt()` with `'\0'`, and
  replaces `Trim()` with `""` where Instar removes the call.

### What Instar does that the others don't

Changes that come from F#: `Option` and `Result` cases swapped (cargo-mutants' closest is `Some` and `None` as a
function's return value), `@` and `::`, format strings and interpolated strings, operators passed as values, units
of measure kept on numbers, and Arithmetic filtered by the operand types.

### Sources

- PIT: [mutators](https://pitest.org/quickstart/mutators/).
- Stryker: [supported mutators](https://stryker-mutator.io/docs/mutation-testing-elements/supported-mutators/)
  (StrykerJS, Stryker.NET and Stryker4s) and
  [Stryker.NET's mutations](https://stryker-mutator.io/docs/stryker-net/mutations/).
- mutmut: [README](https://github.com/boxed/mutmut) and [documentation](https://mutmut.readthedocs.io/). They give
  the number and string rules above but not every operator.
- cargo-mutants: [mutation patterns](https://github.com/sourcefrog/cargo-mutants/blob/main/book/src/mutants.md).
