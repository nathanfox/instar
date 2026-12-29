/// Loading projects through MSBuild (Ionide.ProjInfo), type-checking them with the F# compiler service, and finding
/// the sites of each of their source files.
module Instar.FSharp.Generator.Projects

open System
open System.IO
open FSharp.Compiler.CodeAnalysis
open FSharp.Compiler.Diagnostics
open FSharp.Compiler.Text
open Ionide.ProjInfo

/// A project to load, and the framework to load it for: a multi-targeted project needs the one its tests build
/// against, as the referenced outputs of another may not be built (real-world trial: FsToolkit's netstandard2.1).
/// `None` for a single-targeted project, which must not be given one. For a multi-targeted project, `None` leaves the
/// choice to Ionide.ProjInfo: its `TargetFramework` if it sets one too, else the first entry of `TargetFrameworks` as
/// it's written, and an empty or padded entry doesn't load.
type ProjectRequest =
    {
        Path: string
        TargetFramework: string option
    }

/// One loaded project's analysis.
type ProjectAnalysis =
    {
        /// The project file's full path.
        Path: string
        /// The framework it was loaded for, as MSBuild reports it.
        TargetFramework: string
        /// Type-checking errors, as `file(line,col): error FSxxxx: message`.
        Errors: string list
        /// The analyzed source files, in compile order.
        Files: Sites.FileAnalysis list
    }

let private initLock = obj ()
let mutable private toolsPath: (string * Types.ToolsPath) option = None

/// Finds MSBuild through the SDK that `global.json` in or above `root` selects, once per process: MSBuild can only be
/// located once, so a later call with another root gets the first one's (and says so in the first item).
let initialize (root: string) =
    lock initLock (fun () ->
        match toolsPath with
        | Some(first, tools) -> first, tools
        | None ->
            let tools = Init.init (DirectoryInfo root) None
            toolsPath <- Some(root, tools)
            root, tools)

/// Loads the projects through MSBuild with the given global properties (Instar passes `ArtifactsPath`, so restore
/// output and design-time builds stay in its own folder). Each request's framework, if any, is added as
/// `TargetFramework`, in one group per requested framework. Global properties reach referenced projects too, so a
/// project referenced from a group with a framework is loaded for that framework even if it doesn't target it: only
/// the requested projects' results are used for analysis. Returns each group's framework and loaded projects.
let load (root: string) (globalProperties: (string * string) list) (requests: ProjectRequest list) =
    let _, tools = initialize root

    requests
    |> List.groupBy _.TargetFramework
    |> List.map (fun (framework, group) ->
        let properties =
            match framework with
            | Some f -> globalProperties @ [ "TargetFramework", f ]
            | None -> globalProperties

        framework,
        WorkspaceLoader.Create(tools, properties).LoadProjects(group |> List.map _.Path, [], BinaryLogGeneration.Off)
        |> List.ofSeq)

/// Creates the compiler service checker the analysis needs (it keeps the typed tree).
let createChecker () =
    FSharpChecker.Create(keepAssemblyContents = true)

let private comparison ignoreCase =
    if ignoreCase then
        StringComparison.OrdinalIgnoreCase
    else
        StringComparison.Ordinal

/// A folder's full path, ending with a separator.
let private folderPrefix (folder: string) =
    let full = Path.GetFullPath folder

    if Path.EndsInDirectorySeparator full then
        full
    else
        full + string Path.DirectorySeparatorChar

/// Whether a file is the user's own source under `root`: an `.fs` file, not under an `obj` folder inside `root`, nor
/// under one of `excluded` (Instar's output folder). `ignoreCase` follows the file system.
let isUserSource (ignoreCase: bool) (root: string) (excluded: string list) (path: string) =
    let comparison = comparison ignoreCase

    let under (folder: string) =
        path.StartsWith(folderPrefix folder, comparison)

    path.EndsWith(".fs", comparison)
    && under root
    && not (excluded |> List.exists under)
    && not (
        path.Substring((folderPrefix root).Length).Split([| '/'; '\\' |])
        |> Array.exists (fun s -> String.Equals(s, "obj", comparison))
    )

/// Type-checks one project and finds the sites of each source file that `isSource` accepts.
let analyze
    (checker: FSharpChecker)
    (options: Sites.Options)
    (isSource: string -> bool)
    (projectPath: string)
    (targetFramework: string)
    (projectOptions: FSharpProjectOptions)
    : ProjectAnalysis =
    let results = checker.ParseAndCheckProject projectOptions |> Async.RunSynchronously

    let errors =
        results.Diagnostics
        |> Array.filter (fun d -> d.Severity = FSharpDiagnosticSeverity.Error)
        |> Array.map (fun d -> d.ToString())
        |> List.ofArray

    let parsingOptions, _ = checker.GetParsingOptionsFromProjectOptions projectOptions

    let files =
        [
            for implFile in results.AssemblyContents.ImplementationFiles do
                // FCS names an implementation file that has a signature after the signature (Text.fsi for Text.fs).
                let path =
                    if implFile.FileName.EndsWith(".fsi", StringComparison.Ordinal) then
                        implFile.FileName.Substring(0, implFile.FileName.Length - 1)
                    else
                        implFile.FileName

                if isSource path then
                    let text = File.ReadAllText path

                    let parsed =
                        checker.ParseFile(path, SourceText.ofString text, parsingOptions)
                        |> Async.RunSynchronously

                    yield Sites.analyze options (Source.ofText path text) parsed.ParseTree implFile.Declarations
        ]

    {
        Path = projectPath
        TargetFramework = targetFramework
        Errors = errors
        Files = files
    }

/// Loads the requested projects and analyses each of them (not the projects they reference), in request order. The
/// projects they reference must have been built: the compiler service reads their assemblies, from the paths MSBuild
/// resolved for the requested project (each for the right framework), rather than type-checking them from their own
/// loaded options (see `load`). `ignoreCase` follows the file system, for matching the requested paths with MSBuild's.
let loadAndAnalyze
    (ignoreCase: bool)
    (root: string)
    (globalProperties: (string * string) list)
    (options: Sites.Options)
    (isSource: string -> bool)
    (requests: ProjectRequest list)
    =
    let groups = load root globalProperties requests
    let checker = createChecker ()

    [
        for request in requests do
            let path = Path.GetFullPath request.Path

            let loaded =
                groups
                |> List.find (fun (framework, _) -> framework = request.TargetFramework)
                |> snd

            let matching =
                loaded
                |> List.tryFind (fun p -> String.Equals(p.ProjectFileName, path, comparison ignoreCase))

            match matching with
            | Some project ->
                let fcs =
                    { FCS.mapToFSharpProjectOptions project loaded with
                        ReferencedProjects = [||]
                    }

                yield Ok(analyze checker options isSource project.ProjectFileName project.TargetFramework fcs)
            | None -> yield Error $"{path}: MSBuild didn't load this project"
    ]
