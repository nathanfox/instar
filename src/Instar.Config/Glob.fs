/// Path patterns for `mutate` and `tests`: `*` matches within one folder, `**` across folders, `?` one character.
/// Paths are compared with `/` separators; a pattern without wildcards must match the path exactly.
module Instar.Config.Glob

open System
open System.IO
open System.Text
open System.Text.RegularExpressions

let private normalize (path: string) = path.Replace('\\', '/')

/// Puts a pattern into the form it's matched in: relative to `baseDirectory`, with `/` separators, and without `.`
/// or `folder/..` segments. So `./src/A.fsproj`, `src/x/../A.fsproj` and an absolute path all work as written.
let relativeTo (baseDirectory: string) (pattern: string) =
    let p =
        if Path.IsPathRooted pattern then
            Path.GetRelativePath(baseDirectory, pattern)
        else
            pattern

    let segments = ResizeArray<string>()

    for segment in (normalize p).Split('/', StringSplitOptions.RemoveEmptyEntries) do
        match segment with
        | "." -> ()
        | ".." when segments.Count > 0 && segments[segments.Count - 1] <> ".." -> segments.RemoveAt(segments.Count - 1)
        | s -> segments.Add s

    String.Join("/", segments)

let toRegex (ignoreCase: bool) (pattern: string) =
    let p = normalize pattern
    let sb = StringBuilder("^")
    let mutable i = 0

    while i < p.Length do
        match p[i] with
        | '*' when i + 1 < p.Length && p[i + 1] = '*' ->
            // "**/" matches zero or more whole folders; a trailing "**" matches everything below.
            if i + 2 < p.Length && p[i + 2] = '/' then
                sb.Append("(?:.*/)?") |> ignore
                i <- i + 3
            else
                sb.Append(".*") |> ignore
                i <- i + 2
        | '*' ->
            sb.Append("[^/]*") |> ignore
            i <- i + 1
        | '?' ->
            sb.Append("[^/]") |> ignore
            i <- i + 1
        | c ->
            sb.Append(Regex.Escape(string c)) |> ignore
            i <- i + 1

    sb.Append("$") |> ignore

    // CultureInvariant: case folding mustn't depend on the machine's culture (Turkish i, for one).
    Regex(
        sb.ToString(),
        if ignoreCase then
            RegexOptions.IgnoreCase ||| RegexOptions.CultureInvariant
        else
            RegexOptions.None
    )

/// Whether `path` (relative, any separators) matches `pattern`.
let isMatch (ignoreCase: bool) (pattern: string) (path: string) =
    (toRegex ignoreCase pattern).IsMatch(normalize path)
