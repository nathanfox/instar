// Shows the real gaps among the new mutators' survivors in FsToolkit.ErrorHandling (new-mutators-audit.md), through its
// public API. Run by acceptance/run-probe.sh on an instrumented build of FsToolkit.ErrorHandling.Tests.
#r "FsToolkit.ErrorHandling.dll"

open System.Threading
open System.Threading.Tasks
open FsToolkit.ErrorHandling
open FsToolkit.ErrorHandling.FSharpCore11TaskShims

let scenario name (f: unit -> string list) =
    printfn "== %s" name

    try
        f () |> List.iter (printfn "%s")
    with e ->
        printfn "%s: %s" (e.GetType().Name) e.Message

let ok x : Result<int, string> = Ok(x * 10)

// #2 and #17: arrays of no, one and two elements.
for name, traverse in
    [
        "traverseResultM", (fun (xs: int[]) -> $"%A{Array.traverseResultM ok xs}")
        "traverseResultA", (fun (xs: int[]) -> $"%A{Array.traverseResultA ok xs}")
    ] do
    scenario name (fun () ->
        [
            for xs in [ [||]; [| 1 |]; [| 1; 2 |] ] do
                $"%A{xs} -> {traverse xs}"
        ])

// #397: what token each computation gets. With more than one computation and room to run them together, the docs say
// they get a linked token, which a sibling's fault cancels; run one after another, they get the outer token itself.
scenario "parallelLimit tokens" (fun () ->
    [
        for count in [ 1; 2; 3 ] do
            let computations =
                List.init count (fun i ->
                    fun (token: CancellationToken) -> Task.FromResult $"{i}: can be canceled {token.CanBeCanceled}")

            let results = (Task.parallelLimit 4 CancellationToken.None computations).Result
            $"""{count} computations: {String.concat "; " results}"""
    ])
