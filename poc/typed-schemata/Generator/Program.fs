/// PoC 2 generator: FCS-driven mutant schemata for F#.
///
/// Loads every project under <root>/src with Ionide.ProjInfo, parses and type-checks it with FCS, picks mutation
/// sites from the untyped AST (exact token ranges) filtered by the typed tree (operand types), and writes:
///   <out>/files/<relative path>      instrumented copies of the source files that have sites
///   <out>/ops/<Project>.fs           the generated switch operators, compiled first (CompileBefore)
///   <out>/projects/<Project>.targets per-project MSBuild glue imported by instar.targets
///   <out>/manifest.json              one entry per mutant, positions in the ORIGINAL source
///   <out>/sites.json                 site id -> mutant ids + marker text, for mapping compile errors back
///
/// Splicing never moves operand text:
///   - operators:  a + b      ->  a +.!% b          (+.!% is a generated inline operator; the leading char keeps
///                                                    F#'s precedence and associativity)
///   - atoms:      "zero"     ->  (if instarOn 12 then "" else "zero")
///   - conditions: if c then  ->  if (instarOn 12 <> (c)) then
///
/// Usage: Generator --root <solution dir> --out <dir> [--drop <file of site ids>] [--first-id <n>]
module Instar.Generator

open System
open System.Collections.Generic
open System.IO
open System.Text
open System.Text.Json
open FSharp.Compiler.CodeAnalysis
open FSharp.Compiler.Symbols
open FSharp.Compiler.Syntax
open FSharp.Compiler.Text
open Ionide.ProjInfo

// ---------------------------------------------------------------- arguments

let argv = Environment.GetCommandLineArgs() |> Array.skip 1

let arg name =
    argv |> Array.tryFindIndex ((=) name) |> Option.map (fun i -> argv.[i + 1])

let root = Path.GetFullPath(arg "--root" |> Option.defaultWith (fun () -> failwith "--root is required"))
let outDir = Path.GetFullPath(arg "--out" |> Option.defaultWith (fun () -> failwith "--out is required"))

let dropped =
    match arg "--drop" with
    | Some f when File.Exists f -> File.ReadAllLines f |> Array.choose (fun l -> match Int32.TryParse(l.Trim()) with | true, v -> Some v | _ -> None) |> set
    | _ -> Set.empty

let rel (path: string) = Path.GetRelativePath(root, path).Replace('\\', '/')

// ---------------------------------------------------------------- mutation tables

/// Infix operator -> replacements. Comparisons get a boundary and a negation mutant.
let opTable =
    dict [
        "+", [ "-" ]; "-", [ "+" ]; "*", [ "/" ]; "/", [ "*" ]; "%", [ "*" ]
        "&&&", [ "|||" ]; "|||", [ "&&&" ]; "^^^", [ "&&&" ]; "<<<", [ ">>>" ]; ">>>", [ "<<<" ]
        "<", [ "<="; ">=" ]; "<=", [ "<"; ">" ]; ">", [ ">="; "<=" ]; ">=", [ ">"; "<" ]
        "=", [ "<>" ]; "<>", [ "=" ]
    ]

let arithOps = set [ "+"; "-"; "*"; "/"; "%" ]
let bitOps = set [ "&&&"; "|||"; "^^^"; "<<<"; ">>>" ]
let relOps = set [ "<"; "<="; ">"; ">="; "="; "<>" ]
let logicOps = dict [ "&&", "||"; "||", "&&" ]

let opCompiledName =
    dict [ "+", "op_Addition"; "-", "op_Subtraction"; "*", "op_Multiply"; "/", "op_Division"; "%", "op_Modulus" ]

/// Module function -> replacement (same type by construction).
let moduleFnTable =
    let pairs =
        [ "min", "max"; "minBy", "maxBy"; "head", "last"; "tryHead", "tryLast"; "sort", "sortDescending"
          "sortBy", "sortByDescending"; "exists", "forall"; "tryFind", "tryFindBack"; "find", "findBack"
          "take", "skip"; "takeWhile", "skipWhile" ]

    [ for m in [ "List"; "Seq"; "Array" ] do
          for a, b in pairs do
              yield $"{m}.{a}", $"{m}.{b}"
              yield $"{m}.{b}", $"{m}.{a}"
          yield $"{m}.truncate", $"{m}.skip"
          yield $"{m}.rev", "id"
          yield $"{m}.distinct", "id"
          yield $"{m}.sum", $"{m}.max"
          yield $"{m}.filter", "(fun _ xs -> xs)"
      yield "Option.isSome", "Option.isNone"
      yield "Option.isNone", "Option.isSome" ]
    |> dict

// ---------------------------------------------------------------- typed index

type TypedFact =
    | OpCall of name: string * argTypes: FSharpType list * declaring: string
    | ConstOf of FSharpType
    | UnionCase of typeName: string * caseName: string
    | Format

type Key = int * int * int * int

let keyOf (r: range) : Key = r.StartLine, r.StartColumn, r.EndLine, r.EndColumn

let fullName (t: FSharpType) =
    try
        let t = t.StripAbbreviations()
        if t.HasTypeDefinition then t.TypeDefinition.TryFullName |> Option.defaultValue "" else ""
    with _ -> ""

