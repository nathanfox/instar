/// The consent store and the decision (M4 decision D2): where consent is kept, how it's keyed, and when code may be
/// sent.
module Instar.Ai.Tests.ConsentTests

open System
open System.IO
open Xunit
open Instar.Ai
open Instar.Ai.Tests.Fake

let private variables (pairs: (string * string) list) =
    let map = Map.ofList pairs
    fun name -> Map.tryFind name map

[<Fact>]
let ``the configuration folder is the platform's, from its variables`` () =
    // A path this machine takes as rooted: `C:\...` isn't one on Unix.
    let appData =
        Path.GetFullPath(Path.Combine(Path.GetTempPath(), "AppData", "Roaming"))

    let home = [ "HOME", "/home/u"; "APPDATA", appData ]

    Assert.Equal(Ok(Path.Combine(appData, "Instar")), Consent.folderFrom true false (variables home))

    Assert.Equal(
        Ok(Path.Combine("/home/u", "Library", "Application Support", "Instar")),
        Consent.folderFrom false true (variables home)
    )

    Assert.Equal(Ok(Path.Combine("/home/u", ".config", "instar")), Consent.folderFrom false false (variables home))

    Assert.Equal(
        Ok(Path.Combine("/xdg", "instar")),
        Consent.folderFrom false false (variables (("XDG_CONFIG_HOME", "/xdg") :: home))
    )

[<Fact>]
let ``without the variables there is no folder, and a relative one doesn't count`` () =
    Assert.True(Result.isError (Consent.folderFrom false false (variables [])))
    Assert.True(Result.isError (Consent.folderFrom false true (variables [ "HOME", "relative/home" ])))
    Assert.True(Result.isError (Consent.folderFrom true false (variables [ "HOME", "/home/u" ])))

    // XDG_CONFIG_HOME must be absolute too: a relative one falls back to HOME.
    Assert.Equal(
        Ok(Path.Combine("/home/u", ".config", "instar")),
        Consent.folderFrom false false (variables [ "XDG_CONFIG_HOME", "rel"; "HOME", "/home/u" ])
    )

[<Fact>]
let ``the repository root is the nearest folder with .git, a folder or a file, else the folder itself`` () =
    withTempDir "instar-consent-" (fun dir ->
        let repo = Path.Combine(dir, "repo")
        let deep = Path.Combine(repo, "src", "deep")
        Directory.CreateDirectory deep |> ignore
        Assert.Equal(deep, Consent.repositoryRoot deep)

        Directory.CreateDirectory(Path.Combine(repo, ".git")) |> ignore
        Assert.Equal(repo, Consent.repositoryRoot deep)
        Assert.Equal(repo, Consent.repositoryRoot repo)

        // A worktree's or submodule's .git is a file, and the nearer one wins.
        let sub = Path.Combine(repo, "src")
        File.WriteAllText(Path.Combine(sub, ".git"), "gitdir: ../.git/modules/src\n")
        Assert.Equal(sub, Consent.repositoryRoot deep))

let private key repository command : Consent.Key =
    {
        Repository = repository
        Command = command
    }

let private given = DateTime(2026, 12, 22, 10, 0, 0, DateTimeKind.Utc)

[<Fact>]
let ``an empty store has no consent, and consent given is kept for exactly its key`` () =
    withTempDir "instar-consent-" (fun dir ->
        let store = Consent.store (Path.Combine(dir, "config", "instar"))
        let mine = key "/work/repo" "/usr/bin/claude"
        Assert.Equal(Ok false, store.Has mine)
        Assert.False(File.Exists store.File)

        Assert.Equal(Ok(), store.Give mine given)
        Assert.Equal(Ok true, store.Has mine)
        // Another command, the same name elsewhere, another repository or another spelling: no consent.
        Assert.Equal(Ok false, store.Has(key "/work/repo" "/opt/claude/claude"))
        Assert.Equal(Ok false, store.Has(key "/work/other" "/usr/bin/claude"))
        Assert.Equal(Ok false, store.Has(key "/work/repo/" "/usr/bin/claude"))
        Assert.Equal(Ok false, store.Has(key "/work/Repo" "/usr/bin/claude"))

        match store.Read() with
        | Ok [ e ] ->
            Assert.Equal("/work/repo", e.Repository)
            Assert.Equal("/usr/bin/claude", e.Command)
            Assert.Equal(given, e.Given)
        | other -> failwithf "%A" other)

