module Instar.Build.Tests.RestoredTests

open System
open System.IO
open System.Security.Cryptography
open Xunit
open Instar.Build
open Instar.Build.Tests.Fixtures

/// What a restore of a project for net10.0 leaves, with one package, its dependency, and one project that's used for
/// netstandard2.0.
let private assets =
    """{
  "targets": {
    "net10.0": {
      "FSharp.Core/10.0.100": { "type": "package" },
      "NUnit/4.4.0": { "type": "package" },
      "Dependency/1.2.0": { "type": "package" },
      "Lib/1.0.0": { "type": "project", "framework": ".NETStandard,Version=v2.0" }
    },
    "net10.0/osx-arm64": { "Other/9.9.9": { "type": "package" } }
  },
  "libraries": { "Lib/1.0.0": { "type": "project", "msbuildProject": "../src/Library.fsproj" } },
  "project": {
    "frameworks": {
      "net10.0": {
        "dependencies": {
          "FSharp.Core": { "target": "Package", "version": "[10.0.100, )", "autoReferenced": true },
          "NUnit": { "target": "Package", "version": "[4.4.0, )" }
        }
      }
    }
  }
}"""

let private nunit = """<PackageReference Include="NUnit" Version="4.4.0" />"""

/// Reads a project with these properties and items, restored as `assets` says, if it says so.
let private read (properties: string) (items: string) (assets: string option) =
    withTempDir "instar-restored-" (fun dir ->
        let project = Path.Combine(dir, "Tests.fsproj")

        File.WriteAllText(
            project,
            $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup>{properties}</PropertyGroup><ItemGroup>{items}</ItemGroup></Project>"
        )

        assets
        |> Option.iter (fun text ->
            Directory.CreateDirectory(Path.Combine(dir, "obj")) |> ignore
            File.WriteAllText(Path.Combine(dir, "obj", "project.assets.json"), text))

        Solution.facts dir [] project
        |> Result.bind (Restored.read dir [])
        |> Result.defaultWith failwith)

let private one = "<TargetFramework>net10.0</TargetFramework>"

[<Fact>]
let ``a project that isn't restored has nothing to say`` () =
    let restored = read one nunit None
    Assert.Equal(Restored.Missing, restored.State)
    Assert.Empty restored.Frameworks

[<Fact>]
let ``a project that NuGet doesn't restore says so`` () =
    // It's of the .NET SDK, but for a framework.
    Assert.Equal(Restored.NoFramework, (read "" "" None).State)

    withTempDir "instar-restored-" (fun dir ->
        let state (properties: string) =
            let project = Path.Combine(dir, "Shared.shproj")

            File.WriteAllText(
                project,
                $"<Project xmlns=\"http://schemas.microsoft.com/developer/msbuild/2003\"><PropertyGroup>{properties}</PropertyGroup></Project>"
            )

            Solution.facts dir [] project
            |> Result.bind (Restored.read dir [])
            |> Result.defaultWith failwith
            |> _.State

        Assert.Equal(Restored.NotRestorable, state "")
        Assert.Equal(Restored.NotRestorable, state one))

[<Fact>]
let ``a restored project gives its packages, and the framework it uses each project for`` () =
    let restored = read (one + "<OutputType>Exe</OutputType>") nunit (Some assets)
    Assert.Equal(Restored.Current, restored.State)
    let framework = Assert.Single restored.Frameworks
    Assert.Equal("net10.0", framework.Framework)
    Assert.True framework.IsProgram

    Assert.Equal<Map<string, string>>(
        Map [ "fsharp.core", "10.0.100"; "nunit", "4.4.0"; "dependency", "1.2.0" ],
        framework.Packages
    )

    let path, used = Assert.Single(Map.toList framework.References)
    Assert.EndsWith("Library.fsproj", path)
    Assert.True(Path.IsPathRooted path)
    Assert.Equal("netstandard2.0", used)

    let isOnVSTest properties =
        (read (one + properties) nunit (Some assets)).Frameworks.Head.IsMSTestSdkOnVSTest

    Assert.False (read one nunit (Some assets)).Frameworks.Head.IsProgram
    Assert.True(isOnVSTest "<UsingMSTestSdk>true</UsingMSTestSdk><UseVSTest>True</UseVSTest>")
    Assert.False(isOnVSTest "<UsingMSTestSdk>true</UsingMSTestSdk><UseVSTest>false</UseVSTest>")
    Assert.False(isOnVSTest "<UseVSTest>true</UseVSTest>")

