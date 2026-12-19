module Instar.Build.Tests.InstrumentedBuildTests

open System
open System.IO
open Xunit
open Instar.Build
open Instar.FSharp.Generator
open Instar.Build.Tests.Fixtures

let private ignoreCase = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()

[<Fact>]
let ``the instrumented build rolls back FS3569 and a broken inline function, then succeeds, all inside .instar`` () =
    withFixtures (fun root ->
        let settings: InstrumentedBuild.Settings =
            {
                Root = root
                Output = Path.Combine(root, ".instar")
                Projects = [ Path.Combine(root, "App", "App.fsproj") ]
                Configuration = "Debug"
                Timeout = TimeSpan.FromMinutes 10.0
            }

        let restore = InstrumentedBuild.restore settings
        Assert.True(InstrumentedBuild.succeeded restore, String.concat "\n" (InstrumentedBuild.output restore))
        Assert.Equal("*\n", File.ReadAllText(Path.Combine(settings.Output, ".gitignore")))
        let plain = InstrumentedBuild.plainBuild settings
        Assert.True(InstrumentedBuild.succeeded plain, String.concat "\n" (InstrumentedBuild.output plain))

        let analyses =
            Projects.loadAndAnalyze
                ignoreCase
                root
                (InstrumentedBuild.globalProperties settings)
                // PoC 2's mutators: the test is about which of these sites roll back.
                { Sites.defaultOptions with
                    Mutators = Mutators.classic
                }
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

        Assert.Equal<(int * string) list>(
            [ 1, "FS0001"; 3, "FS3569" ],
            InstrumentedBuild.rollbackCauses result
            |> Map.toList
            |> List.map (fun (id, e) -> id, e.Code)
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

        // Nothing was written beside the projects, the package Lib makes when it builds included.
        Assert.False(Directory.Exists(Path.Combine(root, "dist")))

        for project in [ "Lib"; "App" ] do
            Assert.False(Directory.Exists(Path.Combine(root, project, "bin")))
            Assert.False(Directory.Exists(Path.Combine(root, project, "obj"))))
