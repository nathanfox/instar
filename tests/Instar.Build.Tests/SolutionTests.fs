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
let ``a solution's configurations`` () =
    withTempDir "instar-solution-" (fun dir ->
        let configurations (name: string) (text: string) =
            let file = Path.Combine(dir, name)
            File.WriteAllText(file, text)
            Solution.configurations file

        Assert.Equal(Some [ "Debug"; "Release" ], configurations "S.slnx" "<Solution />")

        Assert.Equal(
            Some [ "Debug"; "CI" ],
            configurations
                "S.slnx"
                "<Solution><Configurations><BuildType Name=\"Debug\" /><BuildType Name=\"CI\" /></Configurations><Project Path=\"L.fsproj\"><BuildType Solution=\"CI|*\" Project=\"Release\" /></Project></Solution>"
        )

        Assert.Equal(
            Some [ "Debug"; "Release" ],
            configurations
                "S.sln"
                "Global\r\n\tGlobalSection(SolutionConfigurationPlatforms) = preSolution\r\n\t\tDebug|Any CPU = Debug|Any CPU\r\n\t\tDebug|x64 = Debug|x64\r\n\t\tRelease|Any CPU = Release|Any CPU\r\n\tEndGlobalSection\r\n\tGlobalSection(ProjectConfigurationPlatforms) = postSolution\r\n\t\t{1}.Other|Any CPU.Build.0 = Debug|Any CPU\r\n\tEndGlobalSection\r\nEndGlobal\r\n"
        )

        // It can't be told.
        Assert.Equal(None, configurations "S.sln" "")
        Assert.Equal(None, configurations "S.slnx" "<Solution"))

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

/// What the facts say of the tests of a project with these properties: whether it's a test project, whether it's a test
/// application, and for which of its frameworks.
let private testFacts (properties: string) =
    withTempDir "instar-solution-" (fun dir ->
        let project = Path.Combine(dir, "Tests.fsproj")

        File.WriteAllText(
            project,
            $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup>{properties}</PropertyGroup></Project>"
        )

        let facts = Solution.facts dir [] project |> Result.defaultWith failwith
        facts.IsTestProject, facts.IsTestApplication, facts.TestFrameworks)

/// A property as a package's build files set it: under a condition on the framework.
let private whenFramework (condition: string) (property: string) =
    $"<{property} Condition=\"'$(TargetFramework)' {condition}\">True</{property}>"

[<Fact>]
let ``a project with several frameworks is a test application for those whose own evaluation says so`` () =
    let several = "<TargetFrameworks>net9.0;net10.0</TargetFrameworks>"
    let program = several + "<OutputType>Exe</OutputType>"

    let application condition =
        whenFramework condition "IsTestingPlatformApplication"

    // As a whole it says yes, and for each framework no: YoloDev.Expecto.TestSdk 0.15.3 with VSTest.
    Assert.Equal((false, false, []), testFacts (program + application "== ''"))
    Assert.Equal((true, false, []), testFacts (program + application "== ''" + whenFramework "!= ''" "IsTestProject"))
    // The reverse: a package whose build files aren't imported for the project as a whole.
    Assert.Equal((true, true, [ "net9.0"; "net10.0" ]), testFacts (program + application "!= ''"))
    Assert.Equal((true, true, [ "net10.0" ]), testFacts (program + application "== 'net10.0'"))
    Assert.Equal((false, false, []), testFacts program)
    Assert.Equal((false, false, []), testFacts several)
    // On VSTest, Microsoft.NET.Test.Sdk makes a program of it only when it's evaluated for a framework.
    Assert.Equal((true, false, []), testFacts (several + whenFramework "!= ''" "IsTestProject"))

    // The first framework says nothing of the others.
    Assert.Equal(
        (true, true, [ "net10.0" ]),
        testFacts (
            "<TargetFrameworks>netstandard2.0;net10.0</TargetFrameworks>"
            + application "== 'net10.0'"
        )
    )

    // A list of one is still evaluated as a whole.
    let listOfOne = "<TargetFrameworks>net10.0</TargetFrameworks>"
    Assert.Equal((false, false, []), testFacts (listOfOne + application "== ''"))
    Assert.Equal((true, true, [ "net10.0" ]), testFacts (listOfOne + application "!= ''"))

[<Fact>]
let ``a framework that can't be evaluated doesn't drop the project, unless none can`` () =
    let importing (condition: string) (properties: string) =
        withTempDir "instar-solution-" (fun dir ->
            let project = Path.Combine(dir, "Tests.fsproj")

            File.WriteAllText(
                project,
                $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFrameworks>net48;net9.0;net10.0</TargetFrameworks>{properties}</PropertyGroup><Import Project=\"missing.props\" Condition=\"'$(TargetFramework)' {condition}\" /></Project>"
            )

            Solution.facts dir [] project)

    // A library, with the error kept.
    match importing "== 'net48'" "" with
    | Ok facts ->
        Assert.False facts.IsTestProject
        let framework, error = Assert.Single facts.Unevaluated
        Assert.Equal("net48", framework)
        Assert.Contains("missing.props", error)
    | Error e -> failwith e

    // A test project is built for net48 too, and that build gives the reason: discovery doesn't make one up.
    match importing "== 'net48'" (whenFramework "== 'net10.0'" "IsTestingPlatformApplication") with
    | Ok facts -> Assert.Equal<string list>([ "net48"; "net10.0" ], facts.TestFrameworks)
    | Error e -> failwith e

    match importing "!= ''" "" with
    | Error e -> Assert.Contains("missing.props", e)
    | Ok facts -> failwith $"%A{facts}"

[<Fact>]
let ``a project with one framework is a test project as MSBuild evaluates it`` () =
    let one = "<TargetFramework>net10.0</TargetFramework>"
    let set property = whenFramework "== 'net10.0'" property
    Assert.Equal((true, true, []), testFacts (one + set "IsTestingPlatformApplication"))
    Assert.Equal((true, false, []), testFacts (one + set "IsTestProject"))
    Assert.Equal((false, false, []), testFacts one)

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
