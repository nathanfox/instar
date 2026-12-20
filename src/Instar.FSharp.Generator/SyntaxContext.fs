/// Questions about where a syntax node sits: inside a quotation or a `[<Literal>]`, under `open Checked`, in
/// resumable code, in which binding.
module Instar.FSharp.Generator.SyntaxContext

open System
open System.Collections.Generic
open FSharp.Compiler.Syntax
open FSharp.Compiler.SyntaxTrivia
open FSharp.Compiler.Text
open Instar.FSharp.Generator.Source
open Instar.FSharp.Generator.TypedIndex

/// Inside a quotation `<@ ... @>`, which must stay as written.
let inQuotation (path: SyntaxVisitorPath) =
    path
    |> List.exists (function
        | SyntaxNode.SynExpr(SynExpr.Quote _) -> true
        | _ -> false)

/// Inside a binding with a `[<Literal>]` attribute, whose value must stay a constant.
let inLiteral (path: SyntaxVisitorPath) =
    path
    |> List.exists (function
        | SyntaxNode.SynBinding(SynBinding(attributes = attrs)) ->
            attrs
            |> List.exists (fun l ->
                l.Attributes
                |> List.exists (fun a ->
                    (List.last a.TypeName.LongIdent).idText.StartsWith("Literal", StringComparison.Ordinal)))
        | _ -> false)

/// Inside an interpolated string's hole, where a single-quoted string's holes can't hold a `""` literal (FS3373).
let inInterpolatedString (path: SyntaxVisitorPath) =
    path
    |> List.exists (function
        | SyntaxNode.SynExpr(SynExpr.InterpolatedString _) -> true
        | _ -> false)

/// `raise`, `Operators.raise` or `raise<_>`. (FSharp.Core's `failwith`, `invalidArg` and the like don't hit the
/// compiler's bug: checked in a sample on 2026-12-19.)
let rec private isRaiseFunction (e: SynExpr) =
    match e with
    | SynExpr.Ident id -> id.idText = "raise"
    | SynExpr.LongIdent(longDotId = SynLongIdent(id = ids)) -> (List.last ids).idText = "raise"
    | SynExpr.TypeApp(expr = inner) -> isRaiseFunction inner
    | _ -> false

let private pipeOperator (e: SynExpr) =
    match e with
    | SynExpr.Ident id
    | SynExpr.LongIdent(longDotId = SynLongIdent(id = [ id ])) -> id.idText
    | _ -> ""

/// `raise x`, `raise <| x` or `x |> raise`.
let private isRaise (e: SynExpr) =
    match e with
    | SynExpr.App(isInfix = false; funcExpr = f) when isRaiseFunction f -> true
    | SynExpr.App(isInfix = false; funcExpr = SynExpr.App(isInfix = true; funcExpr = op; argExpr = f)) when
        pipeOperator op = "op_PipeLeft" && isRaiseFunction f
        ->
        true
    | SynExpr.App(isInfix = false; funcExpr = SynExpr.App(isInfix = true; funcExpr = op); argExpr = f) when
        pipeOperator op = "op_PipeRight" && isRaiseFunction f
        ->
        true
    | _ -> false