let buildTypedIndex (decls: FSharpImplementationFileDeclaration list) =
    let index = Dictionary<Key, ResizeArray<TypedFact>>()

    let add (r: range) fact =
        let k = keyOf r
        match index.TryGetValue k with
        | true, l -> l.Add fact
        | _ -> index.[k] <- ResizeArray [ fact ]

    // Guard against a pathological expression: each declaration may visit at most nodeBudget typed nodes.
    let nodeBudget = 2_000_000
    let mutable budget = nodeBudget

    let rec walk (e: FSharpExpr) =
        budget <- budget - 1
        if budget < 0 then raise (OperationCanceledException())
        try
            if (fullName e.Type).StartsWith "Microsoft.FSharp.Core.PrintfFormat" then add e.Range Format

            match e with
            | FSharpExprPatterns.Call(_, mfv, _, _, args) when mfv.CompiledName.StartsWith "op_" ->
                // Where the operator was resolved from: `open Checked` or a user module can shadow the default one.
                let declaring =
                    try
                        match mfv.DeclaringEntity with
                        | Some ent when ent.IsFSharpModule -> ent.FullName
                        | _ -> ""
                    with _ -> ""
                add e.Range (OpCall(mfv.CompiledName, args |> List.map (fun a -> a.Type), declaring))
            | FSharpExprPatterns.TraitCall(_, name, _, _, _, args) when name.StartsWith "op_" ->
                add e.Range (OpCall(name, args |> List.map (fun a -> a.Type), ""))
            | FSharpExprPatterns.Const(_, t) -> add e.Range (ConstOf t)
            | FSharpExprPatterns.NewUnionCase(t, case, _) -> add e.Range (UnionCase(fullName t, case.Name))
            | _ -> ()

            for s in e.ImmediateSubExpressions do
                walk s
        with
        | :? OperationCanceledException -> reraise ()
        | _ -> ()

    let rec walkDecl d =
        match d with
        | FSharpImplementationFileDeclaration.Entity(_, subs) -> List.iter walkDecl subs
        // Real-world trial: compiler-generated members (structural Equals, CompareTo, GetHashCode) have no user source
        // to mutate, and FCS's conversion of some never finishes: Argu's `Assignment`, a three-case union with
        // UseNullAsTrueValue, hung in its generated Equals.
        | FSharpImplementationFileDeclaration.MemberOrFunctionOrValue(v, _, _) when v.IsCompilerGenerated -> ()
        | FSharpImplementationFileDeclaration.MemberOrFunctionOrValue(v, _, body) ->
            budget <- nodeBudget
            try walk body
            with :? OperationCanceledException ->
                eprintfn "typed index: %s at %A exceeded %d nodes; the rest of it has no typed facts" v.CompiledName body.Range nodeBudget
        | FSharpImplementationFileDeclaration.InitAction e ->
            budget <- nodeBudget
            try walk e with :? OperationCanceledException -> eprintfn "typed index: an init action exceeded %d nodes" nodeBudget

    List.iter walkDecl decls
    index

// ---------------------------------------------------------------- sites and edits

type MutantSpec =
    { Mutator: string
      Replacement: string // the reported replacement text for the reported span
      Line: int
      Col: int // 1-based, as Stryker reports
      EndLine: int
      EndCol: int // 1-based, exclusive
      Original: string }

/// One edit of the source text. Build receives a function that renders a sub-range (with nested edits applied).
type Edit =
    { Start: int
      End: int
      Kind: string
      Mutants: MutantSpec list
      /// site id -> rendered text of this edit
      Build: int -> (int * int -> string) -> string
      /// site id -> (operator definition line for the ops file, if any)
      OpDef: int -> string option
      /// site id -> marker text that appears in the instrumented source
      Marker: int -> string
      /// name of the enclosing binding, and whether the site is in an inline function or has SRTP-generic operands:
      /// such a mutant can break callers in other assemblies, where no marker exists
      Enclosing: string
      Generic: bool }

type FileWork =
    { Project: string
      Path: string
      Text: string
      LineStarts: int[]
      Edits: ResizeArray<Edit> }

let lineStarts (text: string) =
    let l = ResizeArray [ 0 ]
    text |> String.iteri (fun i c -> if c = '\n' then l.Add(i + 1))
    l.ToArray()

let offset (starts: int[]) (line: int) (col: int) = starts.[line - 1] + col

let slice (fw: FileWork) (r: range) =
    let s = offset fw.LineStarts r.StartLine r.StartColumn
    let e = offset fw.LineStarts r.EndLine r.EndColumn
    fw.Text.Substring(s, e - s)

let spec (fw: FileWork) (r: range) mutator replacement =
    { Mutator = mutator
      Replacement = replacement
      Line = r.StartLine
      Col = r.StartColumn + 1
      EndLine = r.EndLine
      EndCol = r.EndColumn + 1
      Original = slice fw r }

let opChars = "!%?&"

let opSuffix (id: int) =
    let sb = StringBuilder(".")
    let mutable n = id
    sb.Append(opChars.[n % 4]) |> ignore
    n <- n / 4
    while n > 0 do
        sb.Append(opChars.[n % 4]) |> ignore
        n <- n / 4
    sb.ToString()

/// `if instarOn a then r1 elif instarOn b then r2 else original`
let switchChain (siteId: int) (replacements: string list) (original: string) =
    let sb = StringBuilder("(")
    replacements |> List.iteri (fun i r -> sb.Append(if i = 0 then "if" else " elif").Append($" instarOn {siteId + i} then {r}") |> ignore)
    sb.Append($" else {original})").ToString()

// ---------------------------------------------------------------- statistics

let stats = Dictionary<string, int>()
let bump k = stats.[k] <- (match stats.TryGetValue k with | true, v -> v + 1 | _ -> 1)

// ---------------------------------------------------------------- site discovery

