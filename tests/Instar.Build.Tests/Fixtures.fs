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

/// Runs `f` with a new temporary folder, named with the prefix, and deletes the folder afterwards. A folder that can't
/// be deleted, as when a process the test started still holds a file in it, is left: cleaning up mustn't fail a test.
let withTempDir (prefix: string) (f: string -> 'a) =
    let dir = Directory.CreateTempSubdirectory(prefix).FullName

    try
        f dir
    finally
        try
            Directory.Delete(dir, true)
        with _ ->
            ()

/// Runs `f` on a copy of the fixtures in a new folder, with the repository's global.json, so the test writes nothing
/// in the repository; the copy is deleted afterwards. The folder's name has characters MSBuild treats specially on its
/// command line and in conditions.
let withFixtures (f: string -> 'a) =
    withTempDir "instar-build-" (fun dir ->
        let root = Path.Combine(dir, "it's (a), b")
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
        f root)
