module Instar.Build.Tests.InstrumentedBuildTests

open System
open System.IO
open Xunit
open Instar.Build
open Instar.FSharp.Generator

/// The repository's folder, found from the test assembly's.
let private repository =
    let rec up (dir: DirectoryInfo) =
        if File.Exists(Path.Combine(dir.FullName, "Instar.slnx")) then
            dir.FullName
        elif isNull dir.Parent then
            failwith "repository not found"
        else
            up dir.Parent

    up (DirectoryInfo AppContext.BaseDirectory)

/// A copy of the fixtures in a new folder, with the repository's global.json, so the test writes nothing in the
/// repository. The folder's name has characters MSBuild treats specially on its command line and in conditions.
let private copyFixtures () =
    let root =
        Path.Combine(Path.GetTempPath(), "instar-build-tests", Guid.NewGuid().ToString("N"), "it's (a), b")

    let source = Path.Combine(repository, "tests", "Instar.Build.Tests", "fixtures")

    for file in Directory.GetFiles(source, "*", SearchOption.AllDirectories) do
        let relative = Path.GetRelativePath(source, file)

        if
            not (
                relative.Split(Path.DirectorySeparatorChar)
                |> Array.exists (fun s -> s = "bin" || s = "obj")
            )
        then
            let target = Path.Combine(root, relative)
            Directory.CreateDirectory(Path.GetDirectoryName target) |> ignore
            File.Copy(file, target)

    File.Copy(Path.Combine(repository, "global.json"), Path.Combine(root, "global.json"))
    root

let private ignoreCase = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()

[<Fact>]
let ``the instrumented build rolls back FS3569 and a broken inline function, then succeeds, all inside .instar`` () =
    let root = copyFixtures ()

    try
        let settings: InstrumentedBuild.Settings =
            {
                Root = root
                Output = Path.Combine(root, ".instar")
                Projects = [ Path.Combine(root, "App", "App.fsproj") ]
                Configuration = "Debug"
                Timeout = TimeSpan.FromMinutes 10.0
            }

        let restore = InstrumentedBuild.restore settings
        Assert.True(restore.Succeeded, String.concat "\n" restore.Output)
        Assert.Equal("*\n", File.ReadAllText(Path.Combine(settings.Output, ".gitignore")))
        let plain = InstrumentedBuild.plainBuild settings
        Assert.True(plain.Succeeded, String.concat "\n" plain.Output)

        let analyses =
            Projects.loadAndAnalyze
                ignoreCase
                root
                (InstrumentedBuild.globalProperties settings)
                Sites.defaultOptions
                (Projects.isUserSource ignoreCase root [ settings.Output ])
                [
                    {
                        Path = Path.Combine(root, "Lib", "Lib.fsproj")
                        TargetFramework = None
                    }
                ]
            |> List.map (function
                | Ok a -> a
                | Error e -> failwith e)

        Assert.All(analyses, fun a -> Assert.Empty a.Errors)

        let generate dropped =
            Generation.generate root (InstrumentedBuild.generatedPath settings) 1 dropped analyses

        // Ops.fs: addGeneric's + (1); Rules.fs: = (2), || (3).
        let sites =
            (generate Set.empty).Sites
            |> List.map (fun s -> s.Id, s.Site.Mutants.Head.Original)

        Assert.Equal<(int * string) list>([ 1, "+"; 2, "="; 3, "||" ], sites)

        let result = InstrumentedBuild.build settings ignoreCase 3 generate

        match result.Outcome with
        | InstrumentedBuild.Built(generation, _) ->
            Assert.Equal<Set<int>>(set [ 1; 3 ], generation.Sites |> List.filter _.Dropped |> List.map _.Id |> set)
        | InstrumentedBuild.Failed mapping -> failwithf "the build failed: %A" mapping.Unmapped

        // Round 0: Lib fails on FS3569 at the mutated ||, so App isn't built. Round 1: App fails on addGeneric, the
        // inline function the real compiler names in its message.
        Assert.Equal<(Set<int> * string list * int list) list>(
            [ Set.empty, [ "FS3569" ], [ 3 ]; set [ 3 ], [ "FS0001" ], [ 1 ] ],
            result.Rounds
            |> List.map (fun r -> r.Dropped, r.Errors |> List.map _.Code |> List.distinct, r.Mapping.Sites)
        )

        // The test assembly is in the artifacts folder, with the switch beside it.
        let assemblies =
            Msbuild.targetPaths root (InstrumentedBuild.globalProperties settings) (List.head settings.Projects)

        match assemblies with
        | Ok [ app ] ->
            Assert.StartsWith(Path.Combine(settings.Output, "build") + string Path.DirectorySeparatorChar, app)
            Assert.True(File.Exists app)
            Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName app, "Instar.MutantControl.dll")))
        | other -> failwithf "unexpected target paths: %A" other

        // Nothing was written beside the projects.
        for project in [ "Lib"; "App" ] do
            Assert.False(Directory.Exists(Path.Combine(root, project, "bin")))
            Assert.False(Directory.Exists(Path.Combine(root, project, "obj")))
    finally
        try
            Directory.Delete(root, true)
        with _ ->
            ()