let isPrimitiveNumeric (t: FSharpType) =
    match fullName t with
    | "System.Int32" | "System.Int64" | "System.Int16" | "System.SByte" | "System.Byte" | "System.UInt16"
    | "System.UInt32" | "System.UInt64" | "System.Double" | "System.Single" | "System.Decimal"
    | "System.IntPtr" | "System.UIntPtr" | "System.Numerics.BigInteger" -> true
    | _ -> false

let isMeasured (t: FSharpType) =
    let n = fullName t
    n.StartsWith "Microsoft.FSharp.Core." && n.Contains "`" && (try t.StripAbbreviations().GenericArguments.Count > 0 with _ -> false)

let isGenericParam (t: FSharpType) = try t.IsGenericParameter with _ -> false

let definesOp (t: FSharpType) (compiled: string) =
    try
        let t = t.StripAbbreviations()
        t.HasTypeDefinition && t.TypeDefinition.MembersFunctionsAndValues |> Seq.exists (fun m -> m.CompiledName = compiled)
    with _ -> false

/// Type filter for an arithmetic swap `op -> repl`, given the operand types from the typed tree.
let arithAllowed (op: string) (repl: string) (types: FSharpType list) =
    if types.IsEmpty then true // no typed fact: let the compiler (rollback) decide
    elif types |> List.exists isGenericParam then true
    elif types |> List.exists isMeasured then (op = "+" || op = "-") && (repl = "+" || repl = "-")
    elif types |> List.forall isPrimitiveNumeric then true
    else types |> List.exists (fun t -> definesOp t opCompiledName.[repl])

let inQuote (path: SyntaxVisitorPath) =
    path |> List.exists (function SyntaxNode.SynExpr(SynExpr.Quote _) -> true | _ -> false)

let inLiteral (path: SyntaxVisitorPath) =
    path
    |> List.exists (function
        | SyntaxNode.SynBinding(SynBinding(attributes = attrs)) ->
            attrs |> List.exists (fun l -> l.Attributes |> List.exists (fun a -> (a.TypeName.LongIdent |> List.last).idText.StartsWith "Literal"))
        | _ -> false)

/// True when an enclosing module or namespace opens `...Checked`, so a replacement operator must be the checked one
/// even when the original (`/`, which Checked doesn't define) resolved to the default operators.
let checkedInScope (path: SyntaxVisitorPath) =
    let opensChecked (decls: SynModuleDecl list) =
        decls
        |> List.exists (function
            | SynModuleDecl.Open(target = SynOpenDeclTarget.ModuleOrNamespace(longId = SynLongIdent(id = ids))) ->
                not ids.IsEmpty && (List.last ids).idText = "Checked"
            | _ -> false)

    path
    |> List.exists (function
        | SyntaxNode.SynModule(SynModuleDecl.NestedModule(decls = decls)) -> opensChecked decls
        | SyntaxNode.SynModuleOrNamespace(SynModuleOrNamespace(decls = decls)) -> opensChecked decls
        | _ -> false)

let opIdent (e: SynExpr) =
    match e with
    | SynExpr.Ident id -> Some id
    | SynExpr.LongIdent(longDotId = SynLongIdent(id = [ id ])) -> Some id
    | _ -> None

let rec isComparisonOrLogic (fw: FileWork) (e: SynExpr) =
    match e with
    | SynExpr.App(isInfix = false; funcExpr = SynExpr.App(isInfix = true; funcExpr = f)) ->
        match opIdent f with
        | Some id ->
            let t = slice fw id.idRange
            relOps.Contains t || logicOps.ContainsKey t
        | None -> false
    | SynExpr.Const(SynConst.Bool _, _) -> true
    | SynExpr.App(funcExpr = SynExpr.Ident id) when id.idText = "not" -> true
    | SynExpr.Paren(expr = inner) -> isComparisonOrLogic fw inner
    | _ -> false

