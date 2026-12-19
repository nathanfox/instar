/// M6 T1 spike. Two commands:
///
///   count <name>=<folder>[,<folder>...] ...
///       Parses every .fs file under the folders (bin/ and obj/ skipped) with FCS, walks the syntax tree as the
///       generator does (ParsedInput.fold; quotations and [<Literal>] values skipped, as the generator skips them), and
///       counts where each new mutator of M6 would apply. Numeric literals are classified by M6 decision D2's rule.
///
///   typed <script.fsx>
///       Type-checks a script and prints, for each call of an operator or a string method and each use of a value
///       named `acc`, `rest` or `xs`, its range and the types the typed tree records: what M6's typed filters can use.
module Spike.Count

open System
open System.IO
open System.Collections.Generic
open FSharp.Compiler.CodeAnalysis
open FSharp.Compiler.Syntax
open FSharp.Compiler.Symbols
open FSharp.Compiler.Symbols.FSharpExprPatterns
open FSharp.Compiler.Text

let checker = FSharpChecker.Create(keepAssemblyContents = true)

// ---------- helpers copied from the generator's SyntaxContext (the spike doesn't reference product code)

let inQuotation (path: SyntaxVisitorPath) =
    path
    |> List.exists (function
        | SyntaxNode.SynExpr(SynExpr.Quote _) -> true
        | _ -> false)

let inLiteral (path: SyntaxVisitorPath) =
    path
    |> List.exists (function
        | SyntaxNode.SynBinding(SynBinding(attributes = attrs)) ->
            attrs
            |> List.exists (fun l ->
                l.Attributes
                |> List.exists (fun a -> (List.last a.TypeName.LongIdent).idText.StartsWith("Literal", StringComparison.Ordinal)))
        | _ -> false)

/// Whether code at the end of `path` runs once per process: in a module-level or static value, with no function,
/// lambda, object expression or instance member in between (the rule the generator's inInstanceLazy uses for holders).
let runsOncePerProcess (path: SyntaxVisitorPath) =
    let isFunction (b: SynBinding) =
        match b with
        | SynBinding(headPat = SynPat.LongIdent(argPats = SynArgPats.Pats(_ :: _))) -> true
        | SynBinding(headPat = SynPat.LongIdent(argPats = SynArgPats.NamePatPairs(pats = _ :: _))) -> true
        | _ -> false

    let rec holder (nodes: SyntaxNode list) =
        match nodes with
        | [] -> false
        // A computation expression (`seq { }`, `async { }`) is delayed: run again on each use. An approximation, as a
        // `task { }` at module level runs once.
        | SyntaxNode.SynExpr(SynExpr.Lambda _ | SynExpr.MatchLambda _ | SynExpr.ObjExpr _ | SynExpr.ComputationExpr _) :: _ -> false
        | SyntaxNode.SynBinding b :: _ when isFunction b -> false
        | SyntaxNode.SynMemberDefn(SynMemberDefn.Member _) :: _ -> false
        | SyntaxNode.SynMemberDefn(SynMemberDefn.LetBindings(isStatic = isStatic)) :: _ -> isStatic
        | SyntaxNode.SynMemberDefn(SynMemberDefn.AutoProperty(isStatic = isStatic)) :: _ -> isStatic
        | SyntaxNode.SynModule(SynModuleDecl.Let _ | SynModuleDecl.Expr _) :: _ -> true
        | _ :: rest -> holder rest

    holder path

let operatorText (e: SynExpr) =
    match e with
    | SynExpr.Ident id
    | SynExpr.LongIdent(longDotId = SynLongIdent(id = [ id ])) ->
        Some(PrettyNaming.ConvertValLogicalNameToDisplayNameCore id.idText)
    | _ -> None

/// The operators the existing mutators change (Arithmetic, Bitwise, Comparison, Equality).
let mutatedOperators =
    set [ "+"; "-"; "*"; "/"; "%"; "&&&"; "|||"; "^^^"; "<<<"; ">>>"; "<"; "<="; ">"; ">="; "="; "<>" ]

let formatFunctions =
    set [ "sprintf"; "printf"; "printfn"; "eprintf"; "eprintfn"; "failwithf" ]

/// Those that take one argument before the format: a writer, a builder or a continuation.
let formatFunctionsAfterOne = set [ "fprintf"; "fprintfn"; "kprintf"; "ksprintf"; "kbprintf"; "kfprintf"; "bprintf" ]

