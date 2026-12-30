/// Which code changed (M2 decision D5): the working tree, staged, unstaged and untracked files included, against the
/// merge base of `HEAD` and a base ref. Read through `git`, which must be on PATH.
module Instar.Build.Changes

open System
open System.Diagnostics
open System.IO
open System.Text.RegularExpressions

/// The lines that changed in one file: some (1-based, in the working tree's text), or all of it (a new file).
type FileChange =
    | Lines of Set<int>
    | WholeFile

/// The changed code.
type Changed =
    {
        /// The base ref as resolved (`--since`, `since`, or the first of `origin/HEAD`, `main`, `master`).
        BaseRef: string
        /// The merge base of `HEAD` and the base ref: what the working tree is compared with.
        MergeBase: string
        /// The repository's top folder.
        Root: string
        /// Changed files, by full path, with their changed lines.
        Files: Map<string, FileChange>
    }

/// Why changed code can't be found.
type Problem =
    /// The folder isn't in a git repository (or git isn't installed).
    | NotARepository
    /// None of the refs exists.
    | NoBaseRef of tried: string list
    /// `HEAD` and the base ref have no common ancestor here: a shallow clone, or unrelated histories.
    | NoMergeBase of baseRef: string
    /// A git command failed.
    | GitFailed of command: string * output: string

/// Runs git in `folder`; returns its exit code and standard output (standard error is kept for messages).
let private git (folder: string) (arguments: string list) =
    let info = ProcessStartInfo("git", arguments)
    info.WorkingDirectory <- folder
    info.RedirectStandardOutput <- true
    info.RedirectStandardError <- true
    info.UseShellExecute <- false
    // Paths as written, not octal-escaped, and messages in English.
    info.Environment["LC_ALL"] <- "C"

    try
        use p = Process.Start info
        let output = p.StandardOutput.ReadToEndAsync()
        let error = p.StandardError.ReadToEndAsync()
        p.WaitForExit()
        p.ExitCode, output.Result, error.Result
    with :? ComponentModel.Win32Exception as e ->
        -1, "", e.Message

let private hunk =
    Regex(@"^@@ -\d+(?:,(\d+))? \+(\d+)(?:,(\d+))? @@", RegexOptions.Compiled)

/// The new-side paths and lines of a `git diff --unified=0` output. A pure deletion (`+c,0`) marks the lines on both
/// sides of where it was, `c` and `c + 1`, since the code that held the deleted lines changed. A hunk's own lines are
/// counted off from its header, so an added line reading `++ x` (shown as `+++ x`) isn't taken for a file's header.
let parseDiff (diff: string) : Map<string, Set<int>> =
    let mutable files = Map.empty
    let mutable current: string option = None
    let mutable remaining = 0 // lines of the current hunk still to come

    for line in diff.Split('\n') |> Array.map _.TrimEnd('\r') do
        if remaining > 0 then
            // "\ No newline at end of file" follows a line without being one.
            if not (line.StartsWith("\\", StringComparison.Ordinal)) then
                remaining <- remaining - 1
        elif line.StartsWith("+++ ", StringComparison.Ordinal) then
            // git ends the header with a tab when the path has a space.
            let path = line.Substring(4).TrimEnd('\t')

            current <-
                if path = "/dev/null" then
                    None
                else
                    // `b/<path>`, quoted with C escapes only for unusual characters (quotePath is off).
                    let unquoted =
                        if path.StartsWith "\"" && path.EndsWith "\"" then
                            Regex.Unescape(path.Substring(1, path.Length - 2))
                        else
                            path

                    Some(
                        if unquoted.StartsWith "b/" then
                            unquoted.Substring 2
                        else
                            unquoted
                    )

            current
            |> Option.iter (fun p ->
                if not (files.ContainsKey p) then
                    files <- files.Add(p, Set.empty))
        else
            let m = hunk.Match line

            if m.Success then
                let removed = if m.Groups[1].Success then int m.Groups[1].Value else 1
                let start = int m.Groups[2].Value
                let count = if m.Groups[3].Success then int m.Groups[3].Value else 1
                remaining <- removed + count

                match current with
                | Some path ->
                    let lines =
                        if count = 0 then
                            set [ max 1 start; start + 1 ]
                        else
                            set [ start .. start + count - 1 ]

                    files <- files.Add(path, Set.union files[path] lines)
                | None -> ()

    files

/// What changed code is measured from.
type Base =
    {
        /// The repository's top folder.
        Root: string
        Ref: string
        MergeBase: string
    }