let discover (fw: FileWork) (typed: Dictionary<Key, ResizeArray<TypedFact>>) (input: ParsedInput) =
    let mutable enclosing = ""

    // Real-world trial: resumable code (task-like builders, FsToolkit) compiles to a state machine only when the
    // intrinsics appear exactly as written: `if __useResumableCode then` with a switch around the condition gave
    // FS3512 "This state machine is not statically compilable". No site is placed in a binding that uses them.
    let resumableWords = [ "__useResumableCode"; "__stateMachine"; "__resumeAt"; "__resumableEntry"; "ResumableCode" ]
    let resumableCache = Dictionary<Key, bool>()
    let isResumable (b: SynBinding) =
        let r = b.RangeOfBindingWithRhs
        match resumableCache.TryGetValue(keyOf r) with
        | true, v -> v
        | _ ->
            let s = offset fw.LineStarts r.StartLine r.StartColumn
            let e = offset fw.LineStarts r.EndLine r.EndColumn
            let text = fw.Text.Substring(s, e - s)
            let v = resumableWords |> List.exists (fun w -> text.Contains(w, StringComparison.Ordinal))
            resumableCache.[keyOf r] <- v
            v
    let inResumable (path: SyntaxVisitorPath) =
        path |> List.exists (function SyntaxNode.SynBinding b -> isResumable b | _ -> false)
    let mutable enclosingInline = false

    let bindingName (path: SyntaxVisitorPath) =
        path
        |> List.tryPick (function
            | SyntaxNode.SynBinding(SynBinding(headPat = SynPat.LongIdent(longDotId = SynLongIdent(id = ids)))) -> Some (List.last ids).idText
            | SyntaxNode.SynBinding(SynBinding(headPat = SynPat.Named(ident = SynIdent(id, _)))) -> Some id.idText
            | _ -> None)
        |> Option.defaultValue ""

    let bindingIsInline (path: SyntaxVisitorPath) =
        path
        |> List.tryPick (function SyntaxNode.SynBinding(SynBinding(isInline = inl)) -> Some inl | _ -> None)
        |> Option.defaultValue false

    let facts (r: range) =
        match typed.TryGetValue(keyOf r) with
        | true, l -> List.ofSeq l
        | _ -> []

    let off (r: range) = offset fw.LineStarts r.StartLine r.StartColumn, offset fw.LineStarts r.EndLine r.EndColumn

    let addWrap (r: range) kind (muts: (string * string * string) list) =
        // muts: (mutator, emitted replacement, reported replacement); reported span = r
        let s, e = off r
        fw.Edits.Add
            { Start = s
              End = e
              Kind = kind
              Mutants = muts |> List.map (fun (m, _, rep) -> spec fw r m rep)
              Build = fun id render -> switchChain id (muts |> List.map (fun (_, emit, _) -> emit)) (render (s, e))
              OpDef = fun _ -> None
              Marker = fun id -> $"instarOn {id} "
              Enclosing = enclosing
              Generic = false }

    let visit (path: SyntaxVisitorPath) (node: SyntaxNode) =
        enclosing <- bindingName path
        enclosingInline <- bindingIsInline path

        match node with
        // Quotations and [<Literal>] values must stay as written: no site of any kind inside them.
        | _ when inQuote path || inLiteral path -> ()
        | SyntaxNode.SynExpr _ when inResumable path -> bump "skipped: node inside resumable code"
        | SyntaxNode.SynExpr expr ->
            match expr with
            // ---- infix operators: a op b
            | SynExpr.App(isInfix = false; funcExpr = SynExpr.App(isInfix = true; funcExpr = f; argExpr = left); argExpr = right; range = appRange) ->
                match opIdent f with
                | Some id ->
                    let opText = slice fw id.idRange

                    if opTable.ContainsKey opText then
                        let fact =
                            facts appRange |> List.tryPick (function OpCall(_, ts, d) -> Some(ts, d) | _ -> None)

                        let argTypes, declaring = fact |> Option.defaultValue ([], "")

                        // The generated operator must call exactly what the site resolved to. Only FSharp.Core's
                        // default and Checked operators qualify (or an SRTP trait call, declaring ""). No fact at all
                        // means the operator isn't one of them, e.g. a local `let (+) a b = ...`, which the typed tree
                        // shows as an application, or a named argument `M(name = v)`, which parses as infix `=`.
                        let known =
                            fact.IsSome
                            && (declaring = "" || declaring = "Microsoft.FSharp.Core.Operators"
                                || declaring = "Microsoft.FSharp.Core.Operators.Checked")

                        if fact.IsNone then bump "skipped: no typed operator fact (shadowed operator or not an operator call)"
                        elif not known then bump $"skipped: operator from {declaring}"

                        let checkedOps = set [ "+"; "-"; "*" ]
                        let isChecked = declaring = "Microsoft.FSharp.Core.Operators.Checked" || checkedInScope path
                        let qualify (op: string) =
                            if isChecked && checkedOps.Contains op then $"Microsoft.FSharp.Core.Operators.Checked.( {op} )"
                            else $"( {op} )"

                        let repls =
                            opTable.[opText]
                            |> List.filter (fun repl ->
                                if arithOps.Contains opText then
                                    let ok = arithAllowed opText repl argTypes
                                    if not ok then bump $"filtered: arith {opText}->{repl} by type"
                                    ok
                                else true)

                        if not repls.IsEmpty && known then
                            let s, e = off id.idRange
                            let mutator =
                                if arithOps.Contains opText then "Arithmetic"
                                elif bitOps.Contains opText then "Bitwise"
                                elif opText = "=" || opText = "<>" then "Equality"
                                else "Comparison"

                            let needSpaceBefore = s > 0 && not (Char.IsWhiteSpace fw.Text.[s - 1])
                            let needSpaceAfter = e < fw.Text.Length && not (Char.IsWhiteSpace fw.Text.[e])

                            fw.Edits.Add
                                { Start = s
                                  End = e
                                  Kind = "op"
                                  Mutants = repls |> List.map (fun r -> spec fw id.idRange mutator r)
                                  Build =
                                    fun sid _ ->
                                        (if needSpaceBefore then " " else "") + opText + opSuffix sid + (if needSpaceAfter then " " else "")
                                  OpDef =
                                    fun sid ->
                                        let chain =
                                            repls
                                            |> List.mapi (fun i r ->
                                                let kw = if i = 0 then "if" else "elif"
                                                $"{kw} instarOn {sid + i} then {qualify r} a b")
                                            |> String.concat " "

                                        Some $"    let inline ( {opText}{opSuffix sid} ) a b = {chain} else {qualify opText} a b"
                                  Marker = fun sid -> opText + opSuffix sid
                                  Enclosing = enclosing
                                  Generic = argTypes |> List.exists isGenericParam }
                    elif logicOps.ContainsKey opText && appRange.StartLine = appRange.EndLine then
                        let s, e = off appRange
                        let os, oe = off id.idRange
                        let repl = logicOps.[opText]

                        fw.Edits.Add
                            { Start = s
                              End = e
                              Kind = "logic"
                              Mutants = [ spec fw id.idRange "Logical" repl ]
                              Build =
                                fun sid render ->
                                    let a = render (s, os)
                                    let b = render (oe, e)
                                    $"(if instarOn {sid} then ({a.TrimEnd()} {repl} {b.TrimStart()}) else ({a.TrimEnd()} {opText} {b.TrimStart()}))"
                              OpDef = fun _ -> None
                              Marker = fun sid -> $"instarOn {sid} "
                              Enclosing = enclosing
                              Generic = false }
                | None -> ()

            // ---- Some x / Ok x / Error x
            | SynExpr.App(isInfix = false; funcExpr = SynExpr.Ident id; range = r) when
                (id.idText = "Some" || id.idText = "Ok" || id.idText = "Error") && r.StartLine = r.EndLine
                ->
                let isUnion =
                    facts r
                    |> List.exists (function
                        | UnionCase(t, c) -> c = id.idText && (t = "Microsoft.FSharp.Core.FSharpOption`1" || t = "Microsoft.FSharp.Core.FSharpResult`2")
                        | _ -> false)

                if not isUnion then
                    bump "typed: union case not confirmed (skipped)"
                else
                    match id.idText with
                    | "Some" -> addWrap r "option" [ "Option", "None", "None" ]
                    | "Ok" -> addWrap r "result" [ "Result", "Error(Unchecked.defaultof<_>)", "Error(Unchecked.defaultof<_>)" ]
                    | _ -> addWrap r "result" [ "Result", "Ok(Unchecked.defaultof<_>)", "Ok(Unchecked.defaultof<_>)" ]

            // ---- None
            | SynExpr.Ident id when id.idText = "None" ->
                if facts id.idRange |> List.exists (function UnionCase("Microsoft.FSharp.Core.FSharpOption`1", "None") -> true | _ -> false) then
                    addWrap id.idRange "option" [ "Option", "Some(Unchecked.defaultof<_>)", "Some(Unchecked.defaultof<_>)" ]
                else
                    bump "typed: union case not confirmed (skipped)"

            // ---- module functions
            | SynExpr.LongIdent(longDotId = lid; range = r) when r.StartLine = r.EndLine ->
                let name = lid.LongIdent |> List.map (fun i -> i.idText) |> String.concat "."

                match moduleFnTable.TryGetValue name with
                | true, repl when name.StartsWith "Seq." ->
                    // `(if c then Seq.max else Seq.min) xs` loses the list-to-seq coercion F# inserts only when a
                    // named function is applied directly, so Seq swaps go through a generated inline helper whose
                    // input is a flexible `#seq<'T>` (instarSeq1/instarSeq2 in the ops file). Real-world trial: the
                    // PoC 2 lambda `unbox<seq<_>> (box xs)` cut the element type off from the input, so
                    // `xs |> Seq.tryLast` became `'a option` and inference failed downstream (Argu).
                    let fnName = name.Substring 4
                    let arity1 = set [ "min"; "max"; "head"; "last"; "tryHead"; "tryLast"; "sort"; "sortDescending"; "rev"; "distinct"; "sum" ]
                    let s, e = off r
                    let helper = if arity1.Contains fnName then "instarSeq1" else "instarSeq2"

                    fw.Edits.Add
                        { Start = s
                          End = e
                          Kind = "modulefn"
                          Mutants = [ spec fw r "ModuleFunction" repl ]
                          Build = fun sid render -> $"({helper} {sid} {repl} {render (s, e)})"
                          OpDef = fun _ -> None
                          Marker = fun sid -> $"{helper} {sid} "
                          Enclosing = enclosing
                          Generic = false }
                | true, repl -> addWrap r "modulefn" [ "ModuleFunction", repl, repl ]
                | _ -> ()

            // ---- string and boolean literals
            | SynExpr.Const(SynConst.String(text, _, _), r) when r.StartLine = r.EndLine && not (inLiteral path) ->
                let f = facts r
                let isString = f |> List.exists (function ConstOf t -> fullName t = "System.String" | _ -> false)
                let isFormat = f |> List.exists (function Format -> true | _ -> false)

                if isFormat then bump "filtered: format string"
                elif not isString then bump "filtered: string literal not an expression (attribute, constant)"
                else
                    let repl = if text = "" then "\"Instar was here\"" else "\"\""
                    addWrap r "string" [ "String", repl, repl ]

            | SynExpr.Const(SynConst.Bool b, r) when not (inLiteral path) ->
                if facts r |> List.exists (function ConstOf _ -> true | _ -> false) then
                    let repl = if b then "false" else "true"
                    addWrap r "bool" [ "Boolean", repl, repl ]

            | _ -> ()

            // ---- conditions (if / elif / while): negate the whole condition when it isn't already a comparison
            let cond =
                match expr with
                | SynExpr.IfThenElse(ifExpr = c) -> Some c
                | SynExpr.While(whileExpr = c) -> Some c
                | _ -> None

            match cond with
            | Some c when c.Range.StartLine = c.Range.EndLine && not (isComparisonOrLogic fw c) ->
                let s, e = off c.Range

                fw.Edits.Add
                    { Start = s
                      End = e
                      Kind = "cond"
                      Mutants = [ spec fw c.Range "Conditional" $"not ({slice fw c.Range})" ]
                      Build = fun sid render -> $"(instarOn {sid} <> ({render (s, e)}))"
                      OpDef = fun _ -> None
                      Marker = fun sid -> $"instarOn {sid} "
                      Enclosing = enclosing
                      Generic = false }
            | _ -> ()

        | SyntaxNode.SynMatchClause(SynMatchClause(whenExpr = Some c)) when
            c.Range.StartLine = c.Range.EndLine && not (isComparisonOrLogic fw c)
            ->
            let s, e = off c.Range

            fw.Edits.Add
                { Start = s
                  End = e
                  Kind = "cond"
                  Mutants = [ spec fw c.Range "Conditional" $"not ({slice fw c.Range})" ]
                  Build = fun sid render -> $"(instarOn {sid} <> ({render (s, e)}))"
                  OpDef = fun _ -> None
                  Marker = fun sid -> $"instarOn {sid} "
                  Enclosing = enclosing
                  Generic = false }
        | _ -> ()

    ParsedInput.fold
        (fun () path node ->
            let before = fw.Edits.Count
            visit path node
            // Any site inside an inline function can break callers in other assemblies (an operator's new SRTP
            // constraint, List.sum -> List.max adding comparison), so all of them are mappable through its name.
            if enclosingInline then
                for i in before .. fw.Edits.Count - 1 do
                    fw.Edits.[i] <- { fw.Edits.[i] with Generic = true })
        ()
        input