let stringMethods =
    set [ "ToUpper"; "ToLower"; "ToUpperInvariant"; "ToLowerInvariant"; "Trim"; "TrimStart"; "TrimEnd"; "StartsWith"; "EndsWith"; "PadLeft"; "PadRight"; "IndexOf"; "LastIndexOf" ]

let enumTypes = set [ "StringComparison"; "StringSplitOptions" ]

/// A format string's text with its placeholders and `%%` taken out: what the Format mutator would remove.
let literalText (format: string) =
    Text.RegularExpressions.Regex.Replace(format, @"%%|%[-+0 #]*(\*|\d+)?(\.(\*|\d+))?[a-zA-Z]", "")

let isNumeric (c: SynConst) =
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

/// "0", "1" or "other", for the literal's value.
let rec valueClass (c: SynConst) =
    let of' (v: string) = if v = "0" then "0" elif v = "1" then "1" else "other"

    match c with
    | SynConst.Int32 v -> of' (string v)
    | SynConst.Int64 v -> of' (string v)
    | SynConst.Double v -> of' (string v)
    | SynConst.Measure(constant = inner) -> valueClass inner
    | _ -> "other"

type Counts =
    {
        Literals: Dictionary<string, int>
        Groups: Dictionary<string, int>
    }

let add (dict: Dictionary<string, int>) (key: string) = dict[key] <- dict.GetValueOrDefault key + 1

