// M4 T1: runs the benchmark sets' counterexamples, for every survivor whose "for any input" truth is not_equivalent.
//
//   dotnet fsi tools/rank-eval/counterexamples.fsx [--only <entry id>]
//
// Each entry's `counterexample` is an expression, evaluated twice in fresh processes, once on the original code and
// once with the mutant applied (the report's replacement at its location), and printed (`%A` for F#, a small
// formatter for C#); an exception prints as "raises <type>". F#: `dotnet fsi` loads the project's files in compile
// order up to the mutated one and opens its module. C#: a throwaway console project compiles the mutated file with
// the expression. The work happens under out/cx/ (ignored by git), inside the repository so its global.json picks the
// SDK; a Directory.Build.props, .targets and Directory.Packages.props there keep the repository's own settings out.
//
// Writes results/counterexamples.md; exits 1 if any counterexample fails to run or gives the same output twice.

#load "Common.fsx"

open System
open System.Diagnostics
open System.IO
open System.Text.RegularExpressions
open RankEval

let args = fsi.CommandLineArgs |> Array.skip 1

let only =
    args |> Array.tryFindIndex ((=) "--only") |> Option.map (fun i -> args[i + 1])

let cxDir = Path.Combine(outDir, "cx")

if Directory.Exists cxDir then
    Directory.Delete(cxDir, true)

Directory.CreateDirectory cxDir |> ignore

for f in
    [
        "Directory.Build.props"
        "Directory.Build.targets"
        "Directory.Packages.props"
    ] do
    File.WriteAllText(Path.Combine(cxDir, f), "<Project />\n")

/// Runs a command; its stdout (trimmed), stderr and exit code.
let run (dir: string) (file: string) (arguments: string list) =
    let psi =
        ProcessStartInfo(file, WorkingDirectory = dir, RedirectStandardOutput = true, RedirectStandardError = true)

    arguments |> List.iter psi.ArgumentList.Add
    use p = Process.Start psi
    let out = p.StandardOutput.ReadToEndAsync()
    let err = p.StandardError.ReadToEndAsync()
    p.WaitForExit()
    out.Result.Trim(), err.Result.Trim(), p.ExitCode

/// The project file nearest above `file`.
let projectOf (suiteRoot: string) (file: string) (extension: string) =
    let rec up (dir: string) =
        match Directory.GetFiles(dir, "*" + extension) with
        | [| p |] -> p
        | _ when Path.GetFullPath dir = Path.GetFullPath suiteRoot -> failwithf "no %s above %s" extension file
        | _ -> up (Path.GetDirectoryName dir)

    up (Path.GetDirectoryName(Path.Combine(suiteRoot, file)))

let compileItems (project: string) =
    Regex.Matches(File.ReadAllText project, "<Compile Include=\"([^\"]+)\"")
    |> Seq.map (fun m ->
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName project, m.Groups[1].Value.Replace('\\', '/'))))
    |> Seq.toList

let mutantOf (e: Text.Json.Nodes.JsonNode) : Mutant =
    {
        Id = ""
        File = str e "file"
        Start = pos e "start"
        End = pos e "end"
        Mutator = str e "mutator"
        Replacement = str e "replacement"
        Status = ""
        Reason = ""
        Binding = ""
        CoveredBy = []
    }

/// The source as it ran: the report's, which must still be the file on disk.
let sourceOf (reports: string * string -> Report) (e: Text.Json.Nodes.JsonNode) =
    let path, hash, _, _ = (reportsOf e).Head
    let r = reports (path, hash)
    let file = str e "file"

    let text =
        r.Sources
        |> Map.toList
        |> List.find (fun (k, _) -> k.Replace('\\', '/').EndsWith file)
        |> snd

    // The C# baseline (2026-12-07) predates PoC 4's marker changes: comments may differ, code mustn't.
    let disk = lines (File.ReadAllText(Path.Combine(fromRoot (str e "root"), file)))

    if stripComments disk <> stripComments (lines text) then
        failwithf "%s's code has changed since the run that %s comes from" file (str e "id")

    lines text

let safe (id: string) =
    Regex.Replace(id, "[^A-Za-z0-9.-]+", "_")

let fsharpVariant (e: Text.Json.Nodes.JsonNode) (source: string[]) (mutated: bool) (dir: string) =
    let suiteRoot = fromRoot (str e "root")
    let target = Path.GetFullPath(Path.Combine(suiteRoot, str e "file"))
    let items = compileItems (projectOf suiteRoot (str e "file") ".fsproj")
    let upTo = items |> List.takeWhile ((<>) target)

    if upTo.Length = items.Length then
        failwithf "%s is not compiled by its project" target

    let text =
        if mutated then
            mutatedSource source (mutantOf e)
        else
            String.concat "\n" source

    File.WriteAllText(Path.Combine(dir, Path.GetFileName target), text)

    let modul =
        source
        |> Array.pick (fun l ->
            let m = Regex.Match(l, @"^module\s+([\w.]+)")
            if m.Success then Some m.Groups[1].Value else None)

    let loads =
        (upTo |> List.map (fun f -> $"\"{f}\"")) @ [ $"\"{Path.GetFileName target}\"" ]
        |> String.concat " "

    File.WriteAllText(
        Path.Combine(dir, "cx.fsx"),
        $"#load {loads}\nopen {modul}\n\n"
        + "let show () =\n"
        + "    try sprintf \"%A\" ("
        + str e "counterexample"
        + ") with e -> \"raises \" + e.GetType().Name\n\n"
        + "printfn \"%s\" (show ())\n"
    )

    match run dir "dotnet" [ "fsi"; "--quiet"; "--exec"; "cx.fsx" ] with
    | out, _, 0 -> Ok out
    | out, err, code -> Error $"fsi exited {code}: {err} {out}"

