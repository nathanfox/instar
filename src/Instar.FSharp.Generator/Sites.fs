/// Mutation sites: where each mutator applies in one source file, picked from the untyped tree (exact token ranges)
/// and filtered by the typed tree (operand types, resolved operators, union cases). A site is data: rendering it into
/// the instrumented source is a separate step.
module Instar.FSharp.Generator.Sites

open System
open FSharp.Compiler.Symbols
open FSharp.Compiler.Syntax
open FSharp.Compiler.Text
open Instar.FSharp.Generator.Source
open Instar.FSharp.Generator.TypedIndex
open Instar.FSharp.Generator.SyntaxContext

/// A position as reports give it: 1-based line and 1-based column.
type Position = { Line: int; Column: int }

/// One mutant: what it replaces and with what. `End` is exclusive.
type Mutant =
    {
        Mutator: string
        /// The text reports show in place of `Original`.
        Replacement: string
        Start: Position
        End: Position
        Original: string
    }

/// How a site is rendered.
type SiteKind =
    /// An infix operator replaced by a generated switch operator. Each mutant's replacement is an operator; under
    /// `open Checked` (or when the original resolved to a checked operator) `+ - *` must call the checked ones.
    | Operator of operator: string * isChecked: bool
    /// `a && b` or `a || b` (the site's span), rebuilt around the operator at `OperatorStart..OperatorEnd`, since
    /// short-circuiting operators can't become functions.
    | Logical of operator: string * operatorStart: int * operatorEnd: int
    /// `Some x`, `None`, `Ok x` or `Error x`, wrapped in a switch.
    | UnionCase
    /// A `List`, `Array` or `Option` function, wrapped in a switch.
    | ModuleFunction
    /// A `Seq` function, switched through a generated inline helper (`instarSeq1` or `instarSeq2`) that keeps F#'s
    /// coercion of the argument to `seq<_>`.
    | SeqFunction of helper: string
    /// A string literal, wrapped in a switch.
    | StringLiteral
    /// A boolean literal, wrapped in a switch.
    | BooleanLiteral
    /// A numeric literal, wrapped in a switch (M6 D2).
    | NumericLiteral
    /// `string x`, or a name returned from a match arm or branch, wrapped in a switch whose mutant is the empty value
    /// of its type (M6's Empty).
    | EmptyValue
    /// `a @ b`'s operator replaced by a generated operator whose two mutants return `a` and `b` (M6's List).
    | Append
    /// `h :: t`, wrapped in a switch whose mutant is `t` (M6's List).
    | Cons
    /// A format string or an interpolated string, wrapped in a switch whose mutant keeps only its placeholders (M6's
    /// Format).
    | FormatText
    /// A `System.String` method call, or an enum value passed to one, wrapped in a switch (M6's StringMethod).
    | StringMethod
    /// A condition, negated by a switch.
    | Condition

/// A site: a span of the source and its mutants, numbered consecutively from the site's id when rendered.
type Site =
    {
        Kind: SiteKind
        /// Character offsets of the span the rendering replaces.
        Start: int
        End: int
        Mutants: Mutant list
        /// The innermost enclosing binding's name.
        Enclosing: string
        /// In an inline function, or an operator on generic operands: such a mutant can break callers in other
        /// assemblies, where errors carry the function's name but no marker. PoC 2's rule, kept for parity: only the
        /// innermost binding counts.
        Generic: bool
        /// The outermost enclosing `inline` function, if any: rollback maps an error in a caller, which names this
        /// function, to its sites, including those in its local functions.
        InlineFunction: string option
        /// Inside a `lazy` that's evaluated per call or per object, not once per process (`inInstanceLazy`).
        InstanceLazy: bool
        /// The first and last line of its top-level declaration (`topLevelLines`), for changed-code scope.
        Declaration: int * int
    }

/// Why a site wasn't placed.
type RefusalReason =
    /// Inside a binding that uses resumable code.
    | ResumableCode
    /// An operator the typed tree doesn't show as an operator call: a shadowing `let (+) a b = ...`, or a named
    /// argument `M(name = v)`, which parses as infix `=`.
    | NoOperatorCall
    /// An operator resolved from a module other than FSharp.Core's default and checked operators.
    | ForeignOperator of declaringModule: string
    /// A replacement operator the operand types don't support (units of measure, a type without the operator).
    | OperandType of operator: string * replacement: string
    /// `Some`, `None`, `Ok` or `Error` not shown as FSharp.Core's union case (a user's own case of that name).
    | UnconfirmedUnionCase
    /// A format string, which must stay a literal.
    | InFormatString
    /// `string x` not shown as a call of FSharp.Core's `string` (a user's own function of that name).
    | UnconfirmedStringFunction
    /// The argument of a `raise` whose value is used, where F#'s compiler mis-compiles a branch (no site of any kind
    /// inside it; `SyntaxContext.inUsedRaise`).
    | InUsedRaise
    /// A literal with no typed constant at its range: code the typed walk skips (the compiler-generated members of
    /// `TypedIndex.build`), or a declaration the node budget truncated. (Attribute arguments and enum values never get
    /// here: the syntax walk doesn't visit them.)
    | NoTypedConstant
    /// A string method swap whose replacement has no overload with the called one's parameter types
    /// (`IndexOf(char, StringComparison)` has no `LastIndexOf` counterpart).
    | NoMatchingOverload of method: string * replacement: string
    /// A site whose span partly overlaps an earlier one, or repeats one of the same kind.
    | OverlapsAnotherSite

