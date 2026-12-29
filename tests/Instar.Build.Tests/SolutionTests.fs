module Instar.Build.Tests.SolutionTests

open System
open System.IO
open Xunit
open Instar.Build
open Instar.Build.Tests.Fixtures

[<Fact>]
let ``find: exactly one solution file`` () =
    withTempDir "instar-solution-" (fun dir ->

        match Solution.find dir with
        | Error e -> Assert.StartsWith("no solution file", e)
        | Ok s -> failwith $"found {s}"

        File.WriteAllText(Path.Combine(dir, "One.slnx"), "<Solution />")
        Assert.Equal(Ok(Path.Combine(dir, "One.slnx")), Solution.find dir)
        File.WriteAllText(Path.Combine(dir, "Two.sln"), "")

        match Solution.find dir with
        | Error e -> Assert.Contains("several solution files", e)
        | Ok s -> failwith $"found {s}")

[<Fact>]
let ``projects and their facts, read through dotnet and MSBuild`` () =
    withFixtures (fun root ->

        File.WriteAllText(
            Path.Combine(root, "Fixtures.slnx"),
            "<Solution>\n  <Folder Name=\"/src/\">\n    <Project Path=\"Lib/Lib.fsproj\" />\n  </Folder>\n  <Project Path=\"App/App.fsproj\" />\n</Solution>\n"
        )

        let solution = Solution.find root |> Result.defaultWith failwith
        let projects = Solution.projects solution |> Result.defaultWith failwith
        let app = Path.Combine(root, "App", "App.fsproj")
        let lib = Path.Combine(root, "Lib", "Lib.fsproj")
        Assert.Equal<string list>([ app; lib ], List.sort projects)

        let facts = Solution.facts root [] app |> Result.defaultWith failwith
        Assert.Equal(app, facts.Path)
        Assert.True facts.IsFSharp
        Assert.False facts.IsTestApplication
        Assert.Equal<string list>([ lib ], facts.References)

        let libFacts = Solution.facts root [] lib |> Result.defaultWith failwith
        Assert.Empty libFacts.References)

[<Fact>]
let ``a project's frameworks are read as MSBuild reads them: trimmed, without empty entries`` () =
    withTempDir "instar-solution-" (fun dir ->
        let frameworks (properties: string) =
            let project = Path.Combine(dir, "Lib.fsproj")

            File.WriteAllText(
                project,
                $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup>{properties}</PropertyGroup></Project>"
            )

            let facts = Solution.facts dir [] project |> Result.defaultWith failwith
            facts.TargetFramework, facts.TargetFrameworks

        Assert.Equal(("net10.0", []), frameworks "<TargetFramework>net10.0</TargetFramework>")

        Assert.Equal(
            ("", [ "net8.0"; "net10.0" ]),
            frameworks "<TargetFrameworks>\n  ;net8.0;\n  net10.0;\n</TargetFrameworks>"
        ))

[<Fact>]
let ``facts of a project MSBuild can't evaluate are an error`` () =
    withTempDir "instar-solution-" (fun dir ->
        let broken = Path.Combine(dir, "Broken.fsproj")
        File.WriteAllText(broken, "<Project><Oops")

        match Solution.facts dir [] broken with
        | Error e -> Assert.Contains("evaluating", e)
        | Ok f -> failwith $"got {f}")

[<Fact>]
let ``a classic .sln's Windows separators are read on every system`` () =
    withFixtures (fun root ->

        File.WriteAllText(
            Path.Combine(root, "Fixtures.sln"),
            String.concat
                "\r\n"
                [
                    "Microsoft Visual Studio Solution File, Format Version 12.00"
                    "# Visual Studio Version 17"
                    "Project(\"{F2A71F9B-5D33-465A-A702-920D77279786}\") = \"App\", \"App\\App.fsproj\", \"{11111111-1111-1111-1111-111111111111}\""
                    "EndProject"
                    "Global"
                    "EndGlobal"
                    ""
                ]
        )

        let projects =
            Solution.projects (Path.Combine(root, "Fixtures.sln"))
            |> Result.defaultWith failwith

        Assert.Equal<string list>([ Path.Combine(root, "App", "App.fsproj") ], projects))

[<Fact>]
let ``Instar's folder gets a .gitignore when Instar creates it, and a user's folder keeps its own`` () =
    withTempDir "instar-solution-" (fun dir ->
        let created = Path.Combine(dir, "out")
        InstrumentedBuild.prepareOutput created
        Assert.Equal("*\n", File.ReadAllText(Path.Combine(created, ".gitignore")))

        // An existing folder of the user's: no .gitignore added, and an existing one untouched.
        InstrumentedBuild.prepareOutput dir
        Assert.False(File.Exists(Path.Combine(dir, ".gitignore")))
        File.WriteAllText(Path.Combine(dir, ".gitignore"), "bin/\n")
        InstrumentedBuild.prepareOutput dir
        Assert.Equal("bin/\n", File.ReadAllText(Path.Combine(dir, ".gitignore")))

        // .instar is Instar's own, even if it exists already (its .gitignore was deleted).
        let instar = Directory.CreateDirectory(Path.Combine(dir, ".instar")).FullName
        InstrumentedBuild.prepareOutput instar
        Assert.Equal("*\n", File.ReadAllText(Path.Combine(instar, ".gitignore"))))