// ---------------------------------------------------------------- rendering

/// Renders the file with its edits. Edits are nested by span; partially overlapping edits are dropped.
let render (fw: FileWork) (edits: (Edit * int) list) =
    let sorted = edits |> List.sortBy (fun (e, _) -> e.Start, -e.End) |> Array.ofList

    let rec renderRange (s: int) (e: int) (inside: int) =
        // inside = index of the edit being built (-1 for the file), so it doesn't find itself again
        let sb = StringBuilder()
        let mutable pos = s
        let mutable i = 0

        while i < sorted.Length do
            let (ed, sid) = sorted.[i]

            if i <> inside && ed.Start >= pos && ed.End <= e && ed.Start >= s && not (i < inside && ed.Start = s && ed.End = e) then
                sb.Append(fw.Text, pos, ed.Start - pos) |> ignore
                let idx = i
                sb.Append(ed.Build sid (fun (a, b) -> renderRange a b idx)) |> ignore
                pos <- ed.End

            i <- i + 1

        sb.Append(fw.Text, pos, e - pos) |> ignore
        sb.ToString()

    renderRange 0 fw.Text.Length -1

/// Removes edits that partially overlap an earlier one, and exact duplicates of span and kind.
let dedupe (edits: Edit list) =
    let kept = ResizeArray<Edit>()

    for ed in edits |> List.sortBy (fun e -> e.Start, -e.End) do
        let clash =
            kept
            |> Seq.exists (fun k ->
                (k.Start = ed.Start && k.End = ed.End && k.Kind = ed.Kind)
                || (ed.Start < k.End && ed.Start > k.Start && ed.End > k.End)
                || (k.Start < ed.End && k.Start > ed.Start && k.End > ed.End))

        if clash then bump "dropped: overlapping or duplicate edit" else kept.Add ed

    List.ofSeq kept

