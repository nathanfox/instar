module Instar.FSharp.Generator.Tests.ProjectsTests

open System
open System.Diagnostics
open System.IO
open Xunit
open Instar.FSharp.Generator
open Instar.FSharp.Generator.Projects

let private root = if OperatingSystem.IsWindows() then @"C:\repo" else "/repo"

let private p (relative: string) =
    Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar))

[<Fact>]
let ``user sources are .fs files under the root, outside obj and the excluded folders`` () =
    let isSource = isUserSource false root [ p ".instar" ]

    Assert.True(isSource (p "src/A/Library.fs"))
    Assert.False(isSource (p "src/A/Library.fsi"))
    Assert.False(isSource (p "src/A/Script.fsx"))
    Assert.False(isSource (p "src/A/obj/Debug/net10.0/A.AssemblyInfo.fs"))
    Assert.False(isSource (p ".instar/build/x/Generated.fs"))
    Assert.False(isSource (Path.Combine(root + "2", "Library.fs")))
    Assert.False(isSource (Path.Combine(Path.GetTempPath(), "Library.fs")))

[<Fact>]
let ``an obj folder above the root doesn't count`` () =
    let root = Path.Combine(p "obj", "repo")
    Assert.True(isUserSource false root [] (Path.Combine(root, "src", "Library.fs")))
    Assert.False(isUserSource false root [] (Path.Combine(root, "src", "obj", "Generated.fs")))

[<Fact>]
let ``a file-system root works as the root`` () =
    let fsRoot = Path.GetPathRoot(p "")
    Assert.True(isUserSource false fsRoot [] (Path.Combine(fsRoot, "src", "Library.fs")))

[<Fact>]
let ``ignoring case accepts a differently cased root`` () =
    let upper = p("src/A/Library.fs").ToUpperInvariant()

    Assert.True(isUserSource true root [] upper)
    Assert.False(isUserSource false root [] upper)

/// The fixtures folder, found from the test assembly's folder.
let private fixtures =
    let rec up (dir: DirectoryInfo) =
        let candidate =
            Path.Combine(dir.FullName, "tests", "Instar.FSharp.Generator.Tests", "fixtures")

        if Directory.Exists candidate then candidate
        elif isNull dir.Parent then failwith "fixtures not found"
        else up dir.Parent

    up (DirectoryInfo AppContext.BaseDirectory)

/// Builds the fixture into the artifacts folder: analysis needs referenced projects' assemblies, as after Instar's
/// plain build.
let private build (project: string) (artifacts: string) =
    let info =
        ProcessStartInfo("dotnet", [ "build"; project; $"-p:ArtifactsPath={artifacts}"; "-nologo" ])

    info.RedirectStandardOutput <- true
    info.RedirectStandardError <- true
    use proc = Process.Start info
    let output = proc.StandardOutput.ReadToEndAsync()
    let error = proc.StandardError.ReadToEndAsync()
    proc.WaitForExit()

    if proc.ExitCode <> 0 then
        failwithf "dotnet build failed:\n%s\n%s" output.Result error.Result

[<Fact>]
let ``a multi-targeted project is analyzed for the requested framework, with output kept in the artifacts folder`` () =
    let project = Path.Combine(fixtures, "MultiTarget", "MultiTarget.fsproj")

    let artifacts =
        Path.Combine(Path.GetTempPath(), "instar-tests", Guid.NewGuid().ToString("N"))

    try
        build project artifacts

        let analyses =
            loadAndAnalyze
                (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
                fixtures
                [ "ArtifactsPath", artifacts ]
                Sites.defaultOptions
                (isUserSource (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()) fixtures [ artifacts ])
                [
                    {
                        Path = project
                        TargetFramework = Some "net10.0"
                    }
                    {
                        Path = project
                        TargetFramework = Some "netstandard2.0"
                    }
                ]

        let originals =
            analyses
            |> List.map (function
                | Ok analysis ->
                    Assert.True(analysis.Errors.IsEmpty, String.concat "\n" analysis.Errors)
                    let file = Assert.Single analysis.Files
                    analysis.TargetFramework, (Assert.Single file.Sites).Mutants.Head.Original
                | Error e -> failwith e)

        Assert.Equal<(string * string) list>(
            [ "net10.0", "\" from net10.0\""; "netstandard2.0", "\" from netstandard2.0\"" ],
            originals
        )

        // Building and loading wrote nothing beside the projects.
        for folder in [ "MultiTarget"; "Core" ] do
            Assert.False(Directory.Exists(Path.Combine(fixtures, folder, "obj")))
            Assert.False(Directory.Exists(Path.Combine(fixtures, folder, "bin")))
    finally
        if Directory.Exists artifacts then
            Directory.Delete(artifacts, true)
