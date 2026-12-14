// Compares two Instar reports of the same code mutant by mutant (M2 T6: a parallel run against a serial one, sampled
// alike with the same seed). Mutants are keyed as acceptance/run.fsx keys them: file, start, end, mutator and
// replacement. Classes as the acceptance comparison groups them: detected (Killed, Timeout, RuntimeError), Survived,
// NoCoverage, and each other status a class of its own.
//
//   dotnet fsi tools/compare-reports/compare.fsx <first report.json> <second report.json>
//
// Prints the counts and every mutant in another class or only in one report. Exit code 0 when every mutant is in both
// and in the same class, 1 when not, 2 for a usage error.

open System.IO
open System.Text.Json

let args = fsi.CommandLineArgs |> Array.skip 1

if args.Length <> 2 then
    eprintfn "usage: dotnet fsi tools/compare-reports/compare.fsx <first report.json> <second report.json>"
    exit 2

/// Each mutant by key, with its status.
let statuses (path: string) =
    use doc = JsonDocument.Parse(File.ReadAllText path)

    let position (p: JsonElement) =
        $"""{p.GetProperty("line").GetInt32()}:{p.GetProperty("column").GetInt32()}"""

    [
        for file in doc.RootElement.GetProperty("files").EnumerateObject() do
            for m in file.Value.GetProperty("mutants").EnumerateArray() ->
                let location = m.GetProperty "location"

                let replacement =
                    match m.TryGetProperty "replacement" with
                    | true, r when r.ValueKind = JsonValueKind.String -> r.GetString()
                    | _ -> ""

                let key =
                    String.concat
                        "  "
                        [
                            file.Name
                            position (location.GetProperty "start")
                            position (location.GetProperty "end")
                            m.GetProperty("mutatorName").GetString()
                            replacement
                        ]

                key, m.GetProperty("status").GetString()
    ]
    |> Map.ofList

let classOf =
    function
    | "Killed"
    | "Timeout"
    | "RuntimeError" -> "detected"
    | other -> other

let first = statuses args[0]
let second = statuses args[1]
let keys = Set.union (first |> Map.keys |> Set.ofSeq) (second |> Map.keys |> Set.ofSeq)

let rows =
    [
        for k in keys ->
            k, Map.tryFind k first, Map.tryFind k second
    ]

let onlyOne =
    rows |> List.filter (fun (_, a, b) -> a.IsNone || b.IsNone)

let otherClass =
    rows
    |> List.choose (fun (k, a, b) ->
        match a, b with
        | Some a, Some b when classOf a <> classOf b -> Some(k, a, b)
        | _ -> None)

let sameClassOtherStatus =
    rows
    |> List.filter (fun (_, a, b) ->
        match a, b with
        | Some a, Some b -> a <> b && classOf a = classOf b
        | _ -> false)

printfn "- **First:** `%s`" args[0]
printfn "- **Second:** `%s`" args[1]
printfn "- **Mutants:** %d in the first, %d in the second" first.Count second.Count

printfn
    "- **Same status:** %d; **same class, another status:** %d; **another class:** %d; **in one only:** %d"
    (rows.Length - onlyOne.Length - otherClass.Length - sameClassOtherStatus.Length)
    sameClassOtherStatus.Length
    otherClass.Length
    onlyOne.Length

for k, a, b in otherClass do
    printfn "- another class: `%s`  %s -> %s" k a b

for k, a, b in onlyOne do
    printfn "- in one only: `%s`  %A -> %A" k a b

exit (if otherClass.IsEmpty && onlyOne.IsEmpty then 0 else 1)
