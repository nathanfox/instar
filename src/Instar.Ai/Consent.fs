/// Consent to send code (M4 decision D2): it belongs to the person, per repository and provider command, and no file
/// in the repository gives it. Consent given on a terminal is kept in the user's own configuration folder, never in
/// the repository; without a terminal only `--consent` on the command line gives it, and the store isn't read.
module Instar.Ai.Consent

open System
open System.IO
open System.Text
open System.Text.Json

/// What consent is given for: a repository's root (its physical path) and the provider's command (its full path, as
/// found on PATH or as configured). Another command, or the same name found elsewhere on PATH, asks again.
type Key = { Repository: string; Command: string }

type Entry =
    {
        Repository: string
        Command: string
        /// When it was given (UTC).
        Given: DateTime
    }

module Entry =
    let key (e: Entry) : Key =
        {
            Repository = e.Repository
            Command = e.Command
        }

/// The consent file's name in the user's configuration folder.
[<Literal>]
let FileName = "consent.json"

/// The user's configuration folder for Instar, from the environment: `%APPDATA%\Instar` on Windows,
/// `$HOME/Library/Application Support/Instar` on macOS, `$XDG_CONFIG_HOME/instar` or `$HOME/.config/instar`
/// elsewhere. From the variables, not .NET's special folders, which on macOS ignore HOME: tests point HOME elsewhere.
let folderFrom (isWindows: bool) (isMacOS: bool) (variable: string -> string option) : Result<string, string> =
    let set name =
        variable name |> Option.filter (fun v -> v <> "" && Path.IsPathRooted v)

    if isWindows then
        match set "APPDATA" with
        | Some appData -> Ok(Path.Combine(appData, "Instar"))
        | None -> Error "APPDATA isn't set, so there is no configuration folder to keep consent in"
    else
        match set "HOME" with
        | Some home when isMacOS -> Ok(Path.Combine(home, "Library", "Application Support", "Instar"))
        | home ->
            match set "XDG_CONFIG_HOME", home with
            | Some config, _ -> Ok(Path.Combine(config, "instar"))
            | None, Some home -> Ok(Path.Combine(home, ".config", "instar"))
            | None, None -> Error "HOME isn't set, so there is no configuration folder to keep consent in"

/// This machine's configuration folder for Instar.
let folder () =
    folderFrom
        (OperatingSystem.IsWindows())
        (OperatingSystem.IsMacOS())
        (Environment.GetEnvironmentVariable >> Option.ofObj)

/// A path with each folder's name as the file system has it, not as it was typed: on a file system that ignores
/// case (macOS's, Windows'), `~/src/myrepo` and `~/src/MyRepo` are one folder and must be one key. A part that can't be
/// read is kept as it is.
let trueCase (path: string) =
    let full = Path.GetFullPath path
    let root = Path.GetPathRoot full

    full
        .Substring(root.Length)
        .Split([| Path.DirectorySeparatorChar; Path.AltDirectorySeparatorChar |], StringSplitOptions.RemoveEmptyEntries)
    |> Array.fold
        (fun (current: string) part ->
            let named =
                try
                    let names =
                        Directory.EnumerateFileSystemEntries current
                        |> Seq.map Path.GetFileName
                        |> List.ofSeq

                    // The exact name first: a file system that minds case may hold both.
                    names
                    |> List.tryFind ((=) part)
                    |> Option.orElse (
                        names
                        |> List.tryFind (fun n -> String.Equals(n, part, StringComparison.OrdinalIgnoreCase))
                    )
                with
                | :? IOException
                | :? UnauthorizedAccessException -> None

            Path.Combine(current, named |> Option.defaultValue part))
        root

