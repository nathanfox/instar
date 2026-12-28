/// Path patterns for `mutate` and `tests`: `*` matches within one folder, `**` across folders, `?` one character.
/// Paths are compared with `/` separators; a pattern without wildcards must match the path exactly, except where a
/// pattern chooses files (`isFileOrFolderMatch`), where it names a file or a folder.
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

    // The segments kept so far, last first: `..` drops the one before it, unless that's a `..` too.
    let kept =
        (normalize p).Split('/', StringSplitOptions.RemoveEmptyEntries)
        |> Array.fold
            (fun kept segment ->
                match segment, kept with
                | ".", _ -> kept
                | "..", last :: earlier when last <> ".." -> earlier
                | s, _ -> s :: kept)
            []

    String.Join("/", List.rev kept)

let toRegex (ignoreCase: bool) (pattern: string) =
    // The regex's pieces, last first (tail-recursive, so a long pattern can't exhaust the stack).
    let rec translate (pieces: string list) (chars: char list) =
        match chars with
        | [] -> pieces
        // "**/" matches zero or more whole folders; a trailing "**" matches everything below.
        | '*' :: '*' :: '/' :: rest -> translate ("(?:.*/)?" :: pieces) rest
        | '*' :: '*' :: rest -> translate (".*" :: pieces) rest
        | '*' :: rest -> translate ("[^/]*" :: pieces) rest
        | '?' :: rest -> translate ("[^/]" :: pieces) rest
        | c :: rest -> translate (Regex.Escape(string c) :: pieces) rest

    let body =
        translate [] (List.ofSeq (normalize pattern)) |> List.rev |> String.concat ""

    // CultureInvariant: case folding mustn't depend on the machine's culture (Turkish i, for one).
    Regex(
        "^" + body + "$",
        if ignoreCase then
            RegexOptions.IgnoreCase ||| RegexOptions.CultureInvariant
        else
            RegexOptions.None
    )

/// Whether `path` (relative, any separators) matches `pattern`.
let isMatch (ignoreCase: bool) (pattern: string) (path: string) =
    (toRegex ignoreCase pattern).IsMatch(normalize path)

/// Whether a pattern that chooses files chooses `path` (relative, any separators): one without wildcards names a file,
/// or a folder and everything under it (`src/Secret`, or `src/Secret/`), and the base folder itself (`.`, or an empty
/// pattern) everything in it, but nothing outside it (`../x.fs`, or a path on another drive). A glob is matched as it
/// stands.
let isFileOrFolderMatch (ignoreCase: bool) (pattern: string) (path: string) =
    match pattern.TrimEnd('/', '\\') with
    | ""
    | "." ->
        let p = normalize path
        not (p = ".." || p.StartsWith "../" || Path.IsPathRooted path)
    | plain when plain.IndexOfAny [| '*'; '?' |] < 0 ->
        isMatch ignoreCase plain path || isMatch ignoreCase (plain + "/**") path
    | _ -> isMatch ignoreCase pattern path

/// Whether the file system `folder` is on ignores case in names, for matching paths there: asked of the folder itself,
/// as an APFS volume or (on Windows) a folder can be case-sensitive whatever the operating system's default. An entry of
/// the folder whose cased letters are all ASCII (a file system's case folding can differ from .NET's elsewhere) is
/// looked for under its name in the other case: found, and not an entry of its own, the case is ignored; not found,
/// while the entry is still there, it isn't. An entry gone meanwhile hands over to the next. A folder with no such
/// entry, one that can't be read, or one that isn't there yet, is asked of its parent, and so on up; `fallback` (the
/// operating system's default) where nothing on the way can say.
let ignoresCase (fallback: bool) (folder: string) =
    let flip (name: string) =
        String(
            name.ToCharArray()
            |> Array.map (fun c ->
                if Char.IsAsciiLetterUpper c then Char.ToLowerInvariant c
                elif Char.IsAsciiLetterLower c then Char.ToUpperInvariant c
                else c)
        )

    let asciiCased (name: string) =
        name |> Seq.exists Char.IsAsciiLetter
        && name
           |> Seq.forall (fun c -> Char.IsAsciiLetter c || not (Char.IsUpper c || Char.IsLower c))

    let exists (path: string) =
        File.Exists path || Directory.Exists path

    /// The answer of the folder's entries, the first that can give one: none when there's no such entry.
    let rec answer (dir: string) (names: string array) (candidates: string list) =
        match candidates with
        | [] -> None
        | name :: rest ->
            let other = flip name

            if Array.contains other names then Some false
            elif exists (Path.Combine(dir, other)) then Some true
            elif exists (Path.Combine(dir, name)) then Some false
            else answer dir names rest

    let rec ask (dir: DirectoryInfo) =
        if isNull dir then
            fallback
        else
            let said =
                try
                    if dir.Exists then
                        let names = dir.EnumerateFileSystemInfos() |> Seq.map _.Name |> Array.ofSeq
                        answer dir.FullName names (names |> Array.filter asciiCased |> List.ofArray)
                    else
                        None
                with
                | :? UnauthorizedAccessException
                | :? IOException -> None

            match said with
            | Some ignores -> ignores
            | None -> ask dir.Parent

    ask (DirectoryInfo(Path.GetFullPath folder))