// ---------------------------------------------------------------- main

// ---------------------------------------------------------------- rollback: map compile errors to sites

/// --map-errors <build log>: prints the site ids whose edits caused compile errors, one per line, using each
/// site's marker (its operator name or `instarOn <id> `) nearest the error column. Errors in an ops file map
/// through the `instarOn <id>` on the failing definition line. Unmapped errors go to stderr.
match arg "--map-errors" with
| Some log ->
    let errorRx = RegularExpressions.Regex(@"^(?<file>.+?)\((?<line>\d+),(?<col>\d+)\): error (?<code>FS\d+): (?<msg>.*?)(\s+\[[^\]]*\])?$")
    let sites = JsonDocument.Parse(File.ReadAllText(Path.Combine(outDir, "sites.json"))).RootElement
    let opChar (c: char) = "!%&*+-./<=>?@^|~".Contains c
    let found = HashSet<int>()

    for l in File.ReadAllLines log |> Array.distinct do
        let m = errorRx.Match l
        if m.Success then
            let file = m.Groups.["file"].Value
            let line = int m.Groups.["line"].Value
            let col = int m.Groups.["col"].Value - 1
            let text = if File.Exists file then File.ReadAllLines(file).[line - 1] else ""
            let mapped =
                if file.StartsWith(Path.Combine(outDir, "ops")) then
                    let mm = RegularExpressions.Regex.Match(text, @"instarOn (\d+)")
                    if mm.Success then Some(int mm.Groups.[1].Value) else None
                elif file.StartsWith(Path.Combine(outDir, "files")) then
                    let relFile = Path.GetRelativePath(Path.Combine(outDir, "files"), file).Replace('\\', '/')
                    [ for s in sites.EnumerateArray() do
                          let siteFile = s.GetProperty("project").GetString() + "/" + s.GetProperty("file").GetString()
                          if siteFile = relFile && not (s.GetProperty("dropped").GetBoolean()) then
                              let marker = s.GetProperty("marker").GetString()
                              let mutable i = text.IndexOf(marker, StringComparison.Ordinal)
                              while i >= 0 do
                                  let endsCleanly = i + marker.Length >= text.Length || marker.EndsWith " " || not (opChar text.[i + marker.Length])
                                  if endsCleanly then yield abs (i - col), s.GetProperty("site").GetInt32()
                                  i <- text.IndexOf(marker, i + 1, StringComparison.Ordinal) ]
                    |> List.sortBy fst
                    |> List.tryHead
                    |> Option.map snd
                else None
            // An error outside the instrumented files can come from an inline function whose mutated operator
            // changed its constraints ("The type 'string' does not support the operator 'addGeneric'"): drop the
            // SRTP-generic operator sites of every inline function the message names.
            let viaInline =
                if mapped.IsSome then []
                else
                    let named = RegularExpressions.Regex.Matches(m.Groups.["msg"].Value, @"'([^' ]+)'") |> Seq.map (fun g -> g.Groups.[1].Value) |> set
                    [ for s in sites.EnumerateArray() do
                          if s.GetProperty("generic").GetBoolean() && named.Contains(s.GetProperty("enclosing").GetString())
                             && not (s.GetProperty("dropped").GetBoolean()) then
                              yield s.GetProperty("site").GetInt32() ]
            match mapped, viaInline with
            | Some id, _ -> found.Add id |> ignore
            | None, (_ :: _ as ids) -> for id in ids do found.Add id |> ignore
            | None, [] -> eprintfn "unmapped: %s" l
    for id in found |> Seq.sort do printfn "%d" id
    exit 0
