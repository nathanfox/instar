module Instar.Config.Tests.GlobTests

open Xunit
open Instar.Config

[<Theory>]
[<InlineData("src/A/A.fsproj", "src/A/A.fsproj", true)>]
[<InlineData("src/A/A.fsproj", "src/A/B.fsproj", false)>]
[<InlineData("src/*/*.fsproj", "src/A/A.fsproj", true)>]
[<InlineData("src/*/*.fsproj", "src/A/x/A.fsproj", false)>]
[<InlineData("src/**/*.fsproj", "src/A/x/A.fsproj", true)>]
[<InlineData("src/**/*.fsproj", "src/A.fsproj", true)>]
[<InlineData("**/*.Tests.fsproj", "tests/Core.Tests/Core.Tests.fsproj", true)>]
[<InlineData("**/*.Tests.fsproj", "Core.Tests.fsproj", true)>]
[<InlineData("tests/**", "tests/a/b/c.fsproj", true)>]
[<InlineData("src/?/A.fsproj", "src/B/A.fsproj", true)>]
[<InlineData("src/?/A.fsproj", "src/BB/A.fsproj", false)>]
[<InlineData("src/A.B/*.fsproj", "src/AxB/A.fsproj", false)>]
let ``patterns match as documented`` (pattern: string, path: string, expected: bool) =
    Assert.Equal(expected, Glob.isMatch false pattern path)

[<Fact>]
let ``backslashes count as separators in patterns and paths`` () =
    Assert.True(Glob.isMatch false @"src\*\A.fsproj" "src/B/A.fsproj")
    Assert.True(Glob.isMatch false "src/*/A.fsproj" @"src\B\A.fsproj")

[<Theory>]
[<InlineData("src/A.fsproj", "src/A.fsproj")>]
[<InlineData("./src/A.fsproj", "src/A.fsproj")>]
[<InlineData("src/x/../A.fsproj", "src/A.fsproj")>]
[<InlineData("src//*.fsproj", "src/*.fsproj")>]
[<InlineData(@"src\B\*.fsproj", "src/B/*.fsproj")>]
[<InlineData("../other/B.fsproj", "../other/B.fsproj")>]
[<InlineData("../../x.fsproj", "../../x.fsproj")>]
let ``patterns are normalized relative to their base`` (pattern: string, expected: string) =
    Assert.Equal(expected, Glob.relativeTo "/repo" pattern)

[<Fact>]
let ``an absolute pattern becomes relative to the base`` () =
    let repo = System.IO.Path.GetFullPath "/repo"
    Assert.Equal("src/A/A.fsproj", Glob.relativeTo repo (System.IO.Path.Combine(repo, "src", "A", "A.fsproj")))

[<Fact>]
let ``case is ignored only when asked`` () =
    Assert.False(Glob.isMatch false "SRC/A.fsproj" "src/A.fsproj")
    Assert.True(Glob.isMatch true "SRC/A.fsproj" "src/A.fsproj")

// `exclude`, `mutate`'s source-file entries and `ai.exclude` name a file or a folder alike (M5 T4).
[<Theory>]
[<InlineData("src/Secret", "src/Secret", true)>] // the file it names
[<InlineData("src/Secret", "src/Secret/Keys.fs", true)>] // or everything in the folder it names
[<InlineData("src/Secret", "src/Secret/Deep/Keys.fs", true)>]
[<InlineData("src/Secret/", "src/Secret/Keys.fs", true)>]
[<InlineData("src/Secret", "src/SecretSauce.fs", false)>] // not a name it starts
[<InlineData("src/Secret", "src/SecretSauce/Keys.fs", false)>]
[<InlineData("src/Secret", "other/src/Secret/Keys.fs", false)>]
[<InlineData("src/Library.fs", "src/Library.fs", true)>]
[<InlineData("src/*.fs", "src/A.fs", true)>] // a glob is matched as it stands
[<InlineData("src/*.fs", "src/A/B.fs", false)>]
[<InlineData("src/A?", "src/AB/C.fs", false)>]
[<InlineData(".", "src/A.fs", true)>] // the base folder itself
[<InlineData("", "src/A.fs", true)>]
[<InlineData(".", "../shared/A.fs", false)>] // but nothing outside it
[<InlineData(".", "..", false)>]
[<InlineData("./", "../A.fs", false)>]
let ``a pattern that chooses files names a file or a folder`` (pattern: string, path: string, expected: bool) =
    Assert.Equal(expected, Glob.isFileOrFolderMatch false pattern path)

