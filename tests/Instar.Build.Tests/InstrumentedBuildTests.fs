module Instar.Build.Tests.InstrumentedBuildTests

open System
open System.IO
open Xunit
open Instar.Build
open Instar.FSharp.Generator
open Instar.Build.Tests.Fixtures

let private ignoreCase = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()

[<Fact>]
let ``the instrumented build rolls back a broken inline function but no warning, then succeeds, all inside .instar``
    ()
    =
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
            Assert.Equal<Set<int>>(set [ 1 ], generation.Sites |> List.filter _.Dropped |> List.map _.Id |> set)
        | InstrumentedBuild.Failed mapping -> failwithf "the build failed: %A" mapping.Unmapped

        // Lib builds: FS3569 at the mutated || stays a warning, though Lib treats warnings as errors. App fails on
        // addGeneric, the inline function the real compiler names in its message.
        Assert.Equal<(Set<int> * string list * int list) list>(
            [ Set.empty, [ "FS0001" ], [ 1 ] ],
            result.Rounds
            |> List.map (fun r -> r.Dropped, r.Errors |> List.map _.Code |> List.distinct, r.Mapping.Sites)
        )

        Assert.Equal<(int * string) list>(
            [ 1, "FS0001" ],
            InstrumentedBuild.rollbackCauses result
            |> Map.toList
            |> List.map (fun (id, e) -> id, e.Code)
        )

        Assert.Contains(
            InstrumentedBuild.output result.Rounds.Head.Step,
            fun l -> l.Contains("warning FS3569", StringComparison.Ordinal)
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

// A restore target's command that fails: MSBuild says only that it exited with a code (MSB3073) at quiet verbosity,
// so the restore runs again at normal verbosity for what the command printed (M5 T4).
[<Fact>]
let ``what a restore target's failing command printed is in the restore's details`` () =
    withTempDir "instar-restore-" (fun root ->
        // A C# project: its restore needs no package, so the test needs no feed.
        let project = Path.Combine(root, "Fails.csproj")

        File.WriteAllText(
            project,
            """<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
  <Target Name="FailingRestoreStep" BeforeTargets="CollectPackageReferences">
    <Exec Command="echo the lock file is out of date: run paket install &amp;&amp; echo second line &amp;&amp; exit 3" />
  </Target>
</Project>
"""
        )

        let settings: InstrumentedBuild.Settings =
            {
                Root = root
                Output = Path.Combine(root, ".instar")
                Projects = [ project ]
                Configuration = "Debug"
                Timeout = TimeSpan.FromMinutes 5.0
            }

        let restore = InstrumentedBuild.restore settings
        Assert.False(InstrumentedBuild.succeeded restore)
        let all = String.concat "\n" (InstrumentedBuild.output restore @ restore.Details)
        Assert.Contains("MSB3073", all)
        // The quiet output's MSB3073 quotes the command; the details give what it printed, a line each.
        Assert.Contains(restore.Details, fun l -> l.EndsWith(" printed:", StringComparison.Ordinal))
        Assert.Contains("  the lock file is out of date: run paket install", restore.Details |> List.map _.TrimEnd())
        Assert.Contains("  second line", restore.Details |> List.map _.TrimEnd()))

[<Fact>]
let ``a failing command's lines are those between its echo and its error`` () =
    let log =
        [
            "Build started."
            "     1>FailingRestoreStep:"
            "         echo oops && exit 3"
            "         oops"
            ""
            "         Error:"
            "         more: and more"
            """     1>/work/Fails.fsproj(6,5): error MSB3073: The command "echo oops  &&  exit 3 " exited with code 3."""
            """/work/Fails.fsproj(6,5): error MSB3073: The command "echo oops && exit 3" exited with code 3."""
            """/work/Other.fsproj(6,5): error MSB3073: The command "unechoed" exited with code 1."""
        ]

    Assert.Equal<(string * string list) list>(
        [ "echo oops && exit 3", [ "oops"; "Error:"; "more: and more" ] ],
        InstrumentedBuild.commandOutput log
    )
