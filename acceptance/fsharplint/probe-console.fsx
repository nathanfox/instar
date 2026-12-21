// Shows the real gaps among the new mutators' survivors in FSharpLint.Console (new-mutators-audit.md), through its
// command line. Run by acceptance/run-probe.sh on an instrumented build of FSharpLint.Console.Tests.
#r "FSharpLint.Core.dll"
#r "dotnet-fsharplint.dll"

open System
open System.IO

let scenario name (f: unit -> string list) =
    printfn "== %s" name

    try
        f () |> List.iter (printfn "%s")
    with e ->
        printfn "%s: %s" (e.GetType().Name) e.Message

// A folder of its own, the same on every run, so that the output repeats: a.fs at the top, b.fs in sub/, c.fs in
// sub/deeper/. Each has a line that a default hint matches.
let root = Path.Combine(Path.GetTempPath(), "instar-probe-console")

if Directory.Exists root then
    Directory.Delete(root, true)

Directory.CreateDirectory(Path.Combine(root, "sub", "deeper")) |> ignore

for path in [ "a.fs"; Path.Combine("sub", "b.fs"); Path.Combine("sub", "deeper", "c.fs") ] do
    File.WriteAllText(Path.Combine(root, path), "module M\n\nlet f a b = not (a = b)\n")

/// The tool's own output for `lint <pattern>`, both streams, with the folder's path shortened and stack traces left
/// out, and its exit code.
let lint (pattern: string) =
    let output = new StringWriter()
    let before, beforeError = Console.Out, Console.Error
    Console.SetOut output
    Console.SetError output

    let code =
        try
            FSharpLint.Console.Program.main [| "lint"; pattern |]
        finally
            Console.SetOut before
            Console.SetError beforeError

    let lines =
        output.ToString().Split('\n')
        |> Array.map (fun line -> line.TrimEnd().Replace(root, "<root>"))
        |> Array.takeWhile (fun line -> not (line.StartsWith "Stack trace:"))

    [
        for line in lines do
            if line <> "" && not (line.StartsWith "Running FSharpLint with") then
                line
        $"exit code {code}"
    ]

// #91: a pattern that matches files with warnings: the tool reports them.
scenario "lint a wildcard" (fun () -> lint (Path.Combine(root, "*.fs")))

// #25: patterns with `**/` once and twice.
for pattern in [ "**/*.fs"; "sub/**/*.fs"; "**/deeper/**/*.fs"; "sub/**/deeper/**/*.fs" ] do
    scenario $"expand {pattern}" (fun () ->
        lint (root + "/" + pattern)
        |> List.filter (fun l ->
            [ "Found"; "No files"; "Lint failed"; "Failed with"; "exit code" ]
            |> List.exists l.StartsWith))