let count (counts: Counts) (path: string) =
    let text = File.ReadAllText path
    let options = { FSharpParsingOptions.Default with SourceFiles = [| path |] }
    let parsed = checker.ParseFile(path, SourceText.ofString text, options) |> Async.RunSynchronously
    let lit = add counts.Literals
    let group = add counts.Groups

    let visit (path: SyntaxVisitorPath) (node: SyntaxNode) =
        match node with
        | _ when inQuotation path || inLiteral path -> ()
        | SyntaxNode.SynExpr expr ->
            match expr with
            // ---- numeric literals, by D2's rule
            | SynExpr.Const(c, _) when isNumeric c ->
                let measure =
                    match c with
                    | SynConst.Measure _ -> " (with a unit of measure)"
                    | _ -> ""

                let parent = List.tryHead path

                let operand =
                    match parent with
                    // right operand: App(App(op, left, isInfix = true), this)
                    | Some(SyntaxNode.SynExpr(SynExpr.App(isInfix = false; funcExpr = SynExpr.App(isInfix = true; funcExpr = op); argExpr = a))) when
                        obj.ReferenceEquals(a, expr)
                        ->
                        operatorText op
                    // left operand: App(op, this, isInfix = true)
                    | Some(SyntaxNode.SynExpr(SynExpr.App(isInfix = true; funcExpr = op; argExpr = a))) when obj.ReferenceEquals(a, expr) ->
                        operatorText op
                    | _ -> None

                let place =
                    match operand, parent with
                    | Some op, _ when mutatedOperators.Contains op -> "operand of a mutated operator"
                    // D2 leaves out only the operands of operators other mutators change: `7 |> g`, `0 :: xs` count.
                    | Some _, _ -> "value: operand of an operator no mutator changes"
                    | None, Some(SyntaxNode.SynBinding _) -> "value: a binding's value"
                    | None, Some(SyntaxNode.SynMatchClause _) -> "value: a match arm's result"
                    | None, Some(SyntaxNode.SynExpr(SynExpr.IfThenElse _)) -> "value: a branch's result"
                    | None, Some(SyntaxNode.SynExpr(SynExpr.App _)) -> "value: a function argument"
                    | None, Some(SyntaxNode.SynExpr(SynExpr.Tuple _)) -> "value: in a tuple (method arguments included)"
                    | None,
                      Some(SyntaxNode.SynExpr(SynExpr.ArrayOrList _ | SynExpr.ArrayOrListComputed _ | SynExpr.IndexRange _ | SynExpr.Sequential _)) ->
                        "value: a collection element or range bound"
                    | None, Some(SyntaxNode.SynExpr(SynExpr.Record _ | SynExpr.AnonRecd _)) -> "value: a record field"
                    | None, Some(SyntaxNode.SynExpr(SynExpr.Paren _)) -> "value: in parentheses"
                    | None, Some(SyntaxNode.SynExpr(SynExpr.DotIndexedGet _ | SynExpr.DotIndexedSet _ | SynExpr.DotGet _)) -> "value: an index"
                    | None, _ -> "value: elsewhere"

                lit (place + measure)

                if place.StartsWith "value" then
                    let once = runsOncePerProcess path
                    lit (if once then "value position, once per process (module-level or static value)"
                         else "value position, per call or per object")

                    if once && Environment.GetEnvironmentVariable "SPIKE_WHERE" = "1" then
                        let r = expr.Range
                        eprintfn "once per process: %s:%d" (Path.GetFileName r.FileName) r.StartLine
                lit ("value " + valueClass c + (if place.StartsWith "value" then " in a value position" else " as an operand"))

            // ---- Empty: `string x`
            | SynExpr.App(isInfix = false; funcExpr = SynExpr.Ident id) when id.idText = "string" -> group "Empty: string x"

            // ---- List: `a @ b`, `h :: t`; operators as values
            | SynExpr.App(isInfix = true; funcExpr = op) ->
                match operatorText op with
                | Some "@" -> group "List: a @ b"
                | Some "::" -> group "List: h :: t"
                | _ -> ()
            // `(+)` parses as the identifier `op_Addition` (its parentheses are trivia), so an operator value is an
            // operator name that isn't the function part of an infix application.
            | SynExpr.Ident id
            | SynExpr.LongIdent(longDotId = SynLongIdent(id = [ id ])) when id.idText.StartsWith("op_", StringComparison.Ordinal) ->
                let infix =
                    match List.tryHead path with
                    | Some(SyntaxNode.SynExpr(SynExpr.App(isInfix = true; funcExpr = f))) -> obj.ReferenceEquals(f, expr)
                    | _ -> false

                match operatorText expr with
                | Some op when not infix && mutatedOperators.Contains op -> group $"Operators as values: ({op})"
                | _ -> ()

            // ---- Format: printf-family calls with a literal format, and interpolated strings
            | SynExpr.App(isInfix = false; funcExpr = f; argExpr = SynExpr.Const(SynConst.String(format, _, _), _)) ->
                let nameOf (e: SynExpr) =
                    match e with
                    | SynExpr.Ident id -> Some id.idText
                    | SynExpr.LongIdent(longDotId = SynLongIdent(id = ids)) -> Some (List.last ids).idText
                    | _ -> None

                let isFormat =
                    match f with
                    | SynExpr.App(isInfix = false; funcExpr = g) ->
                        nameOf g |> Option.exists formatFunctionsAfterOne.Contains
                    | _ -> nameOf f |> Option.exists formatFunctions.Contains

                if isFormat then
                    if literalText format = "" then group "Format: format string with no text to remove"
                    else group "Format: format string with text to remove"
            | SynExpr.InterpolatedString(contents = parts) ->
                let text =
                    parts
                    |> List.choose (function
                        | SynInterpolatedStringPart.String(s, _) -> Some s
                        | _ -> None)
                    |> String.concat ""

                if literalText text = "" then group "Format: interpolated string with no text to remove"
                else group "Format: interpolated string with text to remove"

            // ---- StringMethod: method names (receiver type unknown here: an upper bound) and enum arguments
            | SynExpr.LongIdent(longDotId = SynLongIdent(id = ids)) when ids.Length >= 2 ->
                let last = (List.last ids).idText
                let before = ids[ids.Length - 2].idText

                if enumTypes.Contains before then group $"StringMethod: enum argument {before}.{last}"
                elif stringMethods.Contains last then group "StringMethod: method name (receiver not typed)"
            | SynExpr.DotGet(longDotId = SynLongIdent(id = ids)) when stringMethods.Contains (List.last ids).idText ->
                group "StringMethod: method name (receiver not typed)"
            | _ -> ()
        // ---- Empty, untyped upper bound: a match arm whose result is a bare name
        | SyntaxNode.SynMatchClause(SynMatchClause(resultExpr = SynExpr.Ident _)) -> group "Empty: a match arm returning a bare name (untyped)"
        | _ -> ()

    ParsedInput.fold (fun () path node -> visit path node) () parsed.ParseTree