/// A refused site: why, and where it starts.
type Refusal = { Reason: RefusalReason; At: Position }

/// The analysis of one source file.
type FileAnalysis =
    {
        File: SourceFile
        /// The sites, ordered by start, outer spans first.
        Sites: Site list
        Refusals: Refusal list
        /// Declarations whose typed walk stopped at the node budget.
        Truncated: string list
    }

/// What to look for.
type Options =
    {
        /// The mutators that place sites.
        Mutators: Set<string>
        /// Typed nodes one declaration may visit (`TypedIndex.build`).
        NodeBudget: int
        /// Operators passed as values (`List.fold (+) 0 xs`, `List.filter ((<) 0)`) get sites, from their operator's
        /// mutator (M6 D1). Off only to compare with PoC 2, which never placed them (`tools/poc-parity`).
        OperatorValues: bool
    }

/// Every mutator, operators as values included, and the default node budget.
let defaultOptions =
    {
        Mutators = Mutators.names
        NodeBudget = defaultNodeBudget
        OperatorValues = true
    }

/// The name used for a site's kind in Instar's own files.
let kindName kind =
    match kind with
    | Operator _ -> "op"
    | Logical _ -> "logic"
    | UnionCase -> "union"
    | ModuleFunction
    | SeqFunction _ -> "modulefn"
    | StringLiteral -> "string"
    | BooleanLiteral -> "bool"
    | NumericLiteral -> "numeric"
    | EmptyValue -> "empty"
    | Append -> "append"
    | Cons -> "cons"
    | FormatText -> "format"
    | StringMethod -> "stringmethod"
    | Condition -> "cond"

let private positionOf (r: range) =
    {
        Line = r.StartLine
        Column = r.StartColumn + 1
    }

let private mutant (file: SourceFile) (r: range) mutator replacement =
    {
        Mutator = mutator
        Replacement = replacement
        Start = positionOf r
        End =
            {
                Line = r.EndLine
                Column = r.EndColumn + 1
            }
        Original = slice file r
    }

/// A numeric constant, with or without a unit of measure.
let isNumericConstant (c: SynConst) =
    match c with
    | SynConst.Int32 _
    | SynConst.Int64 _
    | SynConst.UInt32 _
    | SynConst.UInt64 _
    | SynConst.Int16 _
    | SynConst.UInt16 _
    | SynConst.Byte _
    | SynConst.SByte _
    | SynConst.IntPtr _
    | SynConst.UIntPtr _
    | SynConst.Double _
    | SynConst.Single _
    | SynConst.Decimal _
    | SynConst.UserNum _
    | SynConst.Measure _ -> true
    | _ -> false

let private invariant = Globalization.CultureInfo.InvariantCulture

/// A floating-point value as F# source: `2.0`, not `2`, which would be an integer.
let private floatText (text: string) =
    if text.Contains '.' || text.Contains 'E' then
        text
    else
        text + ".0"

/// The Numeric mutant's text for a constant without its unit of measure: the value increased by one, as a literal of
/// the same type. None where that can't be written as such: the type's largest value, a float too large to change,
/// and the literals of other numeric types (`1I`, `1N`).
let numericReplacement (c: SynConst) =
    match c with
    | SynConst.Int32 v when v < Int32.MaxValue -> Some(string (v + 1))
    | SynConst.Int64 v when v < Int64.MaxValue -> Some $"{v + 1L}L"
    | SynConst.UInt32 v when v < UInt32.MaxValue -> Some $"{v + 1u}u"
    | SynConst.UInt64 v when v < UInt64.MaxValue -> Some $"{v + 1UL}UL"
    | SynConst.Int16 v when v < Int16.MaxValue -> Some $"{v + 1s}s"
    | SynConst.UInt16 v when v < UInt16.MaxValue -> Some $"{v + 1us}us"
    | SynConst.Byte v when v < Byte.MaxValue -> Some $"{v + 1uy}uy"
    | SynConst.SByte v when v < SByte.MaxValue -> Some $"{v + 1y}y"
    | SynConst.IntPtr v when v < Int64.MaxValue -> Some $"{v + 1L}n"
    | SynConst.UIntPtr v when v < UInt64.MaxValue -> Some $"{v + 1UL}un"
    | SynConst.Double v when Double.IsFinite(v + 1.0) && v + 1.0 <> v ->
        Some(floatText ((v + 1.0).ToString("R", invariant)))
    | SynConst.Single v when Single.IsFinite(v + 1.0f) && v + 1.0f <> v ->
        Some(floatText ((v + 1.0f).ToString("R", invariant)) + "f")
    | SynConst.Decimal v when v < Decimal.MaxValue -> Some((v + 1m).ToString(invariant) + "m")
    | _ -> None

