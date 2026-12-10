// Extracts expected verdicts from a Stryker-schema mutation report into a sorted TSV, one line per mutant:
//   file  start  end  mutator  replacement  status
// Mutants are keyed by file, location, mutator and replacement rather than by id, because ids depend on the order in
// which a generator numbers mutants, and M1's product generator may number them differently from the PoC.
// Tabs, newlines and backslashes in replacements are escaped (\t, \n, \r, \\).
// Usage: dotnet fsi acceptance/extract-expected.fsx <mutation-report.json> <output.tsv>

open System.IO
open System.Text.Json

let args = fsi.CommandLineArgs |> Array.skip 1

if args.Length <> 2 then
    eprintfn "usage: dotnet fsi extract-expected.fsx <mutation-report.json> <output.tsv>"
    exit 2

let escape (s: string) =
    s.Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\n", "\\n").Replace("\r", "\\r")

let position (p: JsonElement) =
    sprintf "%d:%d" (p.GetProperty("line").GetInt32()) (p.GetProperty("column").GetInt32())

let report = JsonDocument.Parse(File.ReadAllText args[0])

let rows =
    [
        for file in report.RootElement.GetProperty("files").EnumerateObject() do
            for m in file.Value.GetProperty("mutants").EnumerateArray() do
                let location = m.GetProperty "location"
                let startLine = location.GetProperty("start").GetProperty("line").GetInt32()
                let startColumn = location.GetProperty("start").GetProperty("column").GetInt32()
                let endLine = location.GetProperty("end").GetProperty("line").GetInt32()
                let endColumn = location.GetProperty("end").GetProperty("column").GetInt32()

                let replacement =
                    match m.TryGetProperty "replacement" with
                    | true, r -> r.GetString()
                    | _ -> ""

                let fields =
                    [
                        file.Name
                        position (location.GetProperty "start")
                        position (location.GetProperty "end")
                        m.GetProperty("mutatorName").GetString()
                        escape replacement
                        m.GetProperty("status").GetString()
                    ]

                (file.Name, startLine, startColumn, endLine, endColumn, fields[3], fields[4]), String.concat "\t" fields
    ]
    |> List.sortBy fst
    |> List.map snd

let keys = rows |> List.map (fun r -> r.Substring(0, r.LastIndexOf '\t'))

if List.length (List.distinct keys) <> List.length keys then
    eprintfn "error: two mutants share a key (file, location, mutator, replacement)"
    exit 1

File.WriteAllLines(args[1], "file\tstart\tend\tmutator\treplacement\tstatus" :: rows)
printfn "%d mutants -> %s" rows.Length args[1]