[<Fact>]
let ``a restored project says how it gets its entry point`` () =
    let withPackages (names: string list) =
        let entries (show: string -> string) =
            names |> List.map show |> String.concat ", "

        let resolved =
            entries (fun name ->
                $"\"{name}/2.5.3\": {{ \"type\": \"package\", \"build\": {{ \"build/net8.0/{name}.props\": {{ }}, \"build/net8.0/{name}.targets\": {{ }} }} }}")

        $"{{ \"targets\": {{ \"net10.0\": {{ {resolved} }} }}, \"project\": {{ \"frameworks\": {{ \"net10.0\": {{ }} }} }} }}"

    let entryPoint (properties: string) (items: string) (packages: string list) =
        (read (one + properties) items (Some(withPackages packages))).Frameworks.Head.EntryPoint

    let platform = [ "Microsoft.Testing.Platform.MSBuild" ]

    let sources =
        "<CompileAfter Include=\"Last.fs\" /><Compile Include=\"Tests.fs;Main.fs\" /><CompileBefore Include=\"First.fs\" />"

    // The defaults of a package that brings the platform.
    let usual =
        entryPoint "<DefineConstants>$(DefineConstants);MINE</DefineConstants>" sources platform

    Assert.True usual.IsGenerated
    Assert.True usual.IsRegistrationGenerated
    Assert.False usual.IsVSTestsGenerated

    Assert.Equal<(string * bool) list>(
        [ "First.fs", false; "Tests.fs", false; "Main.fs", false; "Last.fs", true ],
        usual.Sources |> List.map (fun (path, isLate) -> Path.GetFileName path, isLate)
    )

    Assert.All(usual.Sources, (fun (path, _) -> Assert.True(Path.IsPathRooted path)))

    // By metadata too. The SDK compiles neither item with these names.
    let ordered =
        entryPoint
            ""
            "<Compile Include=\"Z.fs\" CompileOrder=\"CompileLast\" /><Compile Include=\"Y.fs\" CompileOrder=\"compileafter\" /><Compile Include=\"M.fs\" /><Compile Include=\"A.fs\" CompileOrder=\"CompileFirst\" /><CompileAfter Include=\"X.fs\" /><CompileLast Include=\"No.fs\" /><CompileFirst Include=\"No.fs\" />"
            []

    Assert.Equal<(string * bool) list>(
        [ "A.fs", false; "M.fs", false; "Y.fs", true; "X.fs", true; "Z.fs", true ],
        ordered.Sources
        |> List.map (fun (path, isLate) -> Path.GetFileName path, isLate)
    )

    Assert.Contains("MINE", usual.Symbols)
    Assert.Contains("DEBUG", usual.Symbols)

    let flags =
        entryPoint "<OtherFlags>--define:A --warnon:3390 -d:B --define:\"C\" \"--define:D\"</OtherFlags>" "" []

    Assert.All([ "A"; "B"; "C"; "D" ], (fun symbol -> Assert.Contains(symbol, flags.Symbols)))

    // Off, as the project says, or as xUnit v3 does for its own, which has a switch too.
    let off =
        "<GenerateTestingPlatformEntryPoint>False</GenerateTestingPlatformEntryPoint>"

    let ownOff = "<XunitAutoGeneratedEntryPoint>false</XunitAutoGeneratedEntryPoint>"

    Assert.False (entryPoint off "" platform).IsGenerated
    Assert.True (entryPoint off "" [ "xunit.v3.core.mtp-v2" ]).IsGenerated
    Assert.False (entryPoint (off + ownOff) "" [ "xunit.v3.core.mtp-v2" ]).IsGenerated
    Assert.True (entryPoint ownOff "" platform).IsGenerated

    // The platform alone generates nothing.
    let alone = entryPoint "" "" [ "Microsoft.Testing.Platform" ]
    Assert.False alone.IsGenerated
    Assert.False alone.IsRegistrationGenerated

    Assert.False
        (entryPoint "<GenerateSelfRegisteredExtensions>false</GenerateSelfRegisteredExtensions>" "" platform)
            .IsRegistrationGenerated

    let registers (version: string) =
        let restored = (withPackages platform).Replace("/2.5.3", $"/{version}")
        (read one "" (Some restored)).Frameworks.Head.EntryPoint.IsRegistrationGenerated

    Assert.False(registers "1.2.1")
    Assert.True(registers "1.4.0")

    // xUnit v3 adds files too, each with its switch: its result writers from version 4.
    let after (properties: string) (version: string) =
        let restored =
            (withPackages ("xunit.v3.core.mtp-v2" :: platform)).Replace("/2.5.3", $"/{version}")

        let properties =
            $"<GenerateSelfRegisteredExtensions>false</GenerateSelfRegisteredExtensions>{properties}"

        (read (one + properties) "" (Some restored)).Frameworks.Head.EntryPoint.IsRegistrationGenerated

    let withoutReporters =
        "<XunitRegisterBuiltInRunnerReporters>false</XunitRegisterBuiltInRunnerReporters>"

    let withoutWriters =
        "<XunitRegisterBuiltInResultWriters>false</XunitRegisterBuiltInResultWriters>"

    Assert.True(after "" "3.2.2")
    Assert.False(after withoutReporters "3.2.2")
    Assert.True(after withoutReporters "4.0.4")
    Assert.True(after withoutWriters "4.0.4")
    Assert.False(after (withoutReporters + withoutWriters) "4.0.4")

    // VSTest's, which needs its package, and gives way to a Program.fs of the project's.
    let program = "<GenerateProgramFile>true</GenerateProgramFile>"
    let testSdk = [ "Microsoft.NET.Test.Sdk" ]
    Assert.False (entryPoint program "" []).IsVSTestsGenerated
    Assert.True (entryPoint program sources testSdk).IsVSTestsGenerated
    Assert.False (entryPoint program "<Compile Include=\"Program.fs\" />" testSdk).IsVSTestsGenerated

    // Nor when the package comes through another project, which leaves its build files out.
    let through =
        (withPackages testSdk)
            .Replace("Microsoft.NET.Test.Sdk.props", "_._")
            .Replace("Microsoft.NET.Test.Sdk.targets", "_._")

    Assert.False (read (one + program) sources (Some through)).Frameworks.Head.EntryPoint.IsVSTestsGenerated

    // Nor for .NET Framework, whatever the property says.
    let onFramework =
        read
            $"<TargetFramework>net472</TargetFramework>{program}"
            ""
            (Some((withPackages testSdk).Replace("net10.0", "net472")))

    Assert.False onFramework.Frameworks.Head.EntryPoint.IsVSTestsGenerated

    Assert.False (entryPoint "<GenerateProgramFile>false</GenerateProgramFile>" "" testSdk).IsVSTestsGenerated

