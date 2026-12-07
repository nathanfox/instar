/// The same checks as the Expecto project, so Paket handling can be tested
/// with a runner every tool supports.
module Inventory.Tests.NUnit.StockTests

open NUnit.Framework
open Inventory.Stock

let item sku onHand reorder = { Sku = sku; OnHand = onHand; Reorder = reorder }

// Planted gap: OnHand = Reorder is never tested.
[<Test>]
let ``needsReorder`` () =
    Assert.That(needsReorder (item "A" 2 5), Is.True)
    Assert.That(needsReorder (item "B" 10 5), Is.False)

[<Test>]
let ``restock`` () = Assert.That((restock 5 (item "A" 2 5)).OnHand, Is.EqualTo 7)

[<Test>]
let ``lowStock`` () =
    Assert.That((lowStock [ item "A" 2 5; item "B" 10 5 ] = [ "A" ]), Is.True)

[<Test>]
let ``totalUnits`` () = Assert.That(totalUnits [ item "A" 2 5; item "B" 10 5 ], Is.EqualTo 12)
