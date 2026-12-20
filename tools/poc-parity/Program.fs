/// Usage: PocParity --root <dir> [--project <relative path>]... [--tfm <framework>] --out <sites.tsv> --generated <dir>
///
/// Takes PoC 2's arguments and its rules for them: with no --project, every .fsproj under <root>/src; --tfm applies
/// only to projects whose own file lists that framework in <TargetFrameworks>. Writes one line per site, in PoC 2's
/// order (projects by name, files by path, sites by start), and the refusals to <sites.tsv>.refusals. Writes the
/// instrumented files and operator modules under <dir>, in PoC 2's layout (files/, ops/).
module Instar.Tools.PocParity

open System
open System.IO
open System.Text.RegularExpressions
open Instar.FSharp.Generator

[<EntryPoint>]
let main argv =
    let value i =
        if i + 1 < argv.Length then
            argv[i + 1]
        else
            failwithf "%s needs a value" argv[i]

    let all name =
        argv
        |> Array.mapi (fun i a -> if a = name then Some(value i) else None)
        |> Array.choose id
        |> List.ofArray

    let arg name = all name |> List.tryLast

    let required name =
        arg name |> Option.defaultWith (fun () -> failwithf "%s is required" name)

    let root = Path.GetFullPath(required "--root")
    let ignoreCase = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
    let out = Path.GetFullPath(required "--out")
    let generated = Path.GetFullPath(required "--generated")
    let tfm = arg "--tfm"

    let projects =
        match all "--project" with
        | [] ->
            Directory.GetFiles(Path.Combine(root, "src"), "*.fsproj", SearchOption.AllDirectories)
            |> Array.filter (fun p -> not (p.Contains "/obj/" || p.Contains "/bin/"))
            |> List.ofArray
        | explicit -> explicit |> List.map (fun p -> Path.GetFullPath(Path.Combine(root, p)))

    let listsTfm (path: string) =
        match tfm with
        | None -> false
        | Some t ->
            let m =
                Regex.Match(File.ReadAllText path, "<TargetFrameworks>([^<]*)</TargetFrameworks>")

            m.Success
            && m.Groups[1].Value.Split(';') |> Array.exists (fun x -> x.Trim() = t)

    let requests =
        projects
        |> List.map (fun p ->
            {
                Projects.Path = p
                Projects.TargetFramework = if listsTfm p then tfm else None
            })

    let rel (path: string) =
        Path.GetRelativePath(root, path).Replace('\\', '/')

    let analyses =
        Projects.loadAndAnalyze
            ignoreCase
            root
            []
            // PoC 2's mutators alone, without operators as values: M6's are Instar's own (M6 exit criterion 6).
            { Sites.defaultOptions with
                Mutators = Mutators.classic
                OperatorValues = false
            }
            (Projects.isUserSource ignoreCase root [])
            requests
        |> List.map (function
            | Ok a -> a
            | Error e -> failwith e)

    let refusals =
        [
            for a in analyses |> List.sortBy (fun a -> Path.GetFileNameWithoutExtension a.Path) do
                let name = Path.GetFileNameWithoutExtension a.Path
                eprintfn "%s (%s): %d errors, %d files" name a.TargetFramework a.Errors.Length a.Files.Length

                for f in a.Files |> List.sortBy (fun f -> f.File.Path) do
                    for r in f.Refusals do
                        $"{name}\t{rel f.File.Path}:{r.At.Line}:{r.At.Column}\t%A{r.Reason}"

                    for t in f.Truncated do
                        $"{name}\t{rel f.File.Path}\ttruncated: {t}"
        ]

    // Numbered from 1 and rendered, as PoC 2 does with no --first-id or --drop.
    let generation = Generation.generate root generated 1 Set.empty analyses
    Generation.write generated generation

    let sites =
        [
            for s in generation.Sites do
                let mutants =
                    s.Site.Mutants
                    |> List.map (fun m ->
                        $"{m.Start.Line}:{m.Start.Column}-{m.End.Line}:{m.End.Column} {m.Mutator} {m.Replacement} <- {m.Original}")
                    |> String.concat " | "

                $"{s.Id}\t{s.Marker}\t{s.Project}\t{rel s.File}\t{Sites.kindName s.Site.Kind}\t{s.Site.Enclosing}\t{s.Site.Generic}\t{mutants}"
        ]

    File.WriteAllLines(out, sites)
    File.WriteAllLines(out + ".refusals", refusals)
    eprintfn "%d sites, %d mutants" sites.Length (generation.NextId - 1)
    0