| None -> ()

let sw = Diagnostics.Stopwatch.StartNew()
// Real-world trial: `--project <path>` (repeatable, relative to --root) names the projects to mutate. Real repositories
// keep projects under src/ that the tests never reference (source generators, CLIs, samples), and some don't use src/.
let explicitProjects =
    argv |> Array.mapi (fun i a -> if a = "--project" then Some(Path.GetFullPath(Path.Combine(root, argv.[i + 1]))) else None) |> Array.choose id

let projectPaths =
    if explicitProjects.Length > 0 then List.ofArray explicitProjects
    else
        Directory.GetFiles(Path.Combine(root, "src"), "*.fsproj", SearchOption.AllDirectories)
        |> Array.filter (fun p -> not (p.Contains "/obj/" || p.Contains "/bin/"))
        |> List.ofArray

let toolsPath = Init.init (DirectoryInfo root) None

// Real-world trial: `--tfm <tfm>` loads a multi-targeted project for that framework, the one its tests build against.
// Ionide.ProjInfo otherwise picks the first entry of <TargetFrameworks> (netstandard2.1 for FsToolkit), whose
// referenced outputs weren't built. Only projects whose own file lists the framework get it (a text check: a
// <TargetFrameworks> set in Directory.Build.props isn't seen).
let tfm = arg "--tfm"
let listsTfm (path: string) =
    match tfm with
    | None -> false
    | Some t ->
        let m = RegularExpressions.Regex.Match(File.ReadAllText path, "<TargetFrameworks>([^<]*)</TargetFrameworks>")
        m.Success && m.Groups.[1].Value.Split(';') |> Array.exists (fun x -> x.Trim() = t)

let loaded =
    let multi, single = projectPaths |> List.partition listsTfm
    let load props paths =
        if List.isEmpty paths then []
        else WorkspaceLoader.Create(toolsPath, props).LoadProjects(paths, [], BinaryLogGeneration.Off) |> List.ofSeq
    load [] single @ load (match tfm with Some t -> [ "TargetFramework", t ] | None -> []) multi
let fcsOptions = FCS.mapManyOptions loaded |> List.ofSeq
printfn "loaded %d project configurations in %d ms" fcsOptions.Length sw.ElapsedMilliseconds

let checker = FSharpChecker.Create(keepAssemblyContents = true)

// project name -> file path -> work
let work = Dictionary<string, Dictionary<string, FileWork>>()

for opts in fcsOptions do
    let projName = Path.GetFileNameWithoutExtension opts.ProjectFileName
    let projTfm = loaded |> List.tryFind (fun p -> p.ProjectFileName = opts.ProjectFileName) |> Option.map (fun p -> p.TargetFramework)
    let results = checker.ParseAndCheckProject(opts) |> Async.RunSynchronously
    let errors = results.Diagnostics |> Array.filter (fun d -> d.Severity = FSharp.Compiler.Diagnostics.FSharpDiagnosticSeverity.Error)
    printfn "checked %s (%A): %d errors" projName projTfm errors.Length
    for d in errors |> Array.truncate 5 do printfn "  %s" (d.ToString())

    let parsingOptions, _ = checker.GetParsingOptionsFromProjectOptions opts
    let files = if work.ContainsKey projName then work.[projName] else (let d = Dictionary() in work.[projName] <- d; d)

    for implFile in results.AssemblyContents.ImplementationFiles do
        // FCS names an implementation file that has a signature after the signature (Text.fsi for Text.fs).
        let path = if implFile.FileName.EndsWith ".fsi" then implFile.FileName.Substring(0, implFile.FileName.Length - 1) else implFile.FileName

        if path.StartsWith root && not (path.Contains "/obj/") && path.EndsWith ".fs" then
            let text = File.ReadAllText path
            let parsed = checker.ParseFile(path, SourceText.ofString text, parsingOptions) |> Async.RunSynchronously
            let fw =
                match files.TryGetValue path with
                | true, fw -> fw
                | _ ->
                    let fw = { Project = projName; Path = path; Text = text; LineStarts = lineStarts text; Edits = ResizeArray() }
                    files.[path] <- fw
                    fw

            let t0 = sw.ElapsedMilliseconds
            let typedIndex = buildTypedIndex implFile.Declarations
            let t1 = sw.ElapsedMilliseconds
            if Environment.GetEnvironmentVariable "INSTAR_TRACE" = "1" then eprintfn "  typed index %s: %d ms" (rel path) (t1 - t0)
            discover fw typedIndex parsed.ParseTree
            eprintfn "  discover %s: typed index %d ms, sites %d ms, %d edits" (rel path) (t1 - t0) (sw.ElapsedMilliseconds - t1) fw.Edits.Count