[<Fact>]
let ``a project that changed since its restore says how`` () =
    let state properties items =
        (read properties items (Some assets)).State

    Assert.Equal(
        Restored.Outdated "FsCheck was added",
        state one (nunit + """<PackageReference Include="FsCheck" Version="3.0.0" />""")
    )

    Assert.Equal(Restored.Outdated "NUnit was removed", state one "")

    Assert.Equal(
        Restored.Outdated "NUnit is now 5.0.0",
        state one """<PackageReference Include="NUnit" Version="5.0.0" />"""
    )

    Assert.Equal(
        Restored.Outdated "net9.0 was added",
        state "<TargetFrameworks>net10.0;net9.0</TargetFrameworks>" nunit
    )

    // The SDK's own FSharp.Core is another version with each SDK, but one the project gives is compared.
    let fsharpCore version =
        state one (nunit + $"""<PackageReference Update="FSharp.Core" Version="{version}" />""")

    Assert.Equal(Restored.Current, state one nunit)
    Assert.Equal(Restored.Current, fsharpCore "10.0.100")
    Assert.Equal(Restored.Outdated "FSharp.Core is now 10.0.101", fsharpCore "10.0.101")

    // Of the SDK's and the project's, NuGet keeps the first, and warns.
    Assert.Equal(
        Restored.Current,
        state
            (one + "<FSCorePackageVersion>10.0.100</FSCorePackageVersion>")
            (nunit + """<PackageReference Include="FSharp.Core" Version="9.0.300" />""")
    )

    // Metadata's names can be written in any case.
    Assert.Equal(
        Restored.Outdated "NUnit is now 5.0.0",
        state one """<PackageReference Include="NUnit" version="5.0.0" />"""
    )

    // What it asks for now is said too.
    Assert.Equal<string list>(
        [ "FSharp.Core"; "FsCheck"; "NUnit" ],
        (read one ("""<PackageReference Include="FsCheck" Version="3.0.0" />""" + nunit) (Some assets)).Asked
        |> Option.defaultValue []
    )

    // Twice, of which NuGet keeps one.
    Assert.Equal(Restored.Current, state one ("""<PackageReference Include="NUnit" Version="3.14.0" />""" + nunit))

    // A version kept centrally, which the reference doesn't have.
    let central version =
        state
            (one + "<ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>")
            $"""<PackageReference Include="nunit" /><PackageVersion Include="NUnit" Version="{version}" />"""

    Assert.Equal(Restored.Current, central "4.4")
    Assert.Equal(Restored.Outdated "nunit is now 4.5.0", central "4.5.0")
    // One kept for a package that another brings.
    let pinned isPinning (kept: string) (version: string) =
        let recorded =
            assets.Replace("\"dependencies\": {", $"\"centralPackageVersions\": {{ {kept} }}, \"dependencies\": {{")

        (read
            (one
             + $"<ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally><CentralPackageTransitivePinningEnabled>{isPinning}</CentralPackageTransitivePinningEnabled>")
            $"""<PackageReference Include="NUnit" /><PackageVersion Include="NUnit" Version="4.4.0" /><PackageVersion Include="dependency" Version="{version}" /><PackageVersion Include="Unused" Version="1.0.0" />"""
            (Some recorded))
            .State

    let kept = "\"NUnit\": \"4.4.0\", \"Dependency\": \"1.2.0\""
    Assert.Equal(Restored.Current, pinned "true" kept "1.2.0")
    Assert.Equal(Restored.Outdated "Dependency is now 1.3.0", pinned "true" kept "1.3.0")
    Assert.Equal(Restored.Outdated "Dependency is now 1.3.0", pinned "true" "\"NUnit\": \"4.4.0\"" "1.3.0")
    Assert.Equal(Restored.Current, pinned "false" kept "1.3.0")
    // Twice, of which NuGet takes the first.
    Assert.Equal(Restored.Current, central "4.4.0\" /><PackageVersion Include=\"NUnit\" Version=\"4.3.2")