let csharpProgram (namespaces: string list) (expression: string) =
    (namespaces |> List.map (fun n -> $"using {n};") |> String.concat "\n")
    + "\n\n"
    + "static string Fmt(object? o) => o switch\n"
    + "{\n"
    + "    null => \"null\",\n"
    + "    string s => \"\\\"\" + s + \"\\\"\",\n"
    + "    bool b => b ? \"true\" : \"false\",\n"
    + "    System.Collections.IEnumerable e => \"[\" + string.Join(\", \", e.Cast<object?>().Select(Fmt)) + \"]\",\n"
    + "    _ => o.ToString() ?? \"\",\n"
    + "};\n\n"
    + "string result;\n"
    + $"try {{ result = Fmt({expression}); }}\n"
    + "catch (Exception e) { result = \"raises \" + e.GetType().Name; }\n"
    + "Console.WriteLine(result);\n"

let csharpVariant (e: Text.Json.Nodes.JsonNode) (source: string[]) (mutated: bool) (dir: string) =
    let text =
        if mutated then
            mutatedSource source (mutantOf e)
        else
            String.concat "\n" source

    File.WriteAllText(Path.Combine(dir, Path.GetFileName(str e "file")), text)

    let namespaces =
        source
        |> Array.choose (fun l ->
            let m = Regex.Match(l, @"^namespace\s+([\w.]+)")
            if m.Success then Some m.Groups[1].Value else None)
        |> Array.toList

    File.WriteAllText(Path.Combine(dir, "Program.cs"), csharpProgram namespaces (str e "counterexample"))

    File.WriteAllText(
        Path.Combine(dir, "cx.csproj"),
        "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <OutputType>Exe</OutputType>\n"
        + "    <TargetFramework>net10.0</TargetFramework>\n    <Nullable>enable</Nullable>\n"
        + "    <ImplicitUsings>enable</ImplicitUsings>\n    <LangVersion>latest</LangVersion>\n"
        + "  </PropertyGroup>\n</Project>\n"
    )

    match run dir "dotnet" [ "build"; "-nologo"; "-v"; "q"; "--disable-build-servers" ] with
    | _, _, 0 ->
        match run dir "dotnet" [ "run"; "--no-build" ] with
        | out, _, 0 -> Ok out
        | out, err, code -> Error $"run exited {code}: {err} {out}"
    | out, err, code -> Error $"build exited {code}: {out} {err}"

let reports = reportCache ()

let entries =
    [ "fsharp-bench"; "csharp-bench" ]
    |> List.collect (fun name -> readSet (setFiles |> List.find (fst >> (=) name) |> snd))
    |> List.filter (fun e -> str e "counterexample" <> "")
    |> List.filter (fun e -> only.IsNone || only = Some(str e "id"))

let results =
    entries
    |> List.map (fun e ->
        let id = str e "id"
        let source = sourceOf reports e

        let variant mutated =
            let dir =
                Directory
                    .CreateDirectory(Path.Combine(cxDir, safe id, (if mutated then "mutant" else "original")))
                    .FullName

            if str e "language" = "fsharp" then
                fsharpVariant e source mutated dir
            else
                csharpVariant e source mutated dir

        let original, mutant = variant false, variant true

        let verdict =
            match original, mutant with
            | Ok o, Ok m when o <> m -> "differs"
            | Ok _, Ok _ -> "SAME"
            | _ -> "ERROR"

        printfn "%-8s %s" verdict id
        e, original, mutant, verdict)

let cell (r: Result<string, string>) =
    match r with
    | Ok s -> "`" + s.Replace("|", "\\|") + "`"
    | Error s -> "error: " + s.Replace("|", "\\|").Replace("\n", " ")

let md =
    "# Counterexamples\n\n"
    + "Written by `counterexamples.fsx` (M4 T1): each benchmark survivor whose \"for any input\" truth is "
    + "not_equivalent, with its counterexample evaluated in fresh processes on the original code and on the mutant.\n\n"
    + table
        [
            "Entry"
            "Mutant"
            "Truth as marked"
            "Counterexample"
            "Original"
            "Mutant"
            "Outcome"
        ]
        [
            for e, o, m, v in results ->
                let firstLine (name: string) = (str e name).Split('\n')[0]
                let id, file, mutator = str e "id", str e "file", str e "mutator"

                let line, original, replacement =
                    (pos e "start").Line, firstLine "original", firstLine "replacement"

                [
                    $"`{id}`"
                    $"{file}:{line}, {mutator}, `{original}` → `{replacement}`"
                    str e "truthMarked"
                    "`" + (str e "counterexample").Replace("|", "\\|") + "`"
                    cell o
                    cell m
                    v
                ]
        ]

if only.IsNone then
    Directory.CreateDirectory(Path.Combine(here, "results")) |> ignore
    File.WriteAllText(Path.Combine(here, "results", "counterexamples.md"), md)
    printfn "results/counterexamples.md: %d counterexamples" results.Length
else
    printf "%s" md

if results |> List.exists (fun (_, _, _, v) -> v <> "differs") then
    exit 1
