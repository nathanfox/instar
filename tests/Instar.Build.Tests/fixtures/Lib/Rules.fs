module Rules

// The shape of FSharpLint's SuggestUseAutoProperty.fs, where the real-world trial met FS3569: the mutated `||` moves
// the recursive call out of tail position.
[<TailCall>]
let rec isImmutableValueExpression (args: int) (innerExpr: int list) (continuation: bool -> bool) =
    match innerExpr with
    | [] -> continuation (args = 0)
    | _ :: rest ->
        isImmutableValueExpression
            args
            rest
            (fun prevResult -> prevResult || isImmutableSequentialExpression args innerExpr id)

and [<TailCall>] isImmutableSequentialExpression (args: int) (innerExpr: int list) (continuation: bool -> bool) =
    continuation innerExpr.IsEmpty