[<Fact>]
let ``a restore that failed says why, unless the project changed since`` () =
    let logged (level: string) =
        assets.Replace(
            "  \"project\": {",
            $$"""  "logs": [{ "code": "NU1201", "level": "{{level}}", "message": "Project L is not compatible.\n  More." }],
  "project": {"""
        )

    Assert.Equal(Restored.Failed "NU1201: Project L is not compatible.", (read one nunit (Some(logged "Error"))).State)

    Assert.Equal(Restored.Current, (read one nunit (Some(logged "Warning"))).State)
    Assert.Equal(Restored.Outdated "NUnit was removed", (read one "" (Some(logged "Error"))).State)

    // In another framework too.
    Assert.Equal(
        Restored.Outdated "net9.0 was added",
        (read "<TargetFrameworks>net10.0;net9.0</TargetFrameworks>" nunit (Some(logged "Error"))).State
    )

[<Fact>]
let ``packages that are gone from NuGet's folder must be restored`` () =
    withTempDir "instar-packages-" (fun folder ->
        let kept =
            assets
                .Replace(
                    "\"libraries\": {",
                    "\"libraries\": { \"NUnit/4.4.0\": { \"type\": \"package\", \"path\": \"nunit/4.4.0\" },"
                )
                .Replace(
                    "  \"targets\"",
                    $"  \"packageFolders\": {{ {Text.Json.JsonSerializer.Serialize folder}: {{}} }}, \"targets\""
                )

        Assert.Equal(Restored.Missing, (read one nunit (Some kept)).State)
        Directory.CreateDirectory(Path.Combine(folder, "nunit", "4.4.0")) |> ignore
        Assert.Equal(Restored.Current, (read one nunit (Some kept)).State)

        // One that a package's own build file references is no change to the project.
        let props = Path.Combine(folder, "nunit", "4.4.0", "More.props")

        File.WriteAllText(
            props,
            "<Project><ItemGroup><PackageReference Include=\"More\" Version=\"1.0.0\" /></ItemGroup></Project>"
        )

        Assert.Equal(
            Restored.Current,
            (read one $"{nunit}</ItemGroup><Import Project=\"{props}\" /><ItemGroup>" (Some kept)).State
        ))

