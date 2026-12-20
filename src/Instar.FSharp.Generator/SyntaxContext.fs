/// Questions about where a syntax node sits: inside a quotation or a `[<Literal>]`, under `open Checked`, in
/// resumable code, in which binding.
module Instar.FSharp.Generator.SyntaxContext

open System
open System.Collections.Generic
open FSharp.Compiler.Syntax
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
/// Conditional doesn't negate it as a whole.
let rec isComparisonOrLogic (file: SourceFile) (e: SynExpr) =
    match e with
    | SynExpr.App(isInfix = false; funcExpr = SynExpr.App(isInfix = true; funcExpr = f)) ->
        match operatorIdent f with
        | Some id ->
            let t = slice file id.idRange

            Mutators.relationalOperators.Contains t
            || Mutators.logicalReplacements.ContainsKey t
        | None -> false
    | SynExpr.Const(SynConst.Bool _, _) -> true
    | SynExpr.App(funcExpr = SynExpr.Ident id) when id.idText = "not" -> true
    | SynExpr.Paren(expr = inner) -> isComparisonOrLogic file inner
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