/// The root of the repository holding `folder`: the nearest folder above it, itself included, with a `.git` folder
/// or file (a worktree or submodule has a file); `folder` itself when there is none. In its true case (`trueCase`);
/// `folder` should be a physical path (links resolved), so one repository reached by two spellings has one key.
let repositoryRoot (folder: string) =
    let start = Path.GetFullPath folder

    let rec up (dir: DirectoryInfo) =
        match dir with
        | null -> start
        | d when
            Directory.Exists(Path.Combine(d.FullName, ".git"))
            || File.Exists(Path.Combine(d.FullName, ".git"))
            ->
            Path.TrimEndingDirectorySeparator d.FullName
        | d -> up d.Parent

    trueCase (up (DirectoryInfo start))

/// The file's format version.
let private formatVersion = 1

let private parse (path: string) (text: string) : Result<Entry list, string> =
    let unreadable (why: string) =
        Error $"{path} can't be read ({why}): delete it to give consent again"

    try
        use document = JsonDocument.Parse text
        let root = document.RootElement

        let text (e: JsonElement) (name: string) =
            match e.TryGetProperty name with
            | true, v when v.ValueKind = JsonValueKind.String && v.GetString() <> "" -> Some(v.GetString())
            | _ -> None

        match root.ValueKind with
        | JsonValueKind.Object ->
            match root.TryGetProperty "version", root.TryGetProperty "consents" with
            | (true, v), (true, list) when
                v.ValueKind = JsonValueKind.Number
                && v.GetRawText() = string formatVersion
                && list.ValueKind = JsonValueKind.Array
                ->
                let entries =
                    [
                        for e in list.EnumerateArray() ->
                            match (if e.ValueKind = JsonValueKind.Object then Some e else None) with
                            | None -> None
                            | Some e ->
                                match text e "repository", text e "command", text e "given" with
                                | Some repository, Some command, Some given ->
                                    match
                                        DateTime.TryParse(
                                            given,
                                            Globalization.CultureInfo.InvariantCulture,
                                            Globalization.DateTimeStyles.AdjustToUniversal
                                            ||| Globalization.DateTimeStyles.AssumeUniversal
                                        )
                                    with
                                    | true, at ->
                                        Some
                                            {
                                                Repository = repository
                                                Command = command
                                                Given = at
                                            }
                                    | _ -> None
                                | _ -> None
                    ]

                if List.forall Option.isSome entries then
                    Ok(List.choose id entries)
                else
                    unreadable "an entry lacks its repository, command or date"
            | _ -> unreadable $"it isn't version {formatVersion} of Instar's consent file"
        | _ -> unreadable "it isn't a JSON object"
    with :? JsonException as e ->
        unreadable e.Message

let private render (entries: Entry list) =
    use stream = new MemoryStream()

    (use w = new Utf8JsonWriter(stream, JsonWriterOptions(Indented = true))
     w.WriteStartObject()
     w.WriteNumber("version", formatVersion)
     w.WriteStartArray "consents"

     for e in entries do
         w.WriteStartObject()
         w.WriteString("repository", e.Repository)
         w.WriteString("command", e.Command)
         w.WriteString("given", e.Given.ToUniversalTime().ToString("o", Globalization.CultureInfo.InvariantCulture))
         w.WriteEndObject()

     w.WriteEndArray()
     w.WriteEndObject())

    Encoding.UTF8.GetString(stream.ToArray()) + "\n"

/// The consent kept in a folder: what each function reads or writes is `<folder>/consent.json`.
type Store =
    {
        /// The file's path, for messages.
        File: string
        /// Every entry; none when there is no file. Error: the file can't be read, which gives no consent.
        Read: unit -> Result<Entry list, string>
        /// Whether consent is kept for the key, exactly as given.
        Has: Key -> Result<bool, string>
        /// Keeps consent for the key (replacing an earlier entry for it).
        Give: Key -> DateTime -> Result<unit, string>
        /// Removes every entry for the repository, whatever its command, in any case on macOS and Windows; the entries
        /// removed.
        Withdraw: string -> Result<Entry list, string>
    }

