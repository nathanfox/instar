/// Finding the `claude` command: on PATH, or where `ai.command` says.
module Instar.Ai.Tests.ResolveTests

open System
open System.IO
open Xunit
open Instar.Ai
open Instar.Ai.Tests.Fake

let private touch (file: string) (executable: bool) =
    Directory.CreateDirectory(Path.GetDirectoryName file) |> ignore
    File.WriteAllText(file, "")

    if executable then
        File.SetUnixFileMode(file, enum<UnixFileMode> 0o755)

let private path (folders: string list) =
    String.Join(Path.PathSeparator, folders)

let private unixOnly () =
    Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix file modes")

[<Fact>]
let ``a name is the first executable file of that name on PATH`` () =
    unixOnly ()

    withTempDir "instar-resolve-" (fun dir ->
        let a, b, c = Path.Combine(dir, "a"), Path.Combine(dir, "b"), Path.Combine(dir, "c")
        touch (Path.Combine(a, "claude")) false
        touch (Path.Combine(b, "claude")) true
        touch (Path.Combine(c, "claude")) true

        Assert.Equal(Ok(Path.Combine(b, "claude")), Claude.resolve false (path [ a; b; c ]) "claude")
        Assert.Equal(Ok(Path.Combine(c, "claude")), Claude.resolve false (path [ c; b ]) "claude"))

[<Fact>]
let ``a name on no PATH folder is an error naming the setting`` () =
    unixOnly ()

    withTempDir "instar-resolve-" (fun dir ->
        touch (Path.Combine(dir, "claude")) false

        match Claude.resolve false (path [ dir; Path.Combine(dir, "missing") ]) "claude" with
        | Ok file -> failwith $"found {file}"
        | Error e ->
            Assert.Contains("isn't on PATH", e)
            Assert.Contains("ai.command", e)

        Assert.True(Result.isError (Claude.resolve false "" "claude")))

[<Fact>]
let ``a path is taken as it stands, and must be an executable file`` () =
    unixOnly ()

    withTempDir "instar-resolve-" (fun dir ->
        let good = Path.Combine(dir, "bin", "claude")
        let plain = Path.Combine(dir, "bin", "plain")
        touch good true
        touch plain false

        // PATH plays no part.
        Assert.Equal(Ok good, Claude.resolve false "" good)

        match Claude.resolve false "" plain with
        | Ok file -> failwith $"found {file}"
        | Error e -> Assert.Contains("isn't executable", e)

        match Claude.resolve false "" (Path.Combine(dir, "nowhere", "claude")) with
        | Ok file -> failwith $"found {file}"
        | Error e -> Assert.Contains("doesn't exist", e))

[<Fact>]
let ``on Windows a name is a program on PATH, and a batch file is refused`` () =
    // Windows' rules, on whatever runs the test: only File.Exists is asked.
    withTempDir "instar-resolve-" (fun dir ->
        let npm, native = Path.Combine(dir, "npm"), Path.Combine(dir, "native")
        touch (Path.Combine(npm, "claude.cmd")) false
        touch (Path.Combine(native, "claude.exe")) false

        Assert.Equal(Ok(Path.Combine(native, "claude.exe")), Claude.resolve true (path [ npm; native ]) "claude")

        match Claude.resolve true (path [ npm ]) "claude" with
        | Ok file -> failwith $"found {file}"
        | Error e ->
            Assert.Contains("claude.cmd", e)
            Assert.Contains("batch file", e)
            Assert.Contains("ai.command", e)

        match Claude.resolve true "" (Path.Combine(npm, "claude.cmd")) with
        | Ok file -> failwith $"found {file}"
        | Error e -> Assert.Contains("batch file", e)

        Assert.Equal(
            Ok(Path.Combine(native, "claude.exe")),
            Claude.resolve true "" (Path.Combine(native, "claude.exe"))
        ))
