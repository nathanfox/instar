/// Paket-managed project. The code is deliberately simple: this solution tests whether a tool
/// can restore and load a Paket solution at all, not tricky F# constructs.
module Inventory.Stock

type Item = { Sku: string; OnHand: int; Reorder: int }

/// Planted gap: OnHand equal to Reorder is never tested.
let needsReorder (i: Item) = i.OnHand <= i.Reorder //@ boundary=survived; *=killed

let restock (qty: int) (i: Item) = { i with OnHand = i.OnHand + qty } //@ *=killed

let lowStock (items: Item list) =
    items |> List.filter needsReorder |> List.map (fun i -> i.Sku)

let totalUnits (items: Item list) = items |> List.sumBy (fun i -> i.OnHand * 1) //@ arith=killed|equiv; *=killed