/// A printf format's placeholders (`%d`, `%-5.2f`, `%*s`, `%A`), and `%%`, which is literal text.
let private formatPlaceholder =
    Text.RegularExpressions.Regex(@"%(?:%|[-+0 #]*(?:\*|\d+)?(?:\.(?:\*|\d+))?[a-zA-Z])")

/// The Format mutant of a format string's value: its placeholders in order, its text removed (`"one: %d"` to
/// `"%d"`, `"two: %d,%d"` to `"%d%d"`, `"done"` to `""`). None when nothing would change.
let formatReplacement (value: string) =
    let placeholders =
        formatPlaceholder.Matches value
        |> Seq.map _.Value
        |> Seq.filter (fun p -> p <> "%%")
        |> String.concat ""

    if placeholders = value then
        None
    else
        Some $"\"{placeholders}\""

/// The pieces of an interpolated string's parts that stay when its text goes: the opening delimiter (`$"`, `$@"`,
/// `$$"""`), each hole's braces with a typed placeholder before it (`%d{`), and the closing quotes, as many as opened
/// (a final `\"` is text). A placeholder counts only when its `%` isn't escaped (`%%d{` is the text `%d`).
let private openingDelimiter =
    Text.RegularExpressions.Regex("^(?<dollars>\\$+)@?(?<quotes>\"\"\"|\")|^@(?<dollars>\\$+)(?<quotes>\")")

let private holeStart =
    Text.RegularExpressions.Regex(@"(?<!%)(?:%%)*(?<placeholder>%[-+0 #]*\d*(?:\.\d+)?[a-zA-Z])?(?<braces>\{+)$")

let private holeEnd = Text.RegularExpressions.Regex(@"^\}+")

/// The Format mutant of a one-line interpolated string, from its source: the delimiters and the holes as written,
/// the text between them removed (`$"one: {x}!"` to `$"{x}"`, `$"%d{n} items"` to `$"%d{n}"`). `parts` are the parts'
/// source texts, which include the delimiters and braces, and `holes` the source between consecutive parts. None
/// when nothing would change.
let interpolatedReplacement (parts: string list) (holes: string list) =
    let last = parts.Length - 1
    let opening = openingDelimiter.Match(List.head parts)
    let quotes = opening.Groups["quotes"].Value
    // With `$$`, a placeholder needs `%%`: none is kept there, as an untyped hole takes any type.
    let singleDollar = opening.Groups["dollars"].Value.Length = 1

    let kept =
        parts
        |> List.mapi (fun i text ->
            let start = if i = 0 then opening.Value else ""
            let closing = if i > 0 then holeEnd.Match(text).Value else ""

            let nextHole =
                if i < last then
                    let m = holeStart.Match text

                    (if singleDollar then m.Groups["placeholder"].Value else "")
                    + m.Groups["braces"].Value
                else
                    ""

            let ending = if i = last then quotes else ""
            start + closing + nextHole + ending)

    let rebuilt =
        List.zip kept (holes @ [ "" ])
        |> List.map (fun (part, hole) -> part + hole)
        |> String.concat ""

    let original =
        List.zip parts (holes @ [ "" ])
        |> List.map (fun (part, hole) -> part + hole)
        |> String.concat ""

    if rebuilt = original then None else Some rebuilt

/// The operators a site may call: FSharp.Core's default and checked ones, or a statically resolved trait call ("").
let private knownOperatorModule (declaring: string) =
    declaring = ""
    || declaring = "Microsoft.FSharp.Core.Operators"
    || declaring = "Microsoft.FSharp.Core.Operators.Checked"

/// Removes sites that partly overlap an earlier one, and exact repeats of a span and kind. Returns the kept sites,
/// ordered by start with outer spans first, and the removed ones.
let dedupe (sites: Site list) =
    let clashes (site: Site) (k: Site) =
        (k.Start = site.Start && k.End = site.End && kindName k.Kind = kindName site.Kind)
        || (site.Start < k.End && site.Start > k.Start && site.End > k.End)
        || (k.Start < site.End && k.Start > site.Start && k.End > site.End)

    // Both lists are built last first.
    let kept, removed =
        sites
        |> List.sortBy (fun s -> s.Start, -s.End)
        |> List.fold
            (fun (kept, removed) site ->
                if List.exists (clashes site) kept then
                    kept, site :: removed
                else
                    site :: kept, removed)
            ([], [])

    List.rev kept, List.rev removed

