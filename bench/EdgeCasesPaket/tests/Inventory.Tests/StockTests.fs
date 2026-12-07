module Inventory.Tests.StockTests

open Expecto
open Inventory.Stock

let item sku onHand reorder = { Sku = sku; OnHand = onHand; Reorder = reorder }

[<Tests>]
let tests =
    testList "Stock" [
        // Planted gap: OnHand = Reorder is never tested.
        test "needsReorder" {
            Expect.isTrue (needsReorder (item "A" 2 5)) "below"
            Expect.isFalse (needsReorder (item "B" 10 5)) "above"
        }
        test "restock" { Expect.equal (restock 5 (item "A" 2 5)).OnHand 7 "" }
        test "lowStock" { Expect.equal (lowStock [ item "A" 2 5; item "B" 10 5 ]) [ "A" ] "" }
        test "totalUnits" { Expect.equal (totalUnits [ item "A" 2 5; item "B" 10 5 ]) 12 "" }
    ]
