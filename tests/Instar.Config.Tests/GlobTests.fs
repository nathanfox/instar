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