// Assign ids: each site gets a contiguous block, one id per mutant; the site id is its first mutant id.
let mutable nextId = arg "--first-id" |> Option.map int |> Option.defaultValue 1
let manifest = ResizeArray<obj>()
let sitesOut = ResizeArray<obj>()

let opsDir = Directory.CreateDirectory(Path.Combine(outDir, "ops")).FullName
let projDir = Directory.CreateDirectory(Path.Combine(outDir, "projects")).FullName
let filesDir = Path.Combine(outDir, "files")
if Directory.Exists filesDir then Directory.Delete(filesDir, true)

for KeyValue(projName, files) in work |> Seq.sortBy (fun kv -> kv.Key) do
    let opDefs = ResizeArray<string>()
    let instrumented = ResizeArray<string * string>()

    for KeyValue(path, fw) in files |> Seq.sortBy (fun kv -> kv.Key) do
        let edits = dedupe (List.ofSeq fw.Edits)
        let withIds = ResizeArray<Edit * int>()

        for ed in edits do
            let sid = nextId
            nextId <- nextId + ed.Mutants.Length
            let isDropped = dropped.Contains sid

            sitesOut.Add(
                {| site = sid; project = projName; file = rel path; kind = ed.Kind; marker = ed.Marker sid
                   enclosing = ed.Enclosing; generic = ed.Generic
                   mutants = [ sid .. sid + ed.Mutants.Length - 1 ]; dropped = isDropped |} :> obj
            )

            ed.Mutants
            |> List.iteri (fun i m ->
                manifest.Add(
                    {| id = sid + i; file = rel path; line = m.Line; column = m.Col; endLine = m.EndLine; endColumn = m.EndCol
                       original = m.Original; replacement = m.Replacement; mutator = m.Mutator; site = sid
                       status = (if isDropped then "CompileError" else null) |} :> obj
                ))

            if isDropped then
                bump "dropped: rollback"
            else
                bump $"sites: {ed.Kind}"
                withIds.Add((ed, sid))
                ed.OpDef sid |> Option.iter opDefs.Add

        if withIds.Count > 0 then
            // Under the project's name: a file compiled into two projects gets a different rendering for each.
            let target = Path.Combine(filesDir, projName, rel path)
            Directory.CreateDirectory(Path.GetDirectoryName target) |> ignore
            let t0 = sw.ElapsedMilliseconds
            File.WriteAllText(target, render fw (List.ofSeq withIds))
            eprintfn "  render %s: %d edits, %d ms" (rel path) withIds.Count (sw.ElapsedMilliseconds - t0)
            instrumented.Add((path, target))
            // Since F# 9 the type checker pairs X.fsi with X.fs by path, so the signature moves with its file.
            let signature = Path.ChangeExtension(path, ".fsi")
            if File.Exists signature then
                let sigTarget = Path.ChangeExtension(target, ".fsi")
                File.Copy(signature, sigTarget, true)
                instrumented.Add((signature, sigTarget))

    let moduleName = "InstarOps_" + projName.Replace('.', '_').Replace('-', '_')
    let opsFile = Path.Combine(opsDir, projName + ".fs")

    File.WriteAllLines(
        opsFile,
        [ "// Generated by Instar PoC 2. Switch operators for the mutants in this project."
          "namespace global"
          ""
          "[<AutoOpen>]"
          $"module {moduleName} ="
          "    let inline instarOn (id: int) = Instar.MutantControl.On id"
          "    let inline instarSeq1 (id: int) (f: seq<'T> -> 'R) (g: seq<'T> -> 'R) (xs: #seq<'T>) : 'R ="
          "        if instarOn id then f (xs :> seq<'T>) else g (xs :> seq<'T>)"
          "    let inline instarSeq2 (id: int) (f: 'A -> seq<'T> -> 'R) (g: 'A -> seq<'T> -> 'R) (a: 'A) (xs: #seq<'T>) : 'R ="
          "        if instarOn id then f a (xs :> seq<'T>) else g a (xs :> seq<'T>)"
          yield! opDefs ]
    )

    // MSBuild glue: the ops file first, then every Compile item mapped to its instrumented copy, order kept.
    let mapping =
        instrumented
        |> Seq.map (fun (orig, inst) ->
            $"      <Compile Condition=\"'%%(FullPath)' == '{orig}'\"><InstarPath>{inst}</InstarPath></Compile>")
        |> String.concat "\n"

    File.WriteAllText(
        Path.Combine(projDir, projName + ".targets"),
        $"""<Project>
  <!-- Generated by Instar PoC 2 for {projName}. -->
  <ItemGroup>
    <CompileBefore Include="{opsFile}" />
  </ItemGroup>
  <Target Name="InstarSwapSources" BeforeTargets="CoreCompile">
    <ItemGroup>
      <Compile><InstarPath>%%(FullPath)</InstarPath></Compile>
{mapping}
      <_InstarCompile Include="@(Compile->'%%(InstarPath)')" />
      <Compile Remove="@(Compile)" />
      <Compile Include="@(_InstarCompile)" />
    </ItemGroup>
  </Target>
</Project>
"""
    )

let json = JsonSerializerOptions(WriteIndented = true)
File.WriteAllText(Path.Combine(outDir, "manifest.json"), JsonSerializer.Serialize(manifest, json))
File.WriteAllText(Path.Combine(outDir, "sites.json"), JsonSerializer.Serialize(sitesOut, json))

printfn "generated %d mutants at %d sites in %d ms" manifest.Count sitesOut.Count sw.ElapsedMilliseconds
for KeyValue(k, v) in stats |> Seq.sortBy (fun kv -> kv.Key) do
    printfn "  %-60s %d" k v
