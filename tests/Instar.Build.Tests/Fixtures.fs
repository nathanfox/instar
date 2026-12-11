/// The build fixtures, copied for each test.
module Instar.Build.Tests.Fixtures

open System
open System.IO

/// The repository's folder, found from the test assembly's.
let repository =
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
let copyFixtures () =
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