/// Writes the file whole, private to the user (mode 600 in a folder of mode 700 on Unix), through a new file moved
/// over the old one, so a reader never sees half of it.
let private write (folder: string) (file: string) (entries: Entry list) =
    try
        if OperatingSystem.IsWindows() then
            Directory.CreateDirectory folder |> ignore
        else
            Directory.CreateDirectory(
                folder,
                UnixFileMode.UserRead ||| UnixFileMode.UserWrite ||| UnixFileMode.UserExecute
            )
            |> ignore

        let temporary = Path.Combine(folder, $".{FileName}.{Guid.NewGuid():N}.tmp")

        let options =
            FileStreamOptions(Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None)

        if not (OperatingSystem.IsWindows()) then
            options.UnixCreateMode <- UnixFileMode.UserRead ||| UnixFileMode.UserWrite

        try
            (use stream = new FileStream(temporary, options)
             let bytes = Encoding.UTF8.GetBytes(render entries)
             stream.Write(bytes, 0, bytes.Length))

            File.Move(temporary, file, true)
            Ok()
        finally
            if File.Exists temporary then
                File.Delete temporary
    with
    | :? IOException
    | :? UnauthorizedAccessException as e -> Error $"consent can't be kept in {file}: {e.Message}"

/// The store in `folder`.
let store (folder: string) : Store =
    let file = Path.Combine(folder, FileName)

    let read () =
        try
            if File.Exists file then
                parse file (File.ReadAllText file)
            else
                Ok []
        with
        | :? IOException
        | :? UnauthorizedAccessException as e -> Error $"{file} can't be read: {e.Message}"

    {
        File = file
        Read = read
        Has = fun key -> read () |> Result.map (List.exists (fun e -> Entry.key e = key))
        Give =
            fun key given ->
                read ()
                |> Result.bind (fun entries ->
                    let others = entries |> List.filter (fun e -> Entry.key e <> key)

                    write
                        folder
                        file
                        (others
                         @ [
                             {
                                 Repository = key.Repository
                                 Command = key.Command
                                 Given = given.ToUniversalTime()
                             }
                         ]))
        Withdraw =
            fun repository ->
                read ()
                |> Result.bind (fun entries ->
                    // Every spelling of the repository on a file system that ignores case: none may be left.
                    let comparison =
                        if OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() then
                            StringComparison.OrdinalIgnoreCase
                        else
                            StringComparison.Ordinal

                    match
                        entries
                        |> List.partition (fun e -> String.Equals(e.Repository, repository, comparison))
                    with
                    | [], _ -> Ok []
                    | removed, kept -> write folder file kept |> Result.map (fun () -> removed))
    }

// ---------------------------------------------------------------- the decision

/// How the command was asked to run.
type Asked =
    {
        /// `--dry-run`: nothing is sent, so consent isn't needed.
        DryRun: bool
        /// `--consent` on this command line.
        Flag: bool
        /// Instar runs on a terminal, where the question can be asked and answered.
        Terminal: bool
    }

type Given =
    /// `--consent` on the command line: for this run only, not kept.
    | ByFlag
    /// Kept in the store, given on a terminal before.
    | Kept

type Decision =
    /// Nothing is sent.
    | DryRun
    | Send of Given
    /// Ask on the terminal; yes is kept.
    | Ask
    /// Nothing is sent, for the reason given.
    | Refuse of string

/// Whether code may be sent (D2). Without a terminal only `--consent` gives consent, and the store isn't read: a file
/// on a CI machine can't give it. `kept` reads the store, and is called only on a terminal without `--consent`.
let decide (asked: Asked) (kept: unit -> Result<bool, string>) : Decision =
    if asked.DryRun then
        DryRun
    elif asked.Flag then
        Send ByFlag
    elif not asked.Terminal then
        Refuse
            "there is no terminal to ask on, and no --consent on the command line: without a terminal, only --consent gives consent"
    else
        match kept () with
        | Ok true -> Send Kept
        | Ok false -> Ask
        | Error e -> Refuse e

/// Whether an answer to the question is yes: `y` or `yes`, in any case. Anything else, an empty line or no answer at
/// all is no.
let isYes (answer: string option) =
    match answer |> Option.map (fun a -> a.Trim().ToLowerInvariant()) with
    | Some "y"
    | Some "yes" -> true
    | _ -> false