let private trimmed (folder: string) (arguments: string list) =
    let code, output, error = git folder arguments
    code, output.Trim(), error.Trim()

/// The base of the changed code in the repository holding `folder`: `since`'s merge base with HEAD (else that of
/// `origin/HEAD`, `main`, `master`). Writes nothing, not even git's index.
let findBase (folder: string) (since: string option) : Result<Base, Problem> =
    let run = trimmed folder

    // The top folder as a path relative to `folder`, so the root keeps the caller's spelling: --show-toplevel resolves
    // links (macOS's /var is /private/var), and changed files must compare equal to the paths Instar analyzed.
    match run [ "rev-parse"; "--show-cdup" ] with
    | code, _, _ when code <> 0 -> Error NotARepository
    | _, up, _ ->
        let root = Path.GetFullPath(Path.Combine(folder, up))

        let candidates =
            match since with
            | Some r -> [ r ]
            // origin/main and origin/master last: a CI checkout (GitHub Actions' pull requests) has neither origin/HEAD
            // nor a local main.
            | None -> [ "origin/HEAD"; "main"; "master"; "origin/main"; "origin/master" ]

        let exists (r: string) =
            let code, _, _ = run [ "rev-parse"; "--verify"; "--quiet"; r + "^{commit}" ]
            code = 0

        match candidates |> List.tryFind exists with
        | None -> Error(NoBaseRef candidates)
        | Some baseRef ->
            match run [ "merge-base"; "HEAD"; baseRef ] with
            | code, _, _ when code <> 0 -> Error(NoMergeBase baseRef)
            | _, mergeBase, _ ->
                Ok
                    {
                        Root = root
                        Ref = baseRef
                        MergeBase = mergeBase
                    }

/// The changed code in the repository holding `folder`, since its base (`findBase`).
let find (folder: string) (since: string option) : Result<Changed, Problem> =
    let run = trimmed folder

    findBase folder since
    |> Result.bind (fun from ->
        let diffArgs =
            [
                "-c"
                "core.quotePath=false"
                "diff"
                "--unified=0"
                "--no-color"
                "--no-ext-diff"
                "--find-renames"
                // Fixed whatever the user's config says (diff.mnemonicPrefix, diff.noprefix, diff.relative):
                // paths from the top folder, after a/ and b/.
                "--src-prefix=a/"
                "--dst-prefix=b/"
                "--no-relative"
                from.MergeBase
                "--"
            ]

        match run diffArgs with
        | code, _, error when code <> 0 -> Error(GitFailed("git diff", error))
        | _, diff, _ ->
            match
                run
                    [
                        "-c"
                        "core.quotePath=false"
                        "ls-files"
                        "--others"
                        "--exclude-standard"
                        "--full-name"
                        // The whole repository, not only the folder Instar runs in: its projects can reach
                        // sources outside it.
                        "--"
                        ":/"
                    ]
            with
            | code, _, error when code <> 0 -> Error(GitFailed("git ls-files", error))
            | _, untracked, _ ->
                let full (relative: string) =
                    Path.GetFullPath(Path.Combine(from.Root, relative.Replace('/', Path.DirectorySeparatorChar)))

                let changedLines =
                    parseDiff diff |> Map.toSeq |> Seq.map (fun (p, lines) -> full p, Lines lines)

                let newFiles =
                    untracked.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                    |> Seq.map (fun p -> full (p.TrimEnd '\r'), WholeFile)

                Ok
                    {
                        BaseRef = from.Ref
                        MergeBase = from.MergeBase
                        Root = from.Root
                        Files = Seq.append changedLines newFiles |> Map.ofSeq
                    })

/// A lookup of the changed lines: whether lines `first` to `last` of a file changed. Paths are compared ignoring case
/// when the file system does; built once, as each site asks.
let overlaps (ignoreCase: bool) (changed: Changed) : string -> int -> int -> bool =
    let comparer =
        if ignoreCase then
            StringComparer.OrdinalIgnoreCase
        else
            StringComparer.Ordinal

    let files = Collections.Generic.Dictionary<string, FileChange>(comparer)

    for KeyValue(path, change) in changed.Files do
        files[path] <- change

    fun file first last ->
        match files.TryGetValue(Path.GetFullPath file) with
        | true, WholeFile -> true
        | true, Lines lines -> lines |> Set.exists (fun l -> l >= first && l <= last)
        | _ -> false