[<Fact>]
let ``a framework of one system is found by its alias`` () =
    let restored =
        read
            "<TargetFramework>net10.0-windows</TargetFramework><EnableWindowsTargeting>true</EnableWindowsTargeting>"
            nunit
            (Some(
                assets
                    .Replace(
                        "\"net10.0\": {\n        \"dep",
                        "\"net10.0-windows7.0\": {\n        \"targetAlias\": \"net10.0-windows\",\n        \"dep"
                    )
                    .Replace("\"net10.0\": {", "\"net10.0-windows7.0\": {")
            ))

    Assert.Equal(Restored.Current, restored.State)
    let framework = Assert.Single restored.Frameworks
    Assert.Equal("net10.0-windows", framework.Framework)
    Assert.Equal("4.4.0", framework.Packages["nunit"])

[<Fact>]
let ``versions are compared as NuGet records them`` () =
    let same asked recorded = Restored.sameVersion asked recorded
    Assert.True(same "4.4.0" "[4.4.0, )")
    Assert.True(same "4.4" "[4.4.0, )")
    Assert.True(same "4.4.0.0" "[4.4.0, )")
    Assert.True(same "1.0.0-RC.1+build" "[1.0.0-rc.1, )")
    Assert.False(same "4.4.1" "[4.4.0, )")
    Assert.False(same "4.4.0.1" "[4.4.0, )")
    Assert.False(same "1.0.0" "[1.0.0-rc.1, )")

    // Ranges and floating versions, as SDK 10's NuGet records them.
    for asked, recorded in
        [
            "5.*", "[5.*, )"
            "*", "[*, )"
            "4.*-*", "[4.*-*, )"
            "4.0.0-*", "[4.0.0-*, )"
            "[5.0.0]", "[5.0.0, 5.0.0]"
            "[4.0,5.0)", "[4.0.0, 5.0.0)"
            "[ 4.0 , 5.0 ]", "[4.0.0, 5.0.0]"
            "(4.0,)", "(4.0.0, )"
            "[4.4,]", "[4.4.0, )"
            "(,4.4]", "(, 4.4.0]"
            "[4.*, 5.0)", "[4.*, 5.0.0)"
        ] do
        Assert.True(same asked recorded, asked)

    Assert.False(same "[5.0.0]" "[3.14.0, 3.14.0]")
    Assert.False(same "[5.0.0]" "[5.0.0, )")
    Assert.False(same "5.0.0" "[5.0.0, 5.0.0]")
    Assert.False(same "5.*" "[3.*, )")
    Assert.False(same "5.*" "[5.0.0, )")
    Assert.False(same "[4.0,5.0]" "[4.0.0, 5.0.0)")

[<Fact>]
let ``long framework names are shortened as NuGet does`` () =
    let expected =
        [
            ".NETCoreApp,Version=v10.0", "net10.0"
            ".NETCoreApp,Version=v3.1", "netcoreapp3.1"
            ".NETStandard,Version=v2.0", "netstandard2.0"
            ".NETFramework,Version=v4.7.2", "net472"
            "net10.0-windows7.0", "net10.0-windows7.0"
        ]

    for long, short in expected do
        Assert.Equal(short, Restored.shortName long)