[<Fact>]
let ``giving consent again replaces the entry, and withdrawing removes every command's for the repository only`` () =
    withTempDir "instar-consent-" (fun dir ->
        let store = Consent.store dir
        Assert.Equal(Ok(), store.Give (key "/work/repo" "/a/claude") given)
        Assert.Equal(Ok(), store.Give (key "/work/repo" "/a/claude") (given.AddDays 1.0))
        Assert.Equal(Ok(), store.Give (key "/work/repo" "/b/claude") given)
        Assert.Equal(Ok(), store.Give (key "/work/other" "/a/claude") given)
        Assert.Equal(3, store.Read() |> Result.map List.length |> Result.defaultValue 0)

        match store.Withdraw "/work/repo" with
        | Ok removed ->
            Assert.Equal<string list>([ "/a/claude"; "/b/claude" ], removed |> List.map (fun e -> e.Command))
        | Error e -> failwith e

        Assert.Equal(Ok false, store.Has(key "/work/repo" "/a/claude"))
        Assert.Equal(Ok true, store.Has(key "/work/other" "/a/claude"))
        Assert.Equal(Ok [], store.Withdraw "/work/repo" |> Result.map (List.map (fun e -> e.Command))))

[<Fact>]
let ``the file and its folder are private to the user`` () =
    if not (OperatingSystem.IsWindows()) then
        withTempDir "instar-consent-" (fun dir ->
            let folder = Path.Combine(dir, "instar")
            let store = Consent.store folder
            Assert.Equal(Ok(), store.Give (key "/work/repo" "/a/claude") given)
            Assert.Equal(enum<UnixFileMode> 0o600, File.GetUnixFileMode store.File)
            Assert.Equal(enum<UnixFileMode> 0o700, File.GetUnixFileMode folder)
            // No temporary file is left beside it.
            Assert.Equal<string list>(
                [ "consent.json" ],
                Directory.GetFiles folder |> Array.map Path.GetFileName |> List.ofArray
            ))

[<Theory>]
[<InlineData("not json")>]
[<InlineData("[]")>]
[<InlineData("""{"version": 2, "consents": []}""")>]
[<InlineData("""{"version": 1}""")>]
[<InlineData("""{"version": 1, "consents": [{"repository": "/work/repo"}]}""")>]
[<InlineData("""{"version": 1, "consents": [{"repository": "/work/repo", "command": "/a/claude", "given": "soon"}]}""")>]
let ``a file that can't be read gives no consent, says so, and isn't overwritten`` (text: string) =
    withTempDir "instar-consent-" (fun dir ->
        let store = Consent.store dir
        File.WriteAllText(store.File, text)

        match store.Has(key "/work/repo" "/a/claude") with
        | Error e -> Assert.Contains(store.File, e)
        | Ok has -> failwithf "read as %b" has

        Assert.True(Result.isError (store.Give (key "/work/repo" "/a/claude") given))
        Assert.True(Result.isError (store.Withdraw "/work/repo"))
        Assert.Equal(text, File.ReadAllText store.File))

let private asked dryRun flag terminal : Consent.Asked =
    {
        DryRun = dryRun
        Flag = flag
        Terminal = terminal
    }

/// A store reader that fails the test if it's read.
let private unread () : Result<bool, string> = failwith "the store was read"

[<Fact>]
let ``a dry run needs no consent and reads no store`` () =
    for flag in [ false; true ] do
        for terminal in [ false; true ] do
            Assert.Equal(Consent.DryRun, Consent.decide (asked true flag terminal) unread)