[<Fact>]
let ``a folder is named with either separator, and its case ignored only when asked`` () =
    Assert.True(Glob.isFileOrFolderMatch false @"src\Secret\" @"src\Secret\Keys.fs")
    Assert.False(Glob.isFileOrFolderMatch false "SRC/Secret" "src/Secret/Keys.fs")
    Assert.True(Glob.isFileOrFolderMatch true "SRC/Secret" "src/Secret/Keys.fs")

[<Fact>]
let ``the base folder chooses nothing rooted elsewhere`` () =
    // What Path.GetRelativePath gives for a file on another drive (Windows) or under another root.
    Assert.False(Glob.isFileOrFolderMatch false "." (System.IO.Path.GetFullPath "/elsewhere/A.fs"))

// The case rule is asked of the folder, not taken from the operating system (M5 T4). CI's file systems are each
// system's default: Linux's tell case apart, macOS's and Windows' don't.
let private inTempFolder (f: string -> unit) =
    let dir =
        System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"instar-case-{System.Guid.NewGuid():N}")

    System.IO.Directory.CreateDirectory dir |> ignore

    try
        f dir
    finally
        System.IO.Directory.Delete(dir, true)

let private systemDefault = not (System.OperatingSystem.IsLinux())

[<Fact>]
let ``a folder's case rule is its file system's`` () =
    inTempFolder (fun dir ->
        System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "Probe.txt"), "")
        // The fallback is the opposite of the answer expected, so it can't be what answers.
        Assert.Equal(systemDefault, Glob.ignoresCase (not systemDefault) dir))

[<Fact>]
let ``two names that differ only in case make a folder case-sensitive`` () =
    inTempFolder (fun dir ->
        System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "a"), "")
        let upper = System.IO.Path.Combine(dir, "A")

        // Where case is ignored, "A" is "a": the folder can't hold both.
        if not (System.IO.File.Exists upper) then
            System.IO.File.WriteAllText(upper, "")
            Assert.False(Glob.ignoresCase true dir))

[<Fact>]
let ``a folder with no cased names is asked of its parent`` () =
    inTempFolder (fun dir ->
        let inner = System.IO.Path.Combine(dir, "1")

        System.IO.Directory.CreateDirectory(System.IO.Path.Combine(inner, "2"))
        |> ignore

        System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "Probe.txt"), "")
        Assert.Equal(systemDefault, Glob.ignoresCase (not systemDefault) inner))

[<Fact>]
let ``a name whose cased letters aren't all ASCII isn't asked`` () =
    // The file system's case folding can differ from .NET's for such letters: the parent is asked instead.
    inTempFolder (fun dir ->
        let inner = System.IO.Path.Combine(dir, "1")
        System.IO.Directory.CreateDirectory inner |> ignore
        System.IO.File.WriteAllText(System.IO.Path.Combine(inner, "\u00b5-\u00e9.txt"), "")
        System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "Probe.txt"), "")
        Assert.Equal(systemDefault, Glob.ignoresCase (not systemDefault) inner))

[<Fact>]
let ``a folder that isn't there is asked of the nearest one that is`` () =
    inTempFolder (fun dir ->
        System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "Probe.txt"), "")
        let missing = System.IO.Path.Combine(dir, "not", "yet")
        Assert.Equal(systemDefault, Glob.ignoresCase (not systemDefault) missing))
