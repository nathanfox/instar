/// Counts, from the parsed syntax tree, where candidate mutators would apply in the acceptance repositories' code
/// (docs/mutator-candidates.md). Walks the tree as Instar's generator does (ParsedInput.fold; quotations, [<Literal>]
/// values and bindings that define resumable code skipped; attribute arguments and patterns aren't visited). Syntax
/// only, so every count is an upper bound: the typed rules a real mutator would add (a return type with a value to put
/// in, a confirmed FSharp.Core function) can only lower it.
///
///   Count <name>=<folder>[,<folder>...] ...
///
/// With SPIKE_NAMES=1, prints to stderr the function behind each statement counted as "another call" or "something
/// else", to see how many look like logging.
module Spike.MutatorCandidates

open System
open System.IO
open System.Collections.Generic
open FSharp.Compiler.CodeAnalysis
open FSharp.Compiler.Syntax
open FSharp.Compiler.Text

let checker = FSharpChecker.Create()

let inQuotation (path: SyntaxVisitorPath) =
    path
    |> List.exists (function
        | SyntaxNode.SynExpr(SynExpr.Quote _) -> true
        | _ -> false)

let isLiteralBinding (b: SynBinding) =
    match b with
    | SynBinding(attributes = attrs) ->
        attrs
        |> List.exists (fun l ->
            l.Attributes
            |> List.exists (fun a ->
                (List.last a.TypeName.LongIdent).idText.StartsWith("Literal", StringComparison.Ordinal)))

let inLiteral (path: SyntaxVisitorPath) =
    path
    |> List.exists (function
        | SyntaxNode.SynBinding b -> isLiteralBinding b
        | _ -> false)

let inComputationExpression (path: SyntaxVisitorPath) =
    path
    |> List.exists (function
        | SyntaxNode.SynExpr(SynExpr.ComputationExpr _) -> true
        | _ -> false)

/// Whether a sequence is a collection's elements (`[ 1; 2; 3 ]` parses as a sequence in the brackets), not statements.
let inCollectionElements (path: SyntaxVisitorPath) =
    path
    |> List.skipWhile (function
        | SyntaxNode.SynExpr(SynExpr.Sequential _) -> true
        | _ -> false)
    |> List.tryHead
    |> Option.exists (function
        | SyntaxNode.SynExpr(SynExpr.ArrayOrListComputed _ | SynExpr.ArrayOrList _) -> true
        | _ -> false)

/// The last identifier of a name: `printfn`, `List.map` -> `map`, `x.Add` -> `Add`.
let rec lastName (e: SynExpr) =
    match e with
    | SynExpr.Ident id -> Some id.idText
    | SynExpr.LongIdent(longDotId = SynLongIdent(id = ids)) when not ids.IsEmpty -> Some (List.last ids).idText
    | SynExpr.DotGet(longDotId = SynLongIdent(id = ids)) when not ids.IsEmpty -> Some (List.last ids).idText
    | SynExpr.TypeApp(expr = e) -> lastName e
    | _ -> None

/// The whole name of a function: `List.map`, `Option.defaultValue`, `printfn`.
let fullName (e: SynExpr) =
    match e with
    | SynExpr.Ident id -> Some id.idText
    | SynExpr.LongIdent(longDotId = SynLongIdent(id = ids)) when not ids.IsEmpty ->
        Some(ids |> List.map _.idText |> String.concat ".")
    | _ -> None

/// The function at the head of an application: `f a b` -> `f`; `x |> f` -> `f`; `f <| x` -> `f`.
let rec headFunction (e: SynExpr) =
    match e with
    | SynExpr.App(isInfix = false; funcExpr = SynExpr.App(isInfix = true; funcExpr = op); argExpr = right) when
        lastName op = Some "op_PipeRight"
        ->
        headFunction right
    | SynExpr.App(isInfix = false; funcExpr = SynExpr.App(isInfix = true; funcExpr = op; argExpr = left)) when
        lastName op = Some "op_PipeLeft"
        ->
        headFunction left
    | SynExpr.App(funcExpr = f) -> headFunction f
    | SynExpr.Paren(expr = e) -> headFunction e
    | e -> Some e

let printFunctions =
    set [ "printf"; "printfn"; "eprintf"; "eprintfn"; "fprintf"; "fprintfn" ]

let isLogging (name: string) =
    let lower = name.ToLowerInvariant()

    printFunctions.Contains name
    || lower.StartsWith "log"
    || lower.Contains "trace"
    || lower.Contains "debug"
    || name.StartsWith("Write", StringComparison.Ordinal)