[<Fact>]
let ``--consent sends without reading the store, on a terminal or not`` () =
    Assert.Equal(Consent.Send Consent.ByFlag, Consent.decide (asked false true false) unread)
    Assert.Equal(Consent.Send Consent.ByFlag, Consent.decide (asked false true true) unread)

[<Fact>]
let ``without a terminal and without --consent nothing is sent, and the store isn't read`` () =
    match Consent.decide (asked false false false) unread with
    | Consent.Refuse reason -> Assert.Contains("--consent", reason)
    | other -> failwithf "%A" other

[<Fact>]
let ``on a terminal, consent kept sends, none asks, and a store that can't be read refuses`` () =
    Assert.Equal(Consent.Send Consent.Kept, Consent.decide (asked false false true) (fun () -> Ok true))
    Assert.Equal(Consent.Ask, Consent.decide (asked false false true) (fun () -> Ok false))
    Assert.Equal(Consent.Refuse "unreadable", Consent.decide (asked false false true) (fun () -> Error "unreadable"))

[<Theory>]
[<InlineData("y", true)>]
[<InlineData("Y", true)>]
[<InlineData("yes", true)>]
[<InlineData(" YES ", true)>]
[<InlineData("", false)>]
[<InlineData("n", false)>]
[<InlineData("no", false)>]
[<InlineData("yeah", false)>]
[<InlineData("y es", false)>]
let ``only y or yes is yes`` (answer: string, yes: bool) =
    Assert.Equal(yes, Consent.isYes (Some answer))

[<Fact>]
let ``no answer at all is no`` () = Assert.False(Consent.isYes None)

[<Fact>]
let ``the provider's command is found for the consent key without being started`` () =
    let machine: Claude.Machine =
        {
            Run = fun _ _ _ _ _ _ -> failwith "the command was started"
            Find =
                fun command ->
                    if command = "claude" then
                        Ok "/fake/claude"
                    else
                        Error $"`{command}` isn't on PATH"
        }

    let provider = Claude.providerWith machine (Claude.defaults "claude-sonnet-5-5")
    Assert.Equal(Ok "/fake/claude", provider.Locate())

    let missing =
        Claude.providerWith
            machine
            { Claude.defaults "claude-sonnet-5-5" with
                Command = "elsewhere"
            }

    Assert.True(Result.isError (missing.Locate()))
    // A model the CLI could misread isn't looked up either.
    Assert.True(Result.isError ((Claude.providerWith machine (Claude.defaults "--tools")).Locate()))


/// The file system under the temporary folder ignores case (macOS's and Windows' do by default).
let private ignoresCase () =
    let probe = Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar)

    Directory.Exists(probe.ToUpperInvariant())
    && Directory.Exists(probe.ToLowerInvariant())

[<Fact>]
let ``the repository root is in the folders' true case, however the path was typed`` () =
    withTempDir "instar-consent-" (fun dir ->
        let repo = Path.Combine(dir, "MyRepo")
        Directory.CreateDirectory(Path.Combine(repo, ".git")) |> ignore
        Directory.CreateDirectory(Path.Combine(repo, "Src")) |> ignore
        let real = Consent.repositoryRoot repo
        Assert.Equal(Consent.trueCase repo, real)
        Assert.EndsWith("MyRepo", real)

        if ignoresCase () then
            Assert.Equal(real, Consent.repositoryRoot (Path.Combine(dir, "myrepo", "src")))
            Assert.Equal(real, Consent.repositoryRoot (Path.Combine(dir, "MYREPO"))))

[<Fact>]
let ``withdrawing removes the repository's entries in any case on macOS and Windows`` () =
    if OperatingSystem.IsMacOS() || OperatingSystem.IsWindows() then
        withTempDir "instar-consent-" (fun dir ->
            let store = Consent.store dir
            Assert.Equal(Ok(), store.Give (key "/Users/u/src/MyRepo" "/a/claude") given)

            match store.Withdraw "/Users/u/src/myrepo" with
            | Ok [ e ] -> Assert.Equal("/Users/u/src/MyRepo", e.Repository)
            | other -> failwithf "%A" other

            Assert.Equal(Ok [], store.Read()))
