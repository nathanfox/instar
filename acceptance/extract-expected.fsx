// Extracts expected verdicts from a Stryker-schema mutation report into a sorted TSV, one line per mutant:
//   file  start  end  mutator  replacement  status
// Mutants are keyed by file, location, mutator and replacement rather than by id (reports.fsx says why).
// Tabs, newlines and backslashes in replacements are escaped (\t, \n, \r, \\).
// For a first reference from Instar's own complete run, use run.fsx --report --record, which also checks the run and
// keeps the mutants gained since the trial apart.
// Usage: dotnet fsi acceptance/extract-expected.fsx <mutation-report.json> <output.tsv>

#load "reports.fsx"

let args = fsi.CommandLineArgs |> Array.skip 1

if args.Length <> 2 then
    eprintfn "usage: dotnet fsi extract-expected.fsx <mutation-report.json> <output.tsv>"
    exit 2

let rows =
    Reports.withReport args[0] Reports.mutants |> List.map (fun m -> Reports.key m, m.Status)

if not (Reports.duplicates rows).IsEmpty then
    eprintfn "error: two mutants share a key (file, location, mutator, replacement)"
    exit 1

Reports.writeVerdicts args[1] rows
printfn "%d mutants -> %s" rows.Length args[1]
