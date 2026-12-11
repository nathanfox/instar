/// Operand-type filters: which arithmetic swaps still type-check.
module Instar.FSharp.Generator.TypeFilters

open FSharp.Compiler.Symbols
open Instar.FSharp.Generator.TypedIndex

/// A primitive numeric type, for which every arithmetic operator is defined.
let isPrimitiveNumeric (t: FSharpType) =
    match fullName t with
    | "System.Int32"
    | "System.Int64"
    | "System.Int16"
    | "System.SByte"
    | "System.Byte"
    | "System.UInt16"
    | "System.UInt32"
    | "System.UInt64"
    | "System.Double"
    | "System.Single"
    | "System.Decimal"
    | "System.IntPtr"
    | "System.UIntPtr"
    | "System.Numerics.BigInteger" -> true
    | _ -> false

/// A numeric type with a unit of measure (`float<m>`): `*` and `/` change its unit, so only `+` and `-` swap.
let isMeasured (t: FSharpType) =
    let n = fullName t

    n.StartsWith("Microsoft.FSharp.Core.", System.StringComparison.Ordinal)
    && n.Contains '`'
    && (try
            t.StripAbbreviations().GenericArguments.Count > 0
        with _ ->
            false)

/// A generic type parameter (an inline function's `^T`): the compiler decides at each call.
let isGenericParameter (t: FSharpType) =
    try
        t.IsGenericParameter
    with _ ->
        false

/// True when the type defines a member with this compiled name (`op_Multiply`).
let definesOperator (t: FSharpType) (compiled: string) =
    try
        let t = t.StripAbbreviations()

        t.HasTypeDefinition
        && t.TypeDefinition.MembersFunctionsAndValues
           |> Seq.exists (fun m -> m.CompiledName = compiled)
    with _ ->
        false

/// Whether the arithmetic swap `op -> replacement` is kept, given the operand types from the typed tree.
let arithmeticAllowed (op: string) (replacement: string) (operandTypes: FSharpType list) =
    if operandTypes.IsEmpty then
        true // no typed fact: let the compiler (rollback) decide
    elif operandTypes |> List.exists isGenericParameter then
        true
    elif operandTypes |> List.exists isMeasured then
        (op = "+" || op = "-") && (replacement = "+" || replacement = "-")
    elif operandTypes |> List.forall isPrimitiveNumeric then
        true
    else
        operandTypes
        |> List.exists (fun t -> definesOperator t Mutators.compiledName[replacement])
