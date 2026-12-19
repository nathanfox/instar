/// The project's module of switch operators, as Render.operatorModule writes it, with the switch read from a field the
/// spike sets (Instar's reads MutantControl).
namespace Shapes

module Switch =
    let mutable active = 0

[<AutoOpen>]
module InstarOperators =
    let inline instarOn (id: int) = Switch.active = id

    // Operators as values: the same generated operators as infix sites.
    let inline ( +.! ) a b = if instarOn 40 then ( - ) a b else ( + ) a b
    let inline ( +.% ) a b = if instarOn 41 then ( - ) a b else ( + ) a b
    let inline ( +.? ) a b =
        if instarOn 42 then Microsoft.FSharp.Core.Operators.Checked.( - ) a b
        else Microsoft.FSharp.Core.Operators.Checked.( + ) a b
    let inline ( <.! ) a b = if instarOn 43 then ( <= ) a b elif instarOn 44 then ( >= ) a b else ( < ) a b
    let inline ( =.! ) a b = if instarOn 45 then ( <> ) a b else ( = ) a b

    // List: `@` as a generated operator whose replacements are its operands.
    let inline ( @.! ) a b = if instarOn 20 then a elif instarOn 21 then b else a @ b
    let inline ( @.% ) a b = if instarOn 24 then a elif instarOn 25 then b else a @ b
