/// Rarely handled features: conditional compilation, quotations, private and internal members.
module EdgeCases.Core.Rare

open FSharp.Linq.RuntimeHelpers

/// Markers assume the default Debug build. In Debug, the `#else` branch isn't compiled,
/// so no tool should generate mutants there.
let buildLabel () =
#if DEBUG
    "debug" //@ *=killed
#else
    "release" //@ *=none
#endif

/// A quotation is data (a syntax tree), not executed code. Inserting a runtime switch here
/// changes the tree. Tools should leave it alone; if they do mutate it, the evaluation test kills it.
let doubleExpr = <@ fun (x: int) -> x * 2 @> //@ numlit=none; *=none|killed

let evalDouble (n: int) =
    let f = LeafExpressionConverter.EvaluateQuotation doubleExpr :?> (int -> int)
    f n

let private secretFactor = 3 //@ numlit=killed

/// Tested directly through InternalsVisibleTo (NUnit project only).
let internal scaleInternal (x: int) = x * secretFactor //@ *=killed

let publicScale (x: int) = scaleInternal x + 1 //@ *=killed