let raising =
    set
        [
            "raise"
            "failwith"
            "failwithf"
            "invalidArg"
            "invalidOp"
            "nullArg"
            "reraise"
        ]

let isRaise (e: SynExpr) =
    match headFunction e |> Option.bind lastName with
    | Some n -> raising.Contains n
    | None -> false

let isPipeToIgnore (e: SynExpr) =
    match e with
    | SynExpr.App(isInfix = false; funcExpr = SynExpr.App(isInfix = true; funcExpr = op); argExpr = SynExpr.Ident id) ->
        lastName op = Some "op_PipeRight" && id.idText = "ignore"
    | SynExpr.App(funcExpr = SynExpr.Ident id) -> id.idText = "ignore"
    | _ -> false

/// What kind of statement a unit expression in a sequence is.
let statementKind (e: SynExpr) =
    match e with
    | SynExpr.LongIdentSet _
    | SynExpr.Set _
    | SynExpr.DotSet _
    | SynExpr.DotIndexedSet _
    | SynExpr.NamedIndexedPropertySet _
    | SynExpr.DotNamedIndexedPropertySet _ -> "an assignment (`x <- v`, `a.[i] <- v`, `o.P <- v`)"
    | SynExpr.For _
    | SynExpr.ForEach _
    | SynExpr.While _ -> "a loop"
    | SynExpr.IfThenElse(elseExpr = None; thenExpr = t) when isRaise t -> "a guard (`if c then failwith ...`)"
    | SynExpr.IfThenElse(elseExpr = None) -> "an `if` without `else`"
    | e when isPipeToIgnore e -> "a call whose result is ignored (`|> ignore`)"
    | e when isRaise e -> "a `raise` or `failwith`"
    | e ->
        match headFunction e |> Option.bind lastName with
        | Some n when isLogging n -> "printing or logging (`printfn`, `log...`, `Write...`, `...Debug...`)"
        | Some _ -> "another call"
        | None -> "something else"

let isFunctionBinding (b: SynBinding) =
    match b with
    | SynBinding(headPat = SynPat.LongIdent(argPats = SynArgPats.Pats(_ :: _))) -> true
    | SynBinding(headPat = SynPat.LongIdent(argPats = SynArgPats.NamePatPairs(pats = _ :: _))) -> true
    | _ -> false

let rec returnTypeClass (t: SynType) =
    match t with
    | SynType.Paren(innerType = t) -> returnTypeClass t
    | SynType.LongIdent(SynLongIdent(id = ids)) ->
        match (List.last ids).idText with
        | "unit" -> "unit"
        | "bool" -> "bool"
        | "int"
        | "int64"
        | "int32"
        | "int16"
        | "uint32"
        | "uint64"
        | "byte"
        | "float"
        | "double"
        | "decimal"
        | "float32" -> "a number"
        | "string" -> "string"
        | _ -> "another type"
    | SynType.App(typeName = SynType.LongIdent(SynLongIdent(id = ids))) ->
        match (List.last ids).idText with
        | "option"
        | "Option"
        | "voption"
        | "ValueOption" -> "an option"
        | "list"
        | "List"
        | "array"
        | "seq"
        | "Set"
        | "Map"
        | "ResizeArray" -> "a collection"
        | "Result" -> "a Result"
        | "Async"
        | "Task"
        | "ValueTask" -> "Async or Task"
        | _ -> "another type"
    | SynType.Array _ -> "a collection"
    | _ -> "another type"

let isTrivialBody (e: SynExpr) =
    match e with
    | SynExpr.Const _
    | SynExpr.Ident _
    | SynExpr.LongIdent _
    | SynExpr.Null _ -> true
    | _ -> false

let isCatchAll (p: SynPat) =
    match p with
    | SynPat.Wild _
    | SynPat.Named _ -> true
    | _ -> false

let coreMath =
    set [ "min"; "max"; "abs"; "ceil"; "floor"; "round"; "truncate"; "sign" ]

let mathMethods =
    set [ "Max"; "Min"; "Abs"; "Ceiling"; "Floor"; "Round"; "Truncate"; "Sign" ]

let defaulting =
    set
        [
            "defaultArg"
            "Option.defaultValue"
            "Option.defaultWith"
            "ValueOption.defaultValue"
            "ValueOption.defaultWith"
            "Option.orElse"
            "Option.orElseWith"
            "Result.defaultValue"
            "Result.defaultWith"
        ]

