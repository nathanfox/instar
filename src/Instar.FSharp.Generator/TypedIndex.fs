/// Facts from the typed tree, keyed by source range, that decide which syntax sites are real: what an operator
/// resolved to and its operand types, the type of a constant or a name, which union case a name built, where
/// FSharp.Core's `string` is called, where format strings are, and which calls are `System.String`'s methods. Sites are picked from the untyped tree, whose ranges are exact; these facts filter them.
module Instar.FSharp.Generator.TypedIndex

open System
open System.Collections.Generic
open FSharp.Compiler.Symbols
open FSharp.Compiler.Text

/// What the typed tree says about one source range.
type TypedFact =
    /// A call of an operator (`op_Addition`, ...), its operand types, and the module that declares it: "" for a
    /// statically resolved trait call.
    | OperatorCall of compiledName: string * operandTypes: FSharpType list * declaringModule: string
    /// A constant of this type.
    | Constant of FSharpType
    /// A union case construction: the union's full name and the case's name.
    | UnionCase of unionName: string * caseName: string
    /// An expression of a `PrintfFormat` type: a format string, which must stay a literal.
    | FormatString
    /// A name's use (`acc`), and the type it has there: a local value, a module-level value (which the typed tree
    /// shows as a call of its getter), or a field (a class's `let` value or constructor parameter, read from `this`).
    | Name of FSharpType
    /// A call of FSharp.Core's `string` function.
    | StringFunction
    /// A call of a method `System.String` declares, instance or static (`s.Trim()`, `String.Equals(a, b, c)`): the
    /// overload called.
    | StringMethodCall of FSharpMemberOrFunctionOrValue

/// A range as a dictionary key.
type Key = int * int * int * int

/// The key of a range.
let keyOf (r: range) : Key =
    r.StartLine, r.StartColumn, r.EndLine, r.EndColumn

/// The typed facts of one implementation file.
type Index =
    {
        Facts: IReadOnlyDictionary<Key, TypedFact list>
        /// Declarations whose walk stopped at the node budget: the rest of each has no facts.
        Truncated: string list
    }

/// The facts at a range, if any.
let factsAt (index: Index) (r: range) =
    match index.Facts.TryGetValue(keyOf r) with
    | true, facts -> facts
    | _ -> []

/// The default node budget: how many typed nodes one declaration may visit before the walk gives up on it.
let defaultNodeBudget = 2_000_000

/// A type's full name after abbreviations, or "" when it has none (a generic parameter, a function, a tuple).
let fullName (t: FSharpType) =
    try
        let t = t.StripAbbreviations()

        if t.HasTypeDefinition then
            t.TypeDefinition.TryFullName |> Option.defaultValue ""
        else
            ""
    with _ ->
        ""

exception private BudgetExceeded

/// The structural equality and comparison members the compiler generates, by compiled name.
let private structuralMembers = set [ "Equals"; "GetHashCode"; "CompareTo" ]

