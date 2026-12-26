/// Numbering the sites of analyzed projects, and the files that instrument them: a copy of each source file that has
/// sites, rendered, and one module of switch operators per project.
///
/// Layout under the output folder (PoC 2's):
///   files/<project>/<path relative to the root>   instrumented copies (a project's own: a file compiled into two
///                                                  projects gets a rendering for each)
///   ops/<project>.fs                               the switch operators, compiled before the project's sources
module Instar.FSharp.Generator.Generation

open System
open System.IO
open Instar.FSharp.Generator.Sites

/// A site with its id: its mutants are numbered `Id`, `Id + 1`, ... in order.
type NumberedSite =
    {
        Id: int
        /// The project's name.
        Project: string
        /// The source file's full path.
        File: string
        Site: Site
        /// The site's marker text in the instrumented source (`Render.marker`).
        Marker: string
        /// Rolled back: rendered as the original code, its mutants reported as compile errors.
        Dropped: bool
    }

/// An instrumented copy of a source file.
type InstrumentedFile =
    {
        Project: string
        /// The original file's full path.
        Source: string
        /// The copy's full path.
        Path: string
        Text: string
        /// The original's signature file (`X.fsi`), if any. Since F# 9 the type checker pairs X.fsi with X.fs by path,
        /// so it's copied next to the instrumented file.
        Signature: string option
    }

/// A project's module of switch operators.
type OperatorModule =
    {
        Project: string
        /// The project file's full path.
        ProjectFile: string
        Path: string
        Text: string
    }

/// What generation produced.
type Generation =
    {
        /// Every site, dropped ones included, by id.
        Sites: NumberedSite list
        Files: InstrumentedFile list
        OperatorModules: OperatorModule list
        /// The first id after the last mutant.
        NextId: int
    }

/// A site's mutants with their ids.
let mutants (site: NumberedSite) =
    site.Site.Mutants |> List.mapi (fun i m -> site.Id + i, m)

/// The project name of a project file: its file name without the extension. Instar's output, like MSBuild's
/// artifacts folder, is keyed by it.
let projectName (projectPath: string) =
    Path.GetFileNameWithoutExtension projectPath

/// Where a project's instrumented copy of a source file goes: its path relative to the root, under
/// `files/<project>/`. A file outside the root (a linked `../shared/X.fs`, or another drive) goes under
/// `files/<project>/_outside/` by its full path, so no copy can land outside the output folder, let alone on a source.
let copyPath (root: string) (outDir: string) (project: string) (file: string) =
    let folder = Path.GetFullPath(Path.Combine(outDir, "files", project))
    let relative = Path.GetRelativePath(root, file)

    let outside =
        Path.IsPathRooted relative
        || relative = ".."
        || relative.StartsWith("../", StringComparison.Ordinal)
        || relative.StartsWith(@"..\", StringComparison.Ordinal)

    let relative =
        if outside then
            Path.Combine("_outside", (Path.GetFullPath file).Replace(":", "").TrimStart('/', '\\'))
        else
            relative

    let copy = Path.GetFullPath(Path.Combine(folder, relative))

    if not (copy.StartsWith(folder + string Path.DirectorySeparatorChar, StringComparison.Ordinal)) then
        invalidOp $"the instrumented copy of {file} would be written outside {folder}"

    copy

/// Numbers the sites of the analyzed projects from `firstId` and renders them, except the `dropped` site ids (rolled
/// back), which keep their ids. Projects go in name order, files in path order, and sites in their analysis order,
/// so ids are stable across runs and rollback rounds. Two projects whose names differ only in case, or whose operator
/// modules would have the same name (`My.Lib` and `My-Lib`), are an error: their output would collide.
let generate
    (root: string)
    (outDir: string)
    (firstId: int)
    (dropped: Set<int>)
    (projects: Projects.ProjectAnalysis list)
    : Generation =
    let byName =
        projects
        |> List.groupBy (fun p -> projectName p.Path)
        |> List.sortWith (fun (a, _) (b, _) -> String.CompareOrdinal(a, b))

    for _, group in
        projects
        |> List.groupBy (fun p -> (Render.moduleName (projectName p.Path)).ToUpperInvariant()) do
        if group.Length > 1 then
            let paths = group |> List.map _.Path |> String.concat ", "

            invalidArg
                (nameof projects)
                $"two projects are named alike, so their generated files would collide: {paths}"

    let mutable nextId = firstId
    let sites = ResizeArray<NumberedSite>()
    let files = ResizeArray<InstrumentedFile>()
    let modules = ResizeArray<OperatorModule>()

    for name, group in byName do
        let definitions = ResizeArray<string>()

        for analysis in
            group.Head.Files
            |> List.sortWith (fun a b -> String.CompareOrdinal(a.File.Path, b.File.Path)) do
            let live = ResizeArray<Site * int>()

            for site in analysis.Sites do
                let id = nextId
                nextId <- nextId + site.Mutants.Length
                let isDropped = dropped.Contains id

                sites.Add
                    {
                        Id = id
                        Project = name
                        File = analysis.File.Path
                        Site = site
                        Marker = Render.marker site id
                        Dropped = isDropped
                    }

                if not isDropped then
                    live.Add(site, id)
                    Render.operatorDefinition site id |> Option.iter definitions.Add

            if live.Count > 0 then
                let signature = Path.ChangeExtension(analysis.File.Path, ".fsi")

                files.Add
                    {
                        Project = name
                        Source = analysis.File.Path
                        Path = copyPath root outDir name analysis.File.Path
                        Text = Render.file analysis.File.Text (List.ofSeq live)
                        Signature = if File.Exists signature then Some signature else None
                    }

        modules.Add
            {
                Project = name
                ProjectFile = group.Head.Path
                Path = Path.GetFullPath(Path.Combine(outDir, "ops", name + ".fs"))
                Text = Render.operatorModule name (List.ofSeq definitions)
            }

    {
        Sites = List.ofSeq sites
        Files = List.ofSeq files
        OperatorModules = List.ofSeq modules
        NextId = nextId
    }

/// Writes the instrumented files (and their signature files) and the operator modules, replacing any from an earlier
/// generation under `outDir`.
let write (outDir: string) (generation: Generation) =
    for folder in [ "files"; "ops" ] do
        let path = Path.Combine(outDir, folder)

        if Directory.Exists path then
            Directory.Delete(path, true)

    for f in generation.Files do
        Directory.CreateDirectory(Path.GetDirectoryName f.Path) |> ignore
        File.WriteAllText(f.Path, f.Text)

        f.Signature
        |> Option.iter (fun s -> File.Copy(s, Path.ChangeExtension(f.Path, ".fsi"), true))

    for m in generation.OperatorModules do
        Directory.CreateDirectory(Path.GetDirectoryName m.Path) |> ignore
        File.WriteAllText(m.Path, m.Text)