let files (folder: string) =
    Directory.EnumerateFiles(folder, "*.fs", SearchOption.AllDirectories)
    |> Seq.filter (fun f ->
        let parts = f.Split(Path.DirectorySeparatorChar)
        not (Array.contains "bin" parts || Array.contains "obj" parts))
    |> Seq.sort

let countCommand (args: string list) =
    for arg in args do
        let name, folders =
            match arg.Split('=', 2) with
            | [| n; f |] -> n, f.Split(',')
            | _ -> failwith $"not name=folder,...: {arg}"

        let counts = { Literals = Dictionary(); Groups = Dictionary() }
        let mutable n = 0

        for folder in folders do
            for f in files folder do
                n <- n + 1
                count counts f

        printfn "## %s (%d files)" name n
        printfn ""
        printfn "| Numeric literals | Count |"
        printfn "|---|---|"

        for KeyValue(k, v) in counts.Literals |> Seq.sortBy (fun kv -> kv.Key) do
            printfn "| %s | %d |" k v

        printfn ""
        printfn "| Other groups | Count |"
        printfn "|---|---|"

        for KeyValue(k, v) in counts.Groups |> Seq.sortBy (fun kv -> kv.Key) do
            printfn "| %s | %d |" k v

        printfn ""

// ---------- typed

let typedCommand (script: string) =
    let text = File.ReadAllText script
    let source = SourceText.ofString text

    let options, _ =
        checker.GetProjectOptionsFromScript(script, source, assumeDotNetFramework = false, useSdkRefs = true)
        |> Async.RunSynchronously

    let results = checker.ParseAndCheckProject options |> Async.RunSynchronously

    for d in results.Diagnostics do
        printfn "diagnostic: %s %s" (d.Range.ToString()) d.Message

    let interesting =
        set [ "op_Addition"; "op_Subtraction"; "op_LessThan"; "op_Append"; "op_ColonColon"; "Cons" ] + stringMethods

    let names = set [ "acc"; "rest"; "xs"; "words" ]
    let lineOf (r: range) = r.StartLine
    let typeName (t: FSharpType) = t.Format(FSharpDisplayContext.Empty)

    let rec walk (e: FSharpExpr) =
        match e with
        | Call(_, mfv, _, _, args) when interesting.Contains mfv.CompiledName || interesting.Contains mfv.DisplayName ->
            let argTypes = args |> List.map (fun a -> typeName a.Type) |> String.concat ", "
            let declaring = mfv.DeclaringEntity |> Option.map _.FullName |> Option.defaultValue "?"
            printfn "line %d, cols %d-%d: call %s.%s (%s) -> %s" (lineOf e.Range) e.Range.StartColumn e.Range.EndColumn declaring mfv.CompiledName argTypes (typeName e.Type)
        | NewUnionCase(t, case, _) when case.Name = "Cons" || case.CompiledName = "Cons" || case.Name = "op_ColonColon" ->
            printfn "line %d, cols %d-%d: union case %s of %s" (lineOf e.Range) e.Range.StartColumn e.Range.EndColumn case.Name (typeName t)
        | Value v when names.Contains v.DisplayName ->
            printfn "line %d, cols %d-%d: value %s : %s" (lineOf e.Range) e.Range.StartColumn e.Range.EndColumn v.DisplayName (typeName e.Type)
        | Lambda(v, _) when v.IsCompilerGenerated ->
            printfn "line %d, cols %d-%d: compiler-generated lambda (%s) : %s" (lineOf e.Range) e.Range.StartColumn e.Range.EndColumn v.DisplayName (typeName e.Type)
        | _ -> ()

        for sub in e.ImmediateSubExpressions do
            walk sub

    let rec decl (d: FSharpImplementationFileDeclaration) =
        match d with
        | FSharpImplementationFileDeclaration.Entity(_, subs) -> subs |> List.iter decl
        | FSharpImplementationFileDeclaration.MemberOrFunctionOrValue(_, _, body) -> walk body
        | FSharpImplementationFileDeclaration.InitAction body -> walk body

    for file in results.AssemblyContents.ImplementationFiles do
        file.Declarations |> List.iter decl

[<EntryPoint>]
let main argv =
    match List.ofArray argv with
    | "count" :: rest -> countCommand rest; 0
    | [ "typed"; script ] -> typedCommand script; 0
    | _ ->
        eprintfn "usage: Count count <name>=<folder>[,<folder>...] ... | Count typed <script.fsx>"
        2