let resumableWords =
    [
        "__useResumableCode"
        "__stateMachine"
        "__resumeAt"
        "__resumableEntry"
        "ResumableCode"
    ]

let add (dict: Dictionary<string, int>) (key: string) =
    dict[key] <- dict.GetValueOrDefault key + 1

let count (counts: Dictionary<string, int>) (file: string) =
    let text = File.ReadAllText file

    let options =
        { FSharpParsingOptions.Default with
            SourceFiles = [| file |]
        }

    let parsed =
        checker.ParseFile(file, SourceText.ofString text, options)
        |> Async.RunSynchronously

    let c = add counts

    let lines = text.Split('\n')

    let slice (r: range) =
        [ for l in r.StartLine .. r.EndLine -> lines[l - 1] ] |> String.concat "\n"

    let resumable = Dictionary<range, bool>()

    let isResumable (b: SynBinding) =
        let r = b.RangeOfBindingWithRhs

        match resumable.TryGetValue r with
        | true, v -> v
        | _ ->
            let t = slice r
            let v = resumableWords |> List.exists (fun w -> t.Contains w)
            resumable[r] <- v
            v

    let inResumable (path: SyntaxVisitorPath) =
        path
        |> List.exists (function
            | SyntaxNode.SynBinding b -> isResumable b
            | _ -> false)

    let names = Environment.GetEnvironmentVariable "SPIKE_NAMES" = "1"

    let visit (path: SyntaxVisitorPath) (node: SyntaxNode) =
        match node with
        | _ when inQuotation path || inLiteral path -> ()
        | SyntaxNode.SynBinding b when isResumable b -> c "Skipped: a binding that defines resumable code"
        | _ when inResumable path -> ()

        // ---- bodies: what return-value replacement would change, one site a function or member
        | SyntaxNode.SynBinding(SynBinding(returnInfo = ret; expr = body) as b) when not (isLiteralBinding b) ->
            let isMember =
                match List.tryHead path with
                | Some(SyntaxNode.SynMemberDefn _) -> true
                | _ -> false

            let local =
                path
                |> List.exists (function
                    | SyntaxNode.SynExpr _ -> true
                    | _ -> false)

            if isMember || (isFunctionBinding b && not local) then
                let kind = if isMember then "a member" else "a module-level function"
                c $"Body: {kind}"

                if isTrivialBody body then
                    c "Body: trivial (a constant or a name), skipped as Descartes skips them"
                else
                    let returns =
                        match ret with
                        | Some(SynBindingReturnInfo(typeName = t)) -> returnTypeClass t
                        | None -> "not annotated"

                    c $"Body, not trivial, by its return annotation: {returns}"
            elif isFunctionBinding b && local then
                c "Body: a local function (inside another)"

        | SyntaxNode.SynExpr expr ->
            // ---- statements: the first expression of a sequence (`a; b`, or `a` on its own line before `b`), which
            //      F# requires to be unit. Found from the child's side: ParsedInput.fold doesn't call the folder for
            //      every Sequential (it skipped one whose first expression is a `for` loop), though it visits its
            //      children with the Sequential on their path.
            match path with
            | SyntaxNode.SynExpr(SynExpr.Sequential(isTrueSeq = true; expr1 = first)) :: rest when
                obj.ReferenceEquals(first, expr) && not (inCollectionElements path)
                ->
                if inComputationExpression rest then
                    match expr with
                    | SynExpr.YieldOrReturn _
                    | SynExpr.YieldOrReturnFrom _ -> ()
                    | SynExpr.DoBang _ -> c "Statement, in a computation expression: `do! x`"
                    | _ -> c $"Statement, in a computation expression: {statementKind expr}"
                else
                    let kind = statementKind expr
                    c $"Statement: {kind}"

                    if names && (kind = "another call" || kind = "something else") then
                        let n =
                            headFunction expr
                            |> Option.bind fullName
                            |> Option.defaultValue (expr.GetType().Name)

                        eprintfn "NAME\t%s\t%s" kind n
            | _ -> ()

            match expr with
            // ---- a guard's raise anywhere (`if c then failwith "x"`), statement or not
            | SynExpr.IfThenElse(elseExpr = None; thenExpr = t) when isRaise t ->
                c "Guard: `if c then raise ...` (any position)"

            // ---- match arms that can go, with a catch-all arm to fall to
            | SynExpr.Match(clauses = clauses)
            | SynExpr.MatchLambda(matchClauses = clauses)
            | SynExpr.MatchBang(clauses = clauses) when clauses.Length >= 2 ->
                let (SynMatchClause(pat = lastPat; whenExpr = lastWhen)) = List.last clauses

                if isCatchAll lastPat && lastWhen.IsNone then
                    for _ in 1 .. clauses.Length - 1 do
                        c "Match arm, removable (a catch-all arm follows)"
                else
                    for _ in clauses do
                        c "Match arm, no catch-all (removal would warn FS0025)"

            | SynExpr.TryWith(withCases = cases) ->
                for _ in cases do
                    c "Exception handler (`try ... with` case)"
            | SynExpr.TryFinally _ -> c "`finally` block"

            // ---- record copy-and-update fields
            | SynExpr.Record(copyInfo = Some _; recordFields = fields) ->
                for _ in fields do
                    c "Record update field (`{ r with F = v }`)"
            | SynExpr.AnonRecd(copyInfo = Some _; recordFields = fields) ->
                for _ in fields do
                    c "Record update field (`{ r with F = v }`)"

            // ---- non-empty collection literals and comprehensions
            | SynExpr.ArrayOrListComputed(expr = inner) ->
                match inner with
                | SynExpr.IndexRange _ -> c "Range (`[a .. b]`)"
                | _ -> c "Collection literal or comprehension, not empty (`[a; b]`, `[ for ... ]`)"
            | SynExpr.ArrayOrList(exprs = _ :: _) ->
                c "Collection literal or comprehension, not empty (`[a; b]`, `[ for ... ]`)"
            | SynExpr.ComputationExpr(expr = _) when
                (match List.tryHead path with
                 | Some(SyntaxNode.SynExpr(SynExpr.App(funcExpr = SynExpr.Ident id))) -> id.idText = "seq"
                 | _ -> false)
                ->
                c "Collection literal or comprehension, not empty (`[a; b]`, `[ for ... ]`)"

            // ---- loops' bounds
            | SynExpr.For _ -> c "Range (`for i = a to b`)"
            | SynExpr.ForEach(enumExpr = SynExpr.IndexRange _) -> c "Range (`for i in a .. b`)"

            // ---- unary operators and functions
            | SynExpr.App(isInfix = false; funcExpr = f) ->
                match fullName f with
                | Some "not" -> c "`not x`"
                | Some("op_UnaryNegation" | "~-") -> c "Unary minus on a value (`-x`)"
                | Some("incr" | "decr") -> c "`incr` or `decr`"
                | Some n when coreMath.Contains n ->
                    c "Core math function (`min`, `max`, `abs`, `ceil`, `floor`, `round`, ...)"
                | Some n when
                    n.StartsWith("Math.", StringComparison.Ordinal)
                    && mathMethods.Contains(n.Substring 5)
                    ->
                    c "Core math function (`min`, `max`, `abs`, `ceil`, `floor`, `round`, ...)"
                | Some n when defaulting.Contains n -> c "Defaulting (`defaultArg`, `Option.defaultValue`, ...)"
                | _ -> ()
            | SynExpr.Ident id when id.idText = "op_UnaryNegation" -> c "Unary minus on a value (`-x`)"
            | _ -> ()
        | _ -> ()

    ParsedInput.fold (fun () path node -> visit path node) () parsed.ParseTree

