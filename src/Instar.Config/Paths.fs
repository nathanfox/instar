/// Paths as the file system has them.
module Instar.Config.Paths

open System
open System.IO

/// A folder's path with every symbolic link in it resolved, as the shell's current folder is. MSBuild and NuGet
/// record project paths as they're given, and one repository reached by two spellings (`/var/...` and
/// `/private/var/...` on macOS) can lose project references between restore and build. `..` is applied before links
/// are resolved, unlike `cd -P`; working folders don't contain it. If a folder can't be read, its path is used as it
/// is.
let rec physical (folder: string) =
    try
        resolveLinks folder
    with
    | :? IOException
    | :? UnauthorizedAccessException -> Path.GetFullPath folder

and private resolveLinks (folder: string) =
    let full = Path.GetFullPath folder
    let root = Path.GetPathRoot full

    full
        .Substring(root.Length)
        .Split([| Path.DirectorySeparatorChar; Path.AltDirectorySeparatorChar |], StringSplitOptions.RemoveEmptyEntries)
    |> Array.fold
        (fun (current: string) part ->
            let next = Path.Combine(current, part)

            match DirectoryInfo(next).ResolveLinkTarget true with
            | null -> next
            // The target's own folders may be links too.
            | target -> physical target.FullName)
        root