/// Whether the value of `child` is used by the expression around it (an argument, a CE's `return`, a tuple's
/// element, a condition), rather than being a statement or the result of a function, a lambda, a binding or a `try`.
/// `ancestors` are `child`'s, its parent first. Unknown parents count as using it.
let rec private valueUsed (child: SynExpr) (ancestors: SyntaxVisitorPath) =
    let is (e: SynExpr) = obj.ReferenceEquals(e, child)

    match ancestors with
    | SyntaxNode.SynExpr parent :: rest ->
        match parent with
        | SynExpr.Paren _
        | SynExpr.Typed _
        | SynExpr.LetOrUse _ -> valueUsed parent rest
        | SynExpr.IfThenElse(ifExpr = condition) -> is condition || valueUsed parent rest
        | SynExpr.Sequential(expr1 = first) -> not (is first) && valueUsed parent rest
        | SynExpr.Match(expr = scrutinee) -> is scrutinee || valueUsed parent rest
        // A loop's condition, bounds and sequence are used; its body is a statement.
        | SynExpr.While(whileExpr = condition) -> is condition
        | SynExpr.For(identBody = from; toBody = upTo) -> is from || is upTo
        | SynExpr.ForEach(enumExpr = items) -> is items
        | SynExpr.TryWith _
        | SynExpr.TryFinally _
        | SynExpr.Lambda _
        | SynExpr.MatchLambda _
        | SynExpr.Do _ -> false
        | _ -> true
    | SyntaxNode.SynMatchClause(SynMatchClause(whenExpr = guard)) :: _ when guard |> Option.exists is -> true
    | SyntaxNode.SynMatchClause _ :: SyntaxNode.SynExpr parent :: rest ->
        match parent with
        // A `function`'s arm is a lambda's result, and a handler's starts with nothing on the stack.
        | SynExpr.MatchLambda _
        | SynExpr.TryWith _ -> false
        | _ -> valueUsed parent rest
    // A local `let`'s value is evaluated where the `let` is: `(1, (let x = raise e in x))` uses it.
    | SyntaxNode.SynBinding _ :: SyntaxNode.SynExpr(SynExpr.LetOrUse _ as parent) :: rest -> valueUsed parent rest
    // A module-level or class binding's value, a member's body, a module-level `do`.
    | _ -> false

/// `e` is a `raise` whose value is used (`inUsedRaise`); `path` is its ancestors.
let isUsedRaise (path: SyntaxVisitorPath) (e: SynExpr) = isRaise e && valueUsed e path

/// Inside the argument of a `raise` whose value is used (`async { return raise (E "m") }`, `f (raise x)`). F#'s
/// compiler (SDK 10.0.405, Debug and Release) emits invalid IL for `raise` of a branching expression there: the code
/// compiles and throws `InvalidProgramException` when run. Every site's rendering branches (`if instarOn ...`), so a
/// site there would break the code with no mutant active. A `raise` that is a statement or a function's result is fine.
let inUsedRaise (path: SyntaxVisitorPath) =
    let rec search (ancestors: SyntaxVisitorPath) =
        match ancestors with
        | SyntaxNode.SynExpr e :: rest when isRaise e -> valueUsed e rest || search rest
        | _ :: rest -> search rest
        | [] -> false

    search path

/// True when an enclosing module or namespace opens FSharp.Core's `Checked` operators before `site`, so a replacement
/// operator must be the checked one even when the original (`/`, which Checked doesn't define) resolved to the default
/// operators. The open may be written `Microsoft.FSharp.Core.Operators.Checked` or any shorter tail of it, down to
/// `Checked`; a user's own module named `Checked` under another name (`MyLib.Checked`) doesn't count.
let checkedInScope (path: SyntaxVisitorPath) (site: range) =
    let checkedModule = "Microsoft.FSharp.Core.Operators.Checked"

    let opensChecked (decls: SynModuleDecl list) =
        decls
        |> List.exists (function
            | SynModuleDecl.Open(
                target = SynOpenDeclTarget.ModuleOrNamespace(longId = SynLongIdent(id = ids)); range = r) when
                Position.posLt r.End site.Start
                ->
                let name = ids |> List.map _.idText |> String.concat "."

                name = checkedModule
                || checkedModule.EndsWith("." + name, StringComparison.Ordinal)
            | _ -> false)

    path
    |> List.exists (function
        | SyntaxNode.SynModule(SynModuleDecl.NestedModule(decls = decls)) -> opensChecked decls
        | SyntaxNode.SynModuleOrNamespace(SynModuleOrNamespace(decls = decls)) -> opensChecked decls
        | _ -> false)

/// A binding's name, when its head is a name (`f`, `x`, `Type.Member`, `this.Member`).
let private nameOf (b: SynBinding) =
    match b with
    | SynBinding(headPat = SynPat.LongIdent(longDotId = SynLongIdent(id = ids))) -> Some (List.last ids).idText
    | SynBinding(headPat = SynPat.Named(ident = SynIdent(id, _))) -> Some id.idText
    | _ -> None

/// The name of the innermost enclosing named binding, or "".
let bindingName (path: SyntaxVisitorPath) =
    path
    |> List.tryPick (function
        | SyntaxNode.SynBinding b -> nameOf b
        | _ -> None)
    |> Option.defaultValue ""

