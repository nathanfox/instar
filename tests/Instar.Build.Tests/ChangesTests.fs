/// Changed code (M2 decision D5), on scratch git repositories: one test per row of D5 that git decides.
module Instar.Build.Tests.ChangesTests

open System
open System.Diagnostics
open System.IO
open Xunit
open Instar.Build
open Instar.Build.Tests.Fixtures

/// Runs `f` on a new repository with one commit on `main`, holding `lib.fs` (lines a1..a10), with a `git` command
/// for it; the repository is deleted afterwards.
let private withRepository (f: string -> (string -> string) -> 'a) =
    withTempDir "instar-changes-" (fun dir ->
        let git (args: string) =
            let info =
                ProcessStartInfo(
                    "git",
                    args,
                    WorkingDirectory = dir,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                )
            // A fixed identity: the machine's git config may have none.
            info.Environment["GIT_AUTHOR_NAME"] <- "test"
            info.Environment["GIT_AUTHOR_EMAIL"] <- "test@example.com"
            info.Environment["GIT_COMMITTER_NAME"] <- "test"
            info.Environment["GIT_COMMITTER_EMAIL"] <- "test@example.com"
            use p = Process.Start info
            let out = p.StandardOutput.ReadToEnd()
            let err = p.StandardError.ReadToEnd()
            p.WaitForExit()
            Assert.True((p.ExitCode = 0), $"git {args}: {err}")
            out.Trim()

        git "init --quiet --initial-branch=main" |> ignore
        git "config commit.gpgsign false" |> ignore
        File.WriteAllLines(Path.Combine(dir, "lib.fs"), [ for i in 1..10 -> $"a{i}" ])
        git "add ." |> ignore
        git "commit --quiet -m base" |> ignore
        f dir git)

let private path (dir: string) (file: string) =
    Path.GetFullPath(Path.Combine(dir, file))

let private lines (changed: Changes.Changed) (file: string) =
    match changed.Files |> Map.tryFind file with
    | Some(Changes.Lines l) -> Set.toList l
    | Some Changes.WholeFile -> [ -1 ]
    | None -> []

let private ok =
    function
    | Ok c -> c
    | Error e -> failwithf "%A" e

[<Fact>]
let ``unstaged, staged and committed edits on a branch count, against the merge base with main`` () =
    withRepository (fun dir git ->

        let edited (changes: Map<int, string>) =
            File.WriteAllLines(
                path dir "lib.fs",
                [ for i in 1..10 -> changes |> Map.tryFind i |> Option.defaultValue $"a{i}" ]
            )

        git "checkout --quiet -b feature" |> ignore
        // Committed on the branch: line 2.
        edited (Map [ 2, "b2" ])
        git "commit --quiet -am two" |> ignore
        // main moves on after the branch started: its changes aren't the branch's.
        git "checkout --quiet main" |> ignore
        File.WriteAllText(path dir "other.fs", "let y = 2\n")
        git "add other.fs" |> ignore
        git "commit --quiet -m other" |> ignore
        git "checkout --quiet feature" |> ignore
        // Staged: line 5; unstaged: line 8.
        edited (Map [ 2, "b2"; 5, "b5" ])
        git "add lib.fs" |> ignore
        edited (Map [ 2, "b2"; 5, "b5"; 8, "b8" ])

        let changed = Changes.find dir None |> ok
        Assert.Equal("main", changed.BaseRef)
        Assert.Equal<int list>([ 2; 5; 8 ], lines changed (path dir "lib.fs"))
        Assert.False(changed.Files.ContainsKey(path dir "other.fs")))

[<Fact>]
let ``an untracked file changed as a whole, and ignored files don't count`` () =
    withRepository (fun dir _ ->
        File.WriteAllText(path dir ".gitignore", "bin/\n")
        Directory.CreateDirectory(path dir "bin") |> ignore
        File.WriteAllText(path dir "bin/out.fs", "x")
        File.WriteAllText(path dir "new.fs", "let x = 1\n")

        let changed = Changes.find dir None |> ok
        Assert.Equal<int list>([ -1 ], lines changed (path dir "new.fs"))
        Assert.False(changed.Files.ContainsKey(path dir "bin/out.fs"))
        Assert.True(Changes.overlaps false changed (path dir "new.fs") 40 50))

[<Fact>]
let ``a deletion marks the lines on both sides of where it was`` () =
    withRepository (fun dir _ ->

        File.WriteAllLines(
            path dir "lib.fs",
            [
                for i in 1..10 do
                    if i <> 4 then
                        $"a{i}"
            ]
        )

        let changed = Changes.find dir None |> ok
        Assert.Equal<int list>([ 3; 4 ], lines changed (path dir "lib.fs"))
        Assert.True(Changes.overlaps false changed (path dir "lib.fs") 1 3)
        Assert.False(Changes.overlaps false changed (path dir "lib.fs") 5 9))

[<Fact>]
let ``the base ref: --since, else origin/HEAD, main, master in turn; none is a problem`` () =
    withRepository (fun dir git ->
        git "branch -m main trunk" |> ignore

        Assert.Equal(
            Error(Changes.NoBaseRef [ "origin/HEAD"; "main"; "master"; "origin/main"; "origin/master" ]),
            Changes.find dir None
        )

        Assert.Equal("trunk", (Changes.find dir (Some "trunk") |> ok).BaseRef)
        Assert.Equal(Error(Changes.NoBaseRef [ "nope" ]), Changes.find dir (Some "nope"))
        git "branch master" |> ignore
        Assert.Equal("master", (Changes.find dir None |> ok).BaseRef)
        git "branch main" |> ignore
        Assert.Equal("main", (Changes.find dir None |> ok).BaseRef))

[<Fact>]
let ``no merge base, as in a shallow clone or unrelated histories, is a problem`` () =
    withRepository (fun dir git ->
        git "checkout --quiet --orphan other" |> ignore
        git "commit --quiet -m unrelated" |> ignore
        Assert.Equal(Error(Changes.NoMergeBase "main"), Changes.find dir None))

[<Fact>]
let ``outside a git repository there's no changed code to find`` () =
    withTempDir "instar-nogit-" (fun dir -> Assert.Equal(Error Changes.NotARepository, Changes.find dir None))

[<Fact>]
let ``a diff's hunks give the new side's lines, for plain and quoted paths`` () =
    let diff =
        String.concat
            "\n"
            [
                "diff --git a/src/A.fs b/src/A.fs"
                "--- a/src/A.fs"
                "+++ b/src/A.fs"
                "@@ -3 +3 @@ let x ="
                "-a"
                "+b"
                "@@ -10,2 +10,3 @@"
                "-c"
                "-d"
                "+e"
                "+f"
                "+g"
                "diff --git a/gone.fs b/gone.fs"
                "--- a/gone.fs"
                "+++ /dev/null"
                "@@ -1,4 +0,0 @@"
                "-1"
                "-2"
                "-3"
                "-4"
                "diff --git a/with \\\"q\\\".fs b/with \\\"q\\\".fs"
                "--- /dev/null"
                "+++ \"b/with \\\"q\\\".fs\""
                "@@ -0,0 +1 @@"
                "+x"
            ]

    let parsed = Changes.parseDiff diff
    Assert.Equal<int list>([ 3; 10; 11; 12 ], parsed["src/A.fs"] |> Set.toList)
    Assert.False(parsed.ContainsKey "gone.fs")
    Assert.Equal<int list>([ 1 ], parsed["with \"q\".fs"] |> Set.toList)

[<Fact>]
let ``from a subfolder, with a space in a path and the user's own diff prefixes, files are still found`` () =
    withRepository (fun dir git ->
        // diff.mnemonicPrefix gives "w/" headers; Instar fixes the prefixes itself.
        git "config diff.mnemonicPrefix true" |> ignore
        Directory.CreateDirectory(path dir "app/My Lib") |> ignore
        File.WriteAllLines(path dir "app/My Lib/Parser.fs", [ "p1"; "p2"; "p3" ])
        git "add ." |> ignore
        git "commit --quiet -m lib" |> ignore
        File.WriteAllLines(path dir "app/My Lib/Parser.fs", [ "p1"; "q2"; "p3" ])
        File.WriteAllText(path dir "app/New.fs", "let x = 1\n")

        let changed = Changes.find (path dir "app") None |> ok
        Assert.Equal<int list>([ 2 ], lines changed (path dir "app/My Lib/Parser.fs"))
        Assert.Equal<int list>([ -1 ], lines changed (path dir "app/New.fs")))

[<Fact>]
let ``from a subfolder, a new file outside it is still found`` () =
    withRepository (fun dir git ->
        // The solution in build/, its projects reaching ../src (found in M2's closing review).
        Directory.CreateDirectory(path dir "build") |> ignore
        Directory.CreateDirectory(path dir "src") |> ignore
        File.WriteAllText(path dir "build/App.sln", "")
        git "add ." |> ignore
        git "commit --quiet -m build" |> ignore
        File.WriteAllText(path dir "src/Parser.fs", "let x = 1\n")

        let changed = Changes.find (path dir "build") None |> ok
        Assert.Equal<int list>([ -1 ], lines changed (path dir "src/Parser.fs")))

[<Fact>]
let ``an added line that reads like a file header stays inside its hunk`` () =
    let diff =
        String.concat
            "\n"
            [
                "diff --git a/A.fs b/A.fs"
                "--- a/A.fs"
                "+++ b/A.fs"
                "@@ -1 +1,2 @@"
                "-old"
                "+++ x"
                "+new"
                "@@ -9,0 +11 @@"
                "+later"
                "\\ No newline at end of file"
            ]

    let parsed = Changes.parseDiff diff
    Assert.Equal<int list>([ 1; 2; 11 ], parsed["A.fs"] |> Set.toList)
    Assert.Equal(1, parsed.Count)