/// Builds the index of one implementation file's declarations. Each top-level declaration may visit at most
/// `nodeBudget` typed nodes, a guard against pathological expressions; one that exceeds it is named in `Truncated`.
let build (nodeBudget: int) (declarations: FSharpImplementationFileDeclaration list) : Index =
    let facts = Dictionary<Key, ResizeArray<TypedFact>>()
    let truncated = ResizeArray<string>()

    let add (r: range) fact =
        let k = keyOf r

        match facts.TryGetValue k with
        | true, l -> l.Add fact
        | _ -> facts[k] <- ResizeArray [ fact ]

    let mutable budget = nodeBudget

    let rec walk (e: FSharpExpr) =
        budget <- budget - 1

        if budget < 0 then
            raise BudgetExceeded

        // FCS throws on some nodes it can't convert; such a node and its children just have no facts.
        try
            if (fullName e.Type).StartsWith("Microsoft.FSharp.Core.PrintfFormat", StringComparison.Ordinal) then
                add e.Range FormatString

            match e with
            | FSharpExprPatterns.Call(_, mfv, _, _, args) when
                mfv.CompiledName.StartsWith("op_", StringComparison.Ordinal)
                ->
                // Where the operator was resolved from: `open Checked` or a user module can shadow the default one.
                let declaring =
                    try
                        match mfv.DeclaringEntity with
                        | Some ent when ent.IsFSharpModule -> ent.FullName
                        | _ -> ""
                    with _ ->
                        ""

                add e.Range (OperatorCall(mfv.CompiledName, args |> List.map _.Type, declaring))
            | FSharpExprPatterns.Call(_, mfv, _, _, _) when
                mfv.LogicalName = "string"
                && (try
                        mfv.DeclaringEntity
                        |> Option.exists (fun ent -> ent.FullName = "Microsoft.FSharp.Core.Operators")
                    with _ ->
                        false)
                ->
                add e.Range StringFunction
            | FSharpExprPatterns.Call(_, mfv, _, _, _) when
                (try
                    mfv.DeclaringEntity
                    |> Option.exists (fun ent -> ent.TryFullName = Some "System.String")
                 with _ ->
                     false)
                ->
                add e.Range (StringMethodCall mfv)
            | FSharpExprPatterns.TraitCall(_, name, _, _, _, args) when name.StartsWith("op_", StringComparison.Ordinal) ->
                add e.Range (OperatorCall(name, args |> List.map _.Type, ""))
            // Not a compiler-generated value: `xs |> if c then List.cons b else id` has one, a list, at `id`'s range.
            | FSharpExprPatterns.Value v when not v.IsCompilerGenerated -> add e.Range (Name e.Type)
            | FSharpExprPatterns.FSharpFieldGet _ -> add e.Range (Name e.Type)
            | FSharpExprPatterns.Call(None, mfv, _, _, []) when mfv.IsValue -> add e.Range (Name e.Type)
            | FSharpExprPatterns.Const(_, t) -> add e.Range (Constant t)
            | FSharpExprPatterns.NewUnionCase(t, case, _) -> add e.Range (UnionCase(fullName t, case.Name))
            | _ -> ()

            for s in e.ImmediateSubExpressions do
                walk s
        with
        | BudgetExceeded -> reraise ()
        | _ -> ()

    let walkWithBudget (name: string) (r: range) (e: FSharpExpr) =
        budget <- nodeBudget

        try
            walk e
        with BudgetExceeded ->
            truncated.Add $"{name} at ({r.StartLine},{r.StartColumn + 1})"

    let rec walkDeclaration d =
        match d with
        | FSharpImplementationFileDeclaration.Entity(_, subs) -> List.iter walkDeclaration subs
        // Real-world trial: the members the compiler generates for unions, records and exceptions (structural Equals,
        // GetHashCode and CompareTo, ToString) have no user source to mutate, and FCS's conversion of some never
        // finishes: Argu's `Assignment`, a three-case union with UseNullAsTrueValue, hung in its generated Equals, and
        // the node budget can't stop a conversion. PoC 2 skipped every compiler-generated declaration, which also
        // skipped a class's `let` functions (the compiler marks them generated too), so their code got no sites (M1
        // T4; fixed in T11b). Skipped now: generated overrides and interface implementations, and anything generated
        // with a structural member's name (the `Equals(T)` overload is neither). A user's generated binding with one
        // of those names, such as a class `let` function called `Equals`, is skipped too: rare, and safe.
        | FSharpImplementationFileDeclaration.MemberOrFunctionOrValue(v, _, _) when
            v.IsCompilerGenerated
            && (v.IsOverrideOrExplicitInterfaceImplementation
                || structuralMembers.Contains v.CompiledName)
            ->
            ()
        | FSharpImplementationFileDeclaration.MemberOrFunctionOrValue(v, _, body) ->
            walkWithBudget v.CompiledName body.Range body
        | FSharpImplementationFileDeclaration.InitAction e -> walkWithBudget "an initialization action" e.Range e

    List.iter walkDeclaration declarations

    let result = Dictionary<Key, TypedFact list>(facts.Count)

    for kv in facts do
        result[kv.Key] <- List.ofSeq kv.Value

    {
        Facts = result
        Truncated = List.ofSeq truncated
    }