[<Fact>]
let ``with Paket, the lock file is compared with the one last restored`` () =
    let stateWithProjectHash
        (projectHash: string option)
        (references: (string * string) option)
        (locked: string)
        (cache: string option)
        =
        withTempDir "instar-restored-" (fun dir ->
            let project = Path.Combine(dir, "Tests.fsproj")
            let inDir name = Path.Combine(dir, name)

            // The two properties are Paket.Restore.targets'.
            File.WriteAllText(
                project,
                $"""<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>{one}<PaketLockFilePath>{inDir "paket.lock"}</PaketLockFilePath><PaketRestoreCacheFile>{inDir "cache"}</PaketRestoreCacheFile><PaketIntermediateOutputPath>obj</PaketIntermediateOutputPath></PropertyGroup></Project>"""
            )

            Directory.CreateDirectory(inDir "obj") |> ignore
            File.WriteAllText(inDir "obj/project.assets.json", assets)
            File.WriteAllText(inDir "paket.lock", locked)

            references
            |> Option.iter (fun (now: string, restored: string) ->
                File.WriteAllText(inDir "paket.references", now)
                File.WriteAllText(inDir "obj/Tests.fsproj.paket.references.cached", restored))

            cache |> Option.iter (fun text -> File.WriteAllText(inDir "cache", text))

            projectHash
            |> Option.iter (fun hash -> File.WriteAllText(inDir "obj/Tests.fsproj.paket.lock.hash", hash + "\n"))

            Solution.facts dir [] project
            |> Result.bind (fun facts -> Restored.read dir [] facts)
            |> Result.defaultWith failwith
            |> _.State)

    let stateOf = stateWithProjectHash None
    let stateWith = stateOf (Some("NUnit", "NUnit"))

    let hashOf (text: string) =
        Text.Encoding.UTF8.GetBytes text |> SHA256.HashData |> Convert.ToHexString

    // With the hash of the lock file last restored, as Paket keeps it.
    let state (locked: string) (kept: string option) =
        kept
        |> Option.map (fun text ->
            $$"""{ "packagesDownloadedHash": "x", "projectsRestoredHash": "{{(hashOf text).ToLowerInvariant()}}" }""")
        |> stateWith locked

    Assert.Equal(Restored.Current, state "NUGET\n" (Some "NUGET\n"))
    // Paket's first versions with this file kept a copy.
    Assert.Equal(Restored.Current, stateWith "NUGET\n" (Some "NUGET\n"))
    Assert.Equal(Restored.Outdated "paket.lock changed", stateWith "NUGET\n  NUnit\n" (Some "NUGET\n"))
    Assert.Equal(Restored.Outdated "paket.lock changed", state "NUGET\n  NUnit\n" (Some "NUGET\n"))
    Assert.Equal(Restored.Missing, state "NUGET\n" None)

    Assert.Equal(
        Restored.Outdated "paket.references changed",
        stateOf (Some("NUnit\nExpecto", "NUnit")) "NUGET\n" (Some "NUGET\n")
    )

    // The repository's restore is the lock file's, but this project's is from before.
    let projectState hash =
        stateWithProjectHash (Some hash) (Some("NUnit", "NUnit")) "NUGET\n" (Some "NUGET\n")

    Assert.Equal(Restored.Current, projectState (hashOf "NUGET\n"))
    Assert.Equal(Restored.Outdated "paket.lock changed", projectState (hashOf "NUGET\n  NUnit\n"))

    // Without a references file it's NuGet's, though Paket's targets are imported: it has no NUnit any more.
    Assert.Equal(Restored.Outdated "NUnit was removed", stateOf None "NUGET\n" (Some "NUGET\n"))

[<Fact>]
let ``a restore that can't be read is an error, not a missing one`` () =
    withTempDir "instar-restored-" (fun dir ->
        let project = Path.Combine(dir, "Tests.fsproj")

        File.WriteAllText(
            project,
            $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup>{one}</PropertyGroup></Project>"
        )

        Directory.CreateDirectory(Path.Combine(dir, "obj")) |> ignore

        let restoredAs (text: string) =
            File.WriteAllText(Path.Combine(dir, "obj", "project.assets.json"), text)
            Solution.facts dir [] project |> Result.bind (Restored.read dir [])

        match restoredAs "{ \"targets\":" with
        | Ok restored -> failwith $"read {restored}"
        | Error e -> Assert.Contains("Tests.fsproj", e)

        // JSON of another shape has no framework of the project's.
        for text in [ "null"; "[]"; "{ \"project\": [], \"targets\": 1 }" ] do
            Assert.Equal(
                Ok(Restored.Outdated "net10.0 was added"),
                restoredAs text |> Result.map (fun restored -> restored.State)
            ))