/// The name of the outermost enclosing `inline` binding, if any, as source code writes it (`+.`, not `op_PlusDot`).
/// Its body, local functions included, is inlined into callers, even in other assemblies, so a compile error a mutant
/// causes there names this function, or sits on a line that calls it.
let inlineFunction (path: SyntaxVisitorPath) =
    path
    |> List.rev
    |> List.tryPick (function
        | SyntaxNode.SynBinding(SynBinding(isInline = true) as b) -> nameOf b
        | _ -> None)
    |> Option.map PrettyNaming.ConvertValLogicalNameToDisplayNameCore

/// Whether the innermost enclosing binding is `inline`, as PoC 2 decided it (part of `Site.Generic`). A local function
/// inside an inline function isn't counted, though it's inlined too; rollback covers it through `inlineFunction`.
let bindingIsInline (path: SyntaxVisitorPath) =
    path
    |> List.tryPick (function
        | SyntaxNode.SynBinding(SynBinding(isInline = inl)) -> Some inl
        | _ -> None)
    |> Option.defaultValue false

/// Inside a `lazy` whose value isn't held at module or type level: one in a function, lambda, object expression,
/// member, or a class's instance `let` or auto-property, which is evaluated per call or per object rather than once per
/// process (M2 decision D2). It's a hint, not a promise: an object holding the `lazy` may itself be cached for the
/// process (Argu keeps its parsers in a `static let`), so the host runs such a mutant warm first and moves it to a fresh
/// process when its site didn't run.
let inInstanceLazy (path: SyntaxVisitorPath) =
    let isFunction (b: SynBinding) =
        match b with
        | SynBinding(headPat = SynPat.LongIdent(argPats = SynArgPats.Pats(_ :: _))) -> true
        | SynBinding(headPat = SynPat.LongIdent(argPats = SynArgPats.NamePatPairs(pats = _ :: _))) -> true
        | _ -> false

    // From the innermost `lazy` outward: the first holder decides.
    let rec holder (nodes: SyntaxNode list) =
        match nodes with
        | [] -> false
        | SyntaxNode.SynExpr(SynExpr.Lambda _ | SynExpr.MatchLambda _ | SynExpr.ObjExpr _) :: _ -> true
        | SyntaxNode.SynBinding b :: _ when isFunction b -> true
        | SyntaxNode.SynMemberDefn(SynMemberDefn.Member _) :: _ -> true
        | SyntaxNode.SynMemberDefn(SynMemberDefn.LetBindings(isStatic = isStatic)) :: _ -> not isStatic
        | SyntaxNode.SynMemberDefn(SynMemberDefn.AutoProperty(isStatic = isStatic)) :: _ -> not isStatic
        | SyntaxNode.SynModule(SynModuleDecl.Let _) :: _ -> false
        | _ :: rest -> holder rest

    match
        path
        |> List.skipWhile (function
            | SyntaxNode.SynExpr(SynExpr.Lazy _) -> false
            | _ -> true)
    with
    | [] -> false
    | _lazy :: outer -> holder outer

/// The first and last line of the top-level declaration holding a node at `r`: the outermost enclosing binding (a
/// module's `let`, a type's member or `let`), else the innermost member or module declaration (an auto-property, a
/// `do`), else `r` itself. A mutant is in a changed-code run's scope when these lines overlap a changed one (M2 D5).
let topLevelLines (path: SyntaxVisitorPath) (r: range) =
    let outermostBinding =
        path
        |> List.rev
        |> List.tryPick (function
            | SyntaxNode.SynBinding b -> Some b.RangeOfBindingWithRhs
            | _ -> None)

    let declaration () =
        path
        |> List.tryPick (function
            | SyntaxNode.SynMemberDefn m -> Some m.Range
            | SyntaxNode.SynModule m -> Some m.Range
            | _ -> None)

    match outermostBinding |> Option.orElseWith declaration with
    | Some d -> d.StartLine, d.EndLine
    | None -> r.StartLine, r.EndLine

/// The operator of an infix application's function part: `+` in `a + b`.
let operatorIdent (e: SynExpr) =
    match e with
    | SynExpr.Ident id -> Some id
    | SynExpr.LongIdent(longDotId = SynLongIdent(id = [ id ])) -> Some id
    | _ -> None

