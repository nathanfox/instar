/// Instrumented copy (mutant schemata, written by hand for PoC 1). Ids 60-63; see mutants-paket.json.
module Inventory.Stock

open Instar

type Item = { Sku: string; OnHand: int; Reorder: int }

let needsReorder (i: Item) = if MutantControl.On 60 then i.OnHand < i.Reorder elif MutantControl.On 61 then i.OnHand > i.Reorder else i.OnHand <= i.Reorder

let restock (qty: int) (i: Item) = { i with OnHand = (if MutantControl.On 62 then i.OnHand - qty else i.OnHand + qty) }

let lowStock (items: Item list) =
    items |> List.filter needsReorder |> List.map (fun i -> i.Sku)

let totalUnits (items: Item list) = items |> List.sumBy (fun i -> if MutantControl.On 63 then i.OnHand / 1 else i.OnHand * 1)
