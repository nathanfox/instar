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
    /// A literal with no typed constant at its range: code the typed walk skips (the compiler-generated members of
    /// `TypedIndex.build`), or a declaration the node budget truncated. (Attribute arguments and enum values never get
    /// here: the syntax walk doesn't visit them.)
    | NoTypedConstant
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
    }

/// Every mutator, and the default node budget.
let defaultOptions =
    {
        Mutators = Mutators.names
        NodeBudget = defaultNodeBudget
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
            && not (isComparisonOrLogic file c)
        then
            addSite path Condition c.Range [ mutant file c.Range "Conditional" $"not ({slice file c.Range})" ] false

    let infix path (operator: Ident) (appRange: range) =
        let opText = slice file operator.idRange

        match Mutators.operatorReplacements.TryFind opText with
        | Some replacements when enabled (Mutators.operatorMutator opText) ->
            let fact =
                factsAt index appRange
                |> List.tryPick (function
                    | OperatorCall(_, types, declaring) -> Some(types, declaring)
                    | _ -> None)

            // The generated operator must call exactly what the site resolved to.
            match fact with
            | None -> refuse NoOperatorCall operator.idRange
            | Some(_, declaring) when not (knownOperatorModule declaring) ->
                refuse (ForeignOperator declaring) operator.idRange
            | Some(operandTypes, declaring) ->
                let kept =
                    replacements
                    |> List.filter (fun repl ->
                        let ok =
                            not (Mutators.arithmeticOperators.Contains opText)
                            || TypeFilters.arithmeticAllowed opText repl operandTypes

                        if not ok then
                            refuse (OperandType(opText, repl)) operator.idRange

                        ok)

                if not kept.IsEmpty then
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
        | SynExpr.App(isInfix = false; funcExpr = SynExpr.App(isInfix = true; funcExpr = f); range = appRange) ->
            operatorIdent f |> Option.iter (fun id -> infix path id appRange)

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

        // ---- string and boolean literals
        | SynExpr.Const(SynConst.String(text, _, _), r) when r.StartLine = r.EndLine && enabled "String" ->
            let facts = factsAt index r

            if facts |> List.contains FormatString then
                refuse InFormatString r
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