/// An operator written in parentheses as a value, `(+)` or `( + )`: FCS parses it as the ident `op_Addition` over the
/// `+` alone, the parentheses kept as trivia. `( * )` (written so because `(*` opens a comment) parses as a slice's
/// `*` in parentheses, with no bounds: its ident is `op_Multiply` over the `*`. Not an infix operator (whose trivia has
/// no parentheses), nor `op_Addition` written as a name, nor a qualified `Operators.(+)`.
let (|OperatorValue|_|) (e: SynExpr) =
    match e with
    | SynExpr.LongIdent(
        longDotId = SynLongIdent(id = [ id ]; trivia = [ Some(IdentTrivia.OriginalNotationWithParen _) ])) -> Some id
    | SynExpr.Paren(expr = SynExpr.IndexRange(expr1 = None; expr2 = None; opm = star)) when
        star.StartLine = star.EndLine && star.EndColumn - star.StartColumn = 1
        ->
        Some(Ident("op_Multiply", star))
    | _ -> None

/// The result of a match arm, or of an `if` branch that has an `else` (M6's Empty): the arm's or branch's expression
/// itself, in parentheses, or the last expression of a sequence or a `let` body there. `path` is the expression's
/// ancestors, its parent first.
let rec isBranchResult (path: SyntaxVisitorPath) (expr: SynExpr) =
    let is (e: SynExpr) = obj.ReferenceEquals(e, expr)

    match path with
    | SyntaxNode.SynMatchClause(SynMatchClause(resultExpr = r)) :: _ -> is r
    | SyntaxNode.SynExpr(SynExpr.IfThenElse(thenExpr = t; elseExpr = Some e)) :: _ -> is t || is e
    | SyntaxNode.SynExpr(SynExpr.Paren(expr = inner) as parent) :: rest when is inner -> isBranchResult rest parent
    | SyntaxNode.SynExpr(SynExpr.Sequential(expr2 = last) as parent) :: rest when is last -> isBranchResult rest parent
    | SyntaxNode.SynExpr(SynExpr.LetOrUse letOrUse as parent) :: rest when is letOrUse.Body ->
        isBranchResult rest parent
    | _ -> false

/// A condition that another mutator already covers (a comparison, `&&` or `||`, a boolean literal, `not`), so
/// Conditional doesn't negate it as a whole. With `operatorValues` (M6 D1), a comparison passed as a value and applied
/// to both operands, `(=) x 0`, counts as `x = 0` does.
let rec isComparisonOrLogic (operatorValues: bool) (file: SourceFile) (e: SynExpr) =
    match e with
    | SynExpr.App(isInfix = false; funcExpr = SynExpr.App(isInfix = true; funcExpr = f)) ->
        match operatorIdent f with
        | Some id ->
            let t = slice file id.idRange

            Mutators.relationalOperators.Contains t
            || Mutators.logicalReplacements.ContainsKey t
        | None -> false
    | SynExpr.App(isInfix = false; funcExpr = SynExpr.App(isInfix = false; funcExpr = OperatorValue id)) when
        operatorValues
        ->
        Mutators.relationalOperators.Contains(slice file id.idRange)
    | SynExpr.Const(SynConst.Bool _, _) -> true
    | SynExpr.App(funcExpr = SynExpr.Ident id) when id.idText = "not" -> true
    | SynExpr.Paren(expr = inner) -> isComparisonOrLogic operatorValues file inner
    | _ -> false

/// The words that mark resumable code.
let resumableWords =
    [
        "__useResumableCode"
        "__stateMachine"
        "__resumeAt"
        "__resumableEntry"
        "ResumableCode"
    ]

/// Real-world trial: resumable code (task-like builders, FsToolkit) compiles to a state machine only when the
/// intrinsics appear exactly as written: `if __useResumableCode then` with a switch around the condition gave FS3512
/// "This state machine is not statically compilable". Returns a test, cached per binding, of whether a binding's
/// text uses any of them.
let resumableTest (file: SourceFile) =
    let cache = Dictionary<Key, bool>()

    fun (b: SynBinding) ->
        let r = b.RangeOfBindingWithRhs

        match cache.TryGetValue(keyOf r) with
        | true, v -> v
        | _ ->
            let text = slice file r

            let v =
                resumableWords
                |> List.exists (fun w -> text.Contains(w, StringComparison.Ordinal))

            cache[keyOf r] <- v
            v