/// Finds the sites of one implementation file, from its parse tree and its typed declarations.
let analyze
    (options: Options)
    (file: SourceFile)
    (parseTree: ParsedInput)
    (declarations: FSharpImplementationFileDeclaration list)
    : FileAnalysis =
    let index = TypedIndex.build options.NodeBudget declarations
    let sites = ResizeArray<Site>()
    let refusals = ResizeArray<Refusal>()
    let isResumable = resumableTest file

    let inResumable (path: SyntaxVisitorPath) =
        path
        |> List.exists (function
            | SyntaxNode.SynBinding b -> isResumable b
            | _ -> false)

    let enabled mutator = options.Mutators.Contains mutator

    let refuse reason (r: range) =
        refusals.Add { Reason = reason; At = positionOf r }

    let addSite (path: SyntaxVisitorPath) kind (r: range) (mutants: Mutant list) generic =
        let s, e = span file r

        sites.Add
            {
                Kind = kind
                Start = s
                End = e
                Mutants = mutants
                Enclosing = bindingName path
                // Any site inside an inline function can break callers in other assemblies (an operator's new SRTP
                // constraint, List.sum -> List.max adding comparison).
                Generic = generic || bindingIsInline path
                InlineFunction = inlineFunction path
                InstanceLazy = inInstanceLazy path
                Declaration = topLevelLines path r
            }

    /// A site whose rendering wraps the span `r` in a switch, with one mutant replacing all of it.
    let wrap path kind (r: range) mutator replacement =
        if enabled mutator then
            addSite path kind r [ mutant file r mutator replacement ] false

    let condition path (c: SynExpr) =
        if
            enabled "Conditional"
            && c.Range.StartLine = c.Range.EndLine
            && not (isComparisonOrLogic options.OperatorValues file c)
        then
            addSite path Condition c.Range [ mutant file c.Range "Conditional" $"not ({slice file c.Range})" ] false

    /// The typed call of an infix operator: at the application `a op b`.
    let infixCall (appRange: range) =
        factsAt index appRange
        |> List.tryPick (function
            | OperatorCall(_, types, declaring) -> Some(types, declaring)
            | _ -> None)

    /// The typed call of an operator passed as a value (`(+)`, whose ident is `op_Addition`): at the operator itself
    /// when it isn't applied (the compiler wraps it in a lambda), else at the application of it that takes its
    /// operands (`(<) 0`, `(+) a b`). `ancestors` are the operator expression's, its parent first. Only a call of the
    /// same operator counts.
    let valueCall (operator: Ident) (opExpr: SynExpr) (ancestors: SyntaxVisitorPath) =
        let rec applications (e: SynExpr) (ancestors: SyntaxVisitorPath) =
            match ancestors with
            | SyntaxNode.SynExpr(SynExpr.App(isInfix = false; funcExpr = f; range = r) as app) :: rest when
                obj.ReferenceEquals(f, e)
                ->
                r :: applications app rest
            | _ -> []

        operator.idRange :: applications opExpr ancestors
        |> List.tryPick (fun r ->
            factsAt index r
            |> List.tryPick (function
                | OperatorCall(name, types, declaring) when name = operator.idText -> Some(types, declaring)
                | _ -> None))

    /// What an operator of `operatorReplacements` gets, decided without recording anything from its typed call
    /// (`infixCall` or `valueCall`): the replacements kept, and why the others aren't. No replacement kept means no
    /// site.
    let operatorDecision (opText: string) fact =
        // The generated operator must call exactly what the site resolved to.
        match fact with
        | None -> [], [ NoOperatorCall ]
        | Some(_, declaring) when not (knownOperatorModule declaring) -> [], [ ForeignOperator declaring ]
        | Some(operandTypes, _) ->
            let kept, refused =
                Mutators.operatorReplacements[opText]
                |> List.partition (fun repl ->
                    not (Mutators.arithmeticOperators.Contains opText)
                    || TypeFilters.arithmeticAllowed opText repl operandTypes)

            kept, refused |> List.map (fun repl -> OperandType(opText, repl))

    /// An operator of `operatorReplacements`, infix or passed as a value, given its typed call: a site that replaces
    /// the operator alone with a generated one, so `(+)` renders as `( +.! )`.
    let operatorSite path (operator: Ident) (opText: string) fact =
        let kept, refusals = operatorDecision opText fact

        for reason in refusals do
            refuse reason operator.idRange

        match fact with
        | Some(operandTypes, declaring) when not kept.IsEmpty ->
            let isChecked =
                declaring = "Microsoft.FSharp.Core.Operators.Checked"
                || checkedInScope path operator.idRange

            let mutator = Mutators.operatorMutator opText

            addSite
                path
                (Operator(opText, isChecked))
                operator.idRange
                (kept |> List.map (mutant file operator.idRange mutator))
                (operandTypes |> List.exists TypeFilters.isGenericParameter)
        | _ -> ()

    /// M6 D1: an operator passed as a value, `(+)` (its ident `op_Addition`, the parentheses trivia), by its operator's
    /// mutator, with the infix operator's table and filters. `( + )` and `( * )` too; `op_Addition` written as a name,
    /// a qualified `Operators.(+)` and the operators outside the table (`(&&)`, `(~-)`, `(@)`) are left alone.
    let operatorValue path (opExpr: SynExpr) (operator: Ident) =
        let opText = slice file operator.idRange

        if
            options.OperatorValues
            && Mutators.operatorReplacements.ContainsKey opText
            && enabled (Mutators.operatorMutator opText)
        then
            operatorSite path operator opText (valueCall operator opExpr path)

    let infix path (operator: Ident) (appRange: range) =
        let opText = slice file operator.idRange

        match Mutators.operatorReplacements.TryFind opText with
        | Some _ when enabled (Mutators.operatorMutator opText) ->
            operatorSite path operator opText (infixCall appRange)
        | Some _ -> ()
        | None ->
            match Mutators.logicalReplacements.TryFind opText with
            | Some replacement when enabled "Logical" && appRange.StartLine = appRange.EndLine ->
                let os, oe = span file operator.idRange

                addSite
                    path
                    (Logical(opText, os, oe))
                    appRange
                    [ mutant file operator.idRange "Logical" replacement ]
                    false
            | _ -> ()

    /// M6's List: `a @ b` to `a` and to `b`, `h :: t` to `t`, each confirmed by the typed tree (FSharp.Core's `@`,
    /// the list's cons case). Each mutant spans the whole expression. True when the operator is one of these.
    let listOperator path (operator: Ident) (left: SynExpr) (right: SynExpr) (appRange: range) =
        match slice file operator.idRange with
        | "@" ->
            if enabled "List" then
                let declaring =
                    factsAt index appRange
                    |> List.tryPick (function
                        | OperatorCall("op_Append", _, declaring) -> Some declaring
                        | _ -> None)

                match declaring with
                | None -> refuse NoOperatorCall operator.idRange
                | Some d when not (knownOperatorModule d) -> refuse (ForeignOperator d) operator.idRange
                | Some _ ->
                    addSite
                        path
                        Append
                        operator.idRange
                        [
                            mutant file appRange "List" (slice file left.Range)
                            mutant file appRange "List" (slice file right.Range)
                        ]
                        false

            true
        | "::" ->
            // The tail goes into the switch as written, so it must fit on the line.
            if enabled "List" && appRange.StartLine = appRange.EndLine then
                let confirmed =
                    factsAt index appRange
                    |> List.exists (function
                        | TypedFact.UnionCase(t, c) ->
                            t = "Microsoft.FSharp.Collections.FSharpList`1"
                            && (c = "op_ColonColon" || c = "Cons")
                        | _ -> false)

                if confirmed then
                    wrap path Cons appRange "List" (slice file right.Range)
                else
                    refuse UnconfirmedUnionCase appRange

            true
        | _ -> false

    // M6 D2: a literal that's an operand of an operator another mutator changes (`n - 1`, `i < 0`, and passed as a
    // value, `((<) 0)`) is left to that operator's mutants, which test the same boundary. Equality isn't among them:
    // `n = 0` to `n <> 0` tests another thing than `n = 1`.
    let operandOfChangedOperator (path: SyntaxVisitorPath) (expr: SynExpr) =
        // Changed only if the operator gets a site: a refused one (`*` on a unit of measure, a user's operator, no
        // typed call) leaves its operands to Numeric.
        let changes (id: Ident) call =
            let text = slice file id.idRange
            let mutator = Mutators.operatorMutator text

            Mutators.operatorReplacements.ContainsKey text
            && mutator <> "Equality"
            && enabled mutator
            && (let kept, _ = operatorDecision text (call ()) in not kept.IsEmpty)

        let changedBy (op: SynExpr) (appRange: range) =
            operatorIdent op
            |> Option.exists (fun id -> changes id (fun () -> infixCall appRange))

        // `opExpr` an operator value, `ancestors` its own.
        let valueChangedBy (opExpr: SynExpr) (ancestors: SyntaxVisitorPath) =
            match opExpr with
            | OperatorValue id -> options.OperatorValues && changes id (fun () -> valueCall id opExpr ancestors)
            | _ -> false

        match path with
        // An operator value's first operand, `(<) 0`: App(op, 0).
        | SyntaxNode.SynExpr(SynExpr.App(isInfix = false; funcExpr = OperatorValue _ as op; argExpr = a)) :: _ when
            obj.ReferenceEquals(a, expr)
            ->
            valueChangedBy op path
        // Its second, `(+) n 1`: App(App(op, n), 1).
        | SyntaxNode.SynExpr(SynExpr.App(
            isInfix = false
            funcExpr = SynExpr.App(isInfix = false; funcExpr = OperatorValue _ as op) as inner
            argExpr = a)) :: _ when obj.ReferenceEquals(a, expr) -> valueChangedBy op (SyntaxNode.SynExpr inner :: path)
        // The right operand: App(App(op, left, isInfix = true), right), the application `infix` is given.
        | SyntaxNode.SynExpr(SynExpr.App(
            isInfix = false; funcExpr = SynExpr.App(isInfix = true; funcExpr = op); argExpr = a; range = appRange)) :: _ when
            obj.ReferenceEquals(a, expr)
            ->
            changedBy op appRange
        // The left operand: App(op, left, isInfix = true), inside that application.
        | SyntaxNode.SynExpr(SynExpr.App(isInfix = true; funcExpr = op; argExpr = a)) :: SyntaxNode.SynExpr(SynExpr.App(
            isInfix = false; range = appRange)) :: _ when obj.ReferenceEquals(a, expr) -> changedBy op appRange
        | _ -> false

    /// M6's StringMethod: a call of a `System.String` instance method of the swap or removal tables, at the
    /// application `r` of `funcExpr` (`s.ToUpperInvariant`, `String.Join(" ", xs).Trim`), whose last name is the
    /// method. Confirmed by the typed tree's call there. The swap keeps the call as written with the method renamed,
    /// when the replacement has an overload with the same parameter types; a case or trim call's removal leaves the
    /// receiver. Each mutant spans the whole call, which must be on one line, as it's written into the switch.
    let stringMethod path (funcExpr: SynExpr) (method: Ident) (r: range) =
        let name = method.idText
        let swap = Mutators.stringMethodSwaps.TryFind name
        let removes = Mutators.stringMethodRemovals.Contains name

        if (swap.IsSome || removes) && r.StartLine = r.EndLine then
            let called =
                factsAt index r
                |> List.tryPick (function
                    | StringMethodCall m when m.CompiledName = name && m.IsInstanceMember -> Some m
                    | _ -> None)

            match called with
            | Some m ->
                let before =
                    slice file (Range.mkRange r.FileName funcExpr.Range.Start method.idRange.Start)

                let after = slice file (Range.mkRange r.FileName method.idRange.End r.End)

                let swapped =
                    match swap with
                    | Some replacement when TypeFilters.hasMatchingOverload m replacement ->
                        Some(before + replacement + after)
                    | Some replacement ->
                        refuse (NoMatchingOverload(name, replacement)) method.idRange
                        None
                    | None -> None

                let removed =
                    if removes then
                        Some(before.TrimEnd().TrimEnd('.').TrimEnd())
                    else
                        None

                match List.choose id [ swapped; removed ] with
                | [] -> ()
                | replacements ->
                    addSite path StringMethod r (replacements |> List.map (mutant file r "StringMethod")) false
            | None -> ()

    /// The call `expr` is an argument of: `M(expr)`, `M(a, expr)`, `M expr`, or as one flag of `|||` there
    /// (`M(a, x ||| expr)`). `path` is `expr`'s ancestors, its parent first. None when it isn't an argument.
    let argumentOf (path: SyntaxVisitorPath) (expr: SynExpr) =
        let isOr (f: SynExpr) =
            operatorIdent f |> Option.exists (fun id -> slice file id.idRange = "|||")

        let rec up (e: SynExpr) (path: SyntaxVisitorPath) =
            let is (x: SynExpr) = obj.ReferenceEquals(x, e)

            match path with
            // The left flag: App(App(|||, left, isInfix = true), right).
            | SyntaxNode.SynExpr(SynExpr.App(isInfix = true; funcExpr = f; argExpr = a) as inner) :: SyntaxNode.SynExpr(SynExpr.App(
                isInfix = false; funcExpr = outerFunc) as outer) :: rest when
                is a && isOr f && obj.ReferenceEquals(outerFunc, inner)
                ->
                up outer rest
            // The right flag.
            | SyntaxNode.SynExpr(SynExpr.App(
                isInfix = false; funcExpr = SynExpr.App(isInfix = true; funcExpr = f); argExpr = a) as outer) :: rest when
                is a && isOr f
                ->
                up outer rest
            | SyntaxNode.SynExpr(SynExpr.Tuple(exprs = es) as tuple) :: (SyntaxNode.SynExpr(SynExpr.Paren(expr = inner)) :: _ as rest) when
                List.exists is es && obj.ReferenceEquals(inner, tuple)
                ->
                up tuple rest
            | SyntaxNode.SynExpr(SynExpr.Paren(expr = inner) as paren) :: rest when is inner -> up paren rest
            | SyntaxNode.SynExpr(SynExpr.App(isInfix = false; argExpr = a; range = r)) :: _ when is a -> Some r
            | _ -> None

        up expr path

    /// M6's StringMethod: an enum value of its table passed to a `System.String` method, instance or static
    /// (`String.Equals(a, b, StringComparison.OrdinalIgnoreCase)`, `s.Split(' ', StringSplitOptions.RemoveEmptyEntries)`),
    /// confirmed by the typed tree's constant of that enum and its call of the method. The value is switched in place,
    /// so the call still picks its overload.
    let enumArgument path (expr: SynExpr) (ids: Ident list) (r: range) =
        let last = List.last ids
        let enumName, replacement = Mutators.enumArgumentSwaps[last.idText]

        let isEnumConstant =
            factsAt index r
            |> List.exists (function
                | Constant t -> fullName t = enumName
                | _ -> false)

        let toStringMethod () =
            argumentOf path expr
            |> Option.exists (fun call ->
                factsAt index call
                |> List.exists (function
                    | StringMethodCall _ -> true
                    | _ -> false))

        if isEnumConstant && toStringMethod () then
            let prefix = slice file (Range.mkRange r.FileName r.Start last.idRange.Start)
            wrap path StringMethod r "StringMethod" (prefix + replacement)

    let numeric path (expr: SynExpr) (c: SynConst) (r: range) =
        if not (operandOfChangedOperator path expr) then
            if
                factsAt index r
                |> List.exists (function
                    | Constant _ -> true
                    | _ -> false)
            then
                let text =
                    match c with
                    // `1.0<m>` to `2.0<m>`: the unit as written.
                    | SynConst.Measure(constant = inner; constantRange = cr) ->
                        numericReplacement inner
                        |> Option.map (fun t -> t + slice file (Range.mkRange r.FileName cr.End r.End))
                    | _ -> numericReplacement c

                text |> Option.iter (wrap path NumericLiteral r "Numeric")
            else
                refuse NoTypedConstant r

    /// Empty's empty string: `""`, or `System.String.Empty` in an interpolated string's hole, where a single-quoted
    /// string can't hold a `""` literal.
    let emptyString path =
        if inInterpolatedString path then
            "System.String.Empty"
        else
            "\"\""

    let unionCase path (r: range) (case: string) (unionName: string) mutator replacement =
        if enabled mutator then
            let confirmed =
                factsAt index r
                |> List.exists (function
                    | TypedFact.UnionCase(t, c) -> c = case && t = unionName
                    | _ -> false)

            if confirmed then
                wrap path UnionCase r mutator replacement
            else
                refuse UnconfirmedUnionCase r

    let option = "Microsoft.FSharp.Core.FSharpOption`1"
    let result = "Microsoft.FSharp.Core.FSharpResult`2"

    let expression path (expr: SynExpr) =
        match expr with
        // ---- infix operators: a op b
        // ---- h :: t, which parses as one infix application to a tuple: App(op_ColonColon, (h, t))
        | SynExpr.App(isInfix = true; funcExpr = f; argExpr = SynExpr.Tuple(exprs = [ head; tail ]); range = r) when
            operatorIdent f |> Option.exists (fun id -> slice file id.idRange = "::")
            ->
            operatorIdent f
            |> Option.iter (fun id -> listOperator path id head tail r |> ignore)

        | SynExpr.App(
            isInfix = false
            funcExpr = SynExpr.App(isInfix = true; funcExpr = f; argExpr = left)
            argExpr = right
            range = appRange) ->
            operatorIdent f
            |> Option.iter (fun id ->
                if not (listOperator path id left right appRange) then
                    infix path id appRange)

        // ---- an operator passed as a value: (+), ((<) 0), (+) a b (M6 D1)
        | OperatorValue id -> operatorValue path expr id

        // ---- System.String methods (M6's StringMethod): s.Trim(), s.StartsWith "a", String.Join(" ", xs).ToUpper()
        | SynExpr.App(
            isInfix = false
            funcExpr = (SynExpr.LongIdent(longDotId = SynLongIdent(id = _ :: _ :: _ as ids)) | SynExpr.DotGet(
                longDotId = SynLongIdent(id = ids))) as f
            range = r) when enabled "StringMethod" && not ids.IsEmpty -> stringMethod path f (List.last ids) r

        // ---- Some x / Ok x / Error x
        | SynExpr.App(isInfix = false; funcExpr = SynExpr.Ident id; range = r) when
            (id.idText = "Some" || id.idText = "Ok" || id.idText = "Error")
            && r.StartLine = r.EndLine
            ->
            match id.idText with
            | "Some" -> unionCase path r "Some" option "Option" "None"
            | "Ok" -> unionCase path r "Ok" result "Result" "Error(Unchecked.defaultof<_>)"
            | _ -> unionCase path r "Error" result "Result" "Ok(Unchecked.defaultof<_>)"

        // ---- None
        | SynExpr.Ident id when id.idText = "None" ->
            unionCase path id.idRange "None" option "Option" "Some(Unchecked.defaultof<_>)"

        // ---- string x (M6's Empty)
        | SynExpr.App(isInfix = false; funcExpr = SynExpr.Ident id; range = r) when
            id.idText = "string" && r.StartLine = r.EndLine && enabled "Empty"
            ->
            if factsAt index r |> List.contains StringFunction then
                wrap path EmptyValue r "Empty" (emptyString path)
            else
                refuse UnconfirmedStringFunction r

        // ---- a name returned from a match arm or branch (M6's Empty): the empty value of its type, if it has one.
        // Names only: a call's result, `x :: xs` and literals are other mutators' (or no one's).
        | SynExpr.Ident id when enabled "Empty" && isBranchResult path expr ->
            factsAt index id.idRange
            |> List.tryPick (function
                | Name t -> TypeFilters.emptyValue t
                | _ -> None)
            |> Option.map (fun v -> if v = "\"\"" then emptyString path else v)
            |> Option.iter (wrap path EmptyValue id.idRange "Empty")

        // ---- an enum value passed to a System.String method (M6's StringMethod): StringComparison.Ordinal
        | SynExpr.LongIdent(longDotId = SynLongIdent(id = _ :: _ :: _ as ids); range = r) when
            enabled "StringMethod"
            && r.StartLine = r.EndLine
            && Mutators.enumArgumentSwaps.ContainsKey (List.last ids).idText
            ->
            enumArgument path expr ids r

        // ---- module functions
        | SynExpr.LongIdent(longDotId = lid; range = r) when r.StartLine = r.EndLine && enabled "ModuleFunction" ->
            let name = lid.LongIdent |> List.map _.idText |> String.concat "."

            match Mutators.moduleFunctionReplacements.TryFind name with
            | Some replacement when name.StartsWith("Seq.", StringComparison.Ordinal) ->
                // `(if c then Seq.max else Seq.min) xs` loses the list-to-seq coercion F# inserts only when a named
                // function is applied directly, so Seq swaps go through a generated inline helper whose input is a
                // flexible `#seq<'T>`. Real-world trial: PoC 2's lambda `unbox<seq<_>> (box xs)` cut the element
                // type off from the input, so `xs |> Seq.tryLast` became `'a option` and inference failed
                // downstream (Argu).
                let helper =
                    if Mutators.seqUnaryFunctions.Contains(name.Substring 4) then
                        "instarSeq1"
                    else
                        "instarSeq2"

                addSite path (SeqFunction helper) r [ mutant file r "ModuleFunction" replacement ] false
            | Some replacement -> wrap path ModuleFunction r "ModuleFunction" replacement
            | None -> ()

        // ---- string and boolean literals; a format string is Format's (M6), never String's
        | SynExpr.Const(SynConst.String(text, _, _), r) when
            r.StartLine = r.EndLine && (enabled "String" || enabled "Format")
            ->
            let facts = factsAt index r

            if facts |> List.contains FormatString then
                if enabled "String" then
                    refuse InFormatString r

                if enabled "Format" then
                    formatReplacement text |> Option.iter (wrap path FormatText r "Format")
            elif not (enabled "String") then
                ()
            elif
                facts
                |> List.exists (function
                    | Constant t -> fullName t = "System.String"
                    | _ -> false)
            then
                wrap path StringLiteral r "String" (if text = "" then "\"Instar was here\"" else "\"\"")
            else
                refuse NoTypedConstant r

        | SynExpr.Const(SynConst.Bool b, r) when enabled "Boolean" ->
            if
                factsAt index r
                |> List.exists (function
                    | Constant _ -> true
                    | _ -> false)
            then
                wrap path BooleanLiteral r "Boolean" (if b then "false" else "true")
            else
                refuse NoTypedConstant r

        // ---- interpolated strings (M6's Format): the text between the holes removed
        | SynExpr.InterpolatedString(parts, _, r) when r.StartLine = r.EndLine && enabled "Format" ->
            let ranges =
                parts
                |> List.choose (function
                    | SynInterpolatedStringPart.String(_, pr) -> Some pr
                    | SynInterpolatedStringPart.FillExpr _ -> None)

            let texts = ranges |> List.map (slice file)

            let holes =
                ranges
                |> List.pairwise
                |> List.map (fun (a, b) -> slice file (Range.mkRange r.FileName a.End b.Start))

            interpolatedReplacement texts holes
            |> Option.iter (wrap path FormatText r "Format")

        // ---- numeric literals (M6 D2)
        | SynExpr.Const(c, r) when isNumericConstant c && r.StartLine = r.EndLine && enabled "Numeric" ->
            numeric path expr c r

        | _ -> ()

        // ---- conditions (if / elif / while): negated as a whole when not already a comparison or logic
        match expr with
        | SynExpr.IfThenElse(ifExpr = c)
        | SynExpr.While(whileExpr = c) -> condition path c
        | _ -> ()

    let visit (path: SyntaxVisitorPath) (node: SyntaxNode) =
        match node with
        // Quotations and [<Literal>] values must stay as written: no site of any kind inside them.
        | _ when inQuotation path || inLiteral path -> ()
        // No site of any kind inside a used `raise`'s argument, refused once at the `raise`.
        | SyntaxNode.SynExpr e when isUsedRaise path e -> refuse InUsedRaise e.Range
        | _ when inUsedRaise path -> ()
        | SyntaxNode.SynBinding b when isResumable b && not (inResumable path) ->
            refuse ResumableCode b.RangeOfBindingWithRhs
        | SyntaxNode.SynExpr _
        | SyntaxNode.SynMatchClause _ when inResumable path -> ()
        | SyntaxNode.SynExpr expr -> expression path expr
        | SyntaxNode.SynMatchClause(SynMatchClause(whenExpr = Some c)) -> condition path c
        | _ -> ()

    ParsedInput.fold (fun () path node -> visit path node) () parseTree

    let kept, removed = dedupe (List.ofSeq sites)

    for s in removed do
        refusals.Add
            {
                Reason = OverlapsAnotherSite
                At = s.Mutants.Head.Start
            }

    {
        File = file
        Sites = kept
        Refusals = List.ofSeq refusals
        Truncated = index.Truncated
    }