let files (folder: string) =
    Directory.EnumerateFiles(folder, "*.fs", SearchOption.AllDirectories)
    |> Seq.filter (fun f ->
        let parts = f.Split(Path.DirectorySeparatorChar)
        not (Array.contains "bin" parts || Array.contains "obj" parts))
    |> Seq.sort

[<EntryPoint>]
let main argv =
    let results =
        [
            for arg in argv do
                let name, folders =
                    match arg.Split('=', 2) with
                    | [| n; f |] -> n, f.Split(',')
                    | _ -> failwith $"not name=folder,...: {arg}"

                let counts = Dictionary<string, int>()
                let mutable n = 0

                for folder in folders do
                    for f in files folder do
                        n <- n + 1
                        count counts f

                name, n, counts
        ]

    let keys =
        results
        |> List.collect (fun (_, _, c) -> List.ofSeq c.Keys)
        |> List.distinct
        |> List.sort

    let names = results |> List.map (fun (n, files, _) -> $"{n} ({files} files)")
    printfn "| Candidate | %s |" (String.concat " | " names)
    printfn "|---|%s" (String.replicate results.Length "---|")

    for k in keys do
        let values = results |> List.map (fun (_, _, c) -> string (c.GetValueOrDefault k))
        printfn "| %s | %s |" k (String.concat " | " values)

    0