[<Fact>]
let ``what a real restore leaves is current until the project changes`` () =
    withFixtures (fun root ->
        // macOS's temporary folder is behind a symbolic link, and there a restore records no project references: the
        // command line resolves links before anything (Paths.physical).
        let root =
            if Directory.Exists("/private" + root) then
                "/private" + root
            else
                root

        let app = Path.Combine(root, "App", "App.fsproj")

        let state () =
            Solution.facts root [] app
            |> Result.bind (Restored.read root [])
            |> Result.defaultWith failwith

        Assert.Equal(Restored.Missing, (state ()).State)
        let restore = Dotnet.run root (TimeSpan.FromMinutes 5.0) [ "restore"; app ]
        Assert.True(Dotnet.succeeded restore, String.concat "\n" restore.Output)
        let restored = state ()
        Assert.Equal(Restored.Current, restored.State)

        Assert.Equal<Map<string, string>>(
            Map [ Path.Combine(root, "Lib", "Lib.fsproj"), "net10.0" ],
            (Assert.Single restored.Frameworks).References
        )

        // Restored on Windows, from where this folder is shared.
        let assets = Path.Combine(root, "App", "obj", "project.assets.json")
        let recorded = File.ReadAllText assets
        let library = Path.Combine(root, "Lib", "Lib.fsproj").Replace("\\", "\\\\")
        Assert.Contains(library, recorded)
        File.WriteAllText(assets, recorded.Replace(library, "Q:\\\\work\\\\Lib\\\\Lib.fsproj"))

        match (state ()).State with
        | Restored.Outdated _ -> ()
        | other -> Assert.Fail $"{other}"

        File.WriteAllText(assets, recorded)

        // Restored through a symbolic link, NuGet records that path.
        if not (OperatingSystem.IsWindows()) then
            withTempDir "instar-link-" (fun other ->
                let link = Path.Combine(other, "link")
                Directory.CreateSymbolicLink(link, root) |> ignore
                let assets = Path.Combine(root, "App", "obj", "project.assets.json")
                let recorded = File.ReadAllText assets
                File.WriteAllText(assets, recorded.Replace(root + "/", link + "/"))
                Assert.NotEqual<string>(recorded, File.ReadAllText assets)
                Assert.Equal(Restored.Current, (state ()).State)
                File.WriteAllText(assets, recorded))

        // One that isn't used as an assembly has no part in the restore.
        let original = File.ReadAllText app
        let reference = "<ProjectReference Include=\"../Lib/Lib.fsproj\" />"
        Assert.Contains(reference, original)
        File.WriteAllText(app, original.Replace(reference, ""))
        Assert.Equal(Restored.Outdated "the reference to Lib.fsproj was removed", (state ()).State)
        let other = Path.Combine(root, "Other.fsproj")
        File.Copy(Path.Combine(root, "Lib", "Lib.fsproj"), other)

        File.WriteAllText(
            app,
            original.Replace(reference, reference + "<ProjectReference Include=\"../Other.fsproj\" />")
        )

        Assert.Equal(Restored.Outdated "a reference to Other.fsproj was added", (state ()).State)

        File.WriteAllText(
            app,
            original.Replace(
                reference,
                reference
                + "<ProjectReference Include=\"../Other.fsproj\" ReferenceOutputAssembly=\"false\" />"
            )
        )

        Assert.Equal(Restored.Current, (state ()).State)
        File.WriteAllText(app, original)

        File.WriteAllText(
            app,
            (File.ReadAllText app).Replace("</Project>", $"<ItemGroup>{nunit}</ItemGroup></Project>")
        )

        Assert.Equal(Restored.Outdated "NUnit was added", (state ()).State))
