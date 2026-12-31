/// What a project's last restore recorded, and whether it still matches the project, for `instar doctor` (M5 T5). Only
/// reads: it evaluates projects and opens the restore's files, and restores nothing.
module Instar.Build.Restored

open System
open System.IO
open System.Security.Cryptography
open System.Text.Json
open System.Text.RegularExpressions
open Instar.Config
open Instar.Config.Discovery

type State =
    | Current
    /// NuGet doesn't restore it, or it names no framework: a shared project, say, or one with packages.config.
    | NotRestorable
    /// A .NET SDK project that names no framework, for which any restore fails.
    | NoFramework
    | Missing
    /// Restored, but the project changed since: how.
    | Outdated of change: string
    /// The last restore failed, though it left what it found: NuGet's error.
    | Failed of error: string

/// How a program gets its entry point, as its evaluation says.
type EntryPoint =
    {
        /// Whether the test platform generates one while it builds, or xUnit v3 in its place.
        IsGenerated: bool
        /// Whether Microsoft.NET.Test.Sdk generates one too, for VSTest (`GenerateProgramFile`).
        IsVSTestsGenerated: bool
        /// Whether another file is compiled after the project's `Compile` items: one that the platform generates, or those
        /// that xUnit v3 adds.
        IsRegistrationGenerated: bool
        /// The source files in the order they're compiled, each with whether it's among those that come after the usual ones.
        Sources: (string * bool) list
        /// The symbols the project defines, without those the SDK adds while building.
        Symbols: string list
    }

/// A project as restored for one of its frameworks.
type ForFramework =
    {
        Framework: string
        /// Whether it builds a program (`OutputType`).
        IsProgram: bool
        /// Whether it uses MSTest.Sdk with `UseVSTest`, which keeps it off Microsoft.Testing.Platform.
        IsMSTestSdkOnVSTest: bool
        EntryPoint: EntryPoint
        /// The packages it gets, its own and theirs, Paket's too: the version of each by its name in lower case.
        Packages: Map<string, string>
        /// The projects it gets, its own references and theirs, by path, each with the framework of it that this one uses.
        References: Map<string, string>
    }

type Restored =
    {
        State: State
        /// Empty when it isn't restored.
        Frameworks: ForFramework list
        /// The packages the project asks for now, whatever was restored. None with Paket: only a restore tells.
        Asked: string list option
    }

/// A framework's short name from the long one that some of the restore's entries have: `net10.0` for
/// `.NETCoreApp,Version=v10.0`. Any other text is returned as it is.
let internal shortName (framework: string) =
    let m =
        Regex.Match(framework, @"^\.NET(CoreApp|Standard|Framework),Version=v(\d+)\.(\d+)(?:\.(\d+))?$")

    if not m.Success then
        framework
    else
        let major, minor, patch = m.Groups[2].Value, m.Groups[3].Value, m.Groups[4].Value

        match m.Groups[1].Value with
        | "Standard" -> $"netstandard{major}.{minor}"
        | "Framework" -> $"net{major}{minor}{patch}"
        | _ when int major < 5 -> $"netcoreapp{major}.{minor}"
        | _ -> $"net{major}.{minor}"

let private sameName (a: string) (b: string) =
    String.Equals(a, b, StringComparison.OrdinalIgnoreCase)

/// A plain version as NuGet records it: at least three numbers, and no fourth that is 0. None for anything else, such
/// as a range or a floating version.
let private normalized (version: string) =
    let m =
        Regex.Match(version.Trim(), @"^(\d+)(?:\.(\d+))?(?:\.(\d+))?(?:\.(\d+))?(-[0-9A-Za-z.-]+)?(?:\+.*)?$")

    if not m.Success then
        None
    else
        let number (i: int) =
            if m.Groups[i].Success then
                m.Groups[i].Value.TrimStart('0').PadLeft(1, '0')
            else
                "0"

        let fourth = if number 4 = "0" then "" else "." + number 4
        Some $"{number 1}.{number 2}.{number 3}{fourth}{m.Groups[5].Value}"

/// Whether the version a project asks for is the one the restore recorded: NuGet writes each as a range, `[4.0.4, )` for
/// `4.0.4`, `[4.*, )` for `4.*` and `[4.0.4, 4.0.4]` for `[4.0.4]`.
let internal sameVersion (asked: string) (recorded: string) =
    // A floating version is kept as it is.
    let number (version: string) =
        normalized version |> Option.defaultValue (version.Trim())

    let range = Regex.Match(asked.Trim(), @"^([\[(])([^,]*)(,?)([^,]*)([\])])$")
    let part (i: int) = range.Groups[i].Value

    let expected =
        if not range.Success then
            $"[{number asked}, )"
        elif part 3 = "" then
            $"[{number (part 2)}, {number (part 2)}]"
        else
            // An end that's left open has no version to include.
            let first = number (part 2)
            let last = number (part 4)
            let opening = if first = "" then "(" else part 1
            let closing = if last = "" then ")" else part 5
            $"{opening}{first}, {last}{closing}"

    sameName expected recorded

let private property (name: string) (element: JsonElement) =
    // Asking any other kind for a property throws.
    if element.ValueKind <> JsonValueKind.Object then
        None
    else
        match element.TryGetProperty name with
        | true, value -> Some value
        | _ -> None

let private entries (element: JsonElement option) =
    match element with
    | Some e when e.ValueKind = JsonValueKind.Object -> [ for p in e.EnumerateObject() -> p.Name, p.Value ]
    | _ -> []

let private text (name: string) (element: JsonElement) =
    property name element
    |> Option.filter (fun v -> v.ValueKind = JsonValueKind.String)
    |> Option.map _.GetString()

/// The project's entry for a framework in `project.assets.json`, with its name.
let private frameworkEntry (assets: JsonElement) (framework: string) =
    let isIt (name: string) = sameName (shortName name) framework

    // The project's own name for a framework can be only the entry's alias: `net10.0-windows` for `net10.0-windows7.0`.
    property "project" assets
    |> Option.bind (property "frameworks")
    |> entries
    |> List.tryFind (fun (name, value) -> isIt name || text "targetAlias" value |> Option.exists isIt)

/// The entries of `project.assets.json` for a framework: what it resolved to, and what the project asked for.
let private forFramework (assets: JsonElement) (framework: string) =
    let isIt (name: string) = sameName (shortName name) framework

    frameworkEntry assets framework
    |> Option.bind (fun (name, value) ->
        // `net10.0/osx-arm64` is the same for one runtime.
        entries (property "targets" assets)
        |> List.tryFind (fun (target, _) -> isIt target || sameName (shortName target) (shortName name))
        |> Option.map (fun (_, resolved) -> entries (Some resolved), entries (property "dependencies" value)))

/// How a project's packages differ from those its restore recorded, if they do: a package added, removed or asked for in
/// another version.
let private packageChange
    (evaluated: Msbuild.Evaluation)
    (packageFolders: string list)
    (asked: (string * JsonElement) list)
    =
    let metadata = Msbuild.metadata
    let identity (item: Map<string, string>) = item["Identity"]
    let references = evaluated.Items["PackageReference"]

    // The build files of TUnit, say, reference one more package, which NuGet doesn't see: it restores without them. It
    // does see those of an SDK that is a package itself, such as MSTest.Sdk.
    let isPackages (item: Map<string, string>) =
        not (asked |> List.exists (fst >> sameName (identity item)))
        && match metadata "DefiningProjectFullPath" item with
           | Some file ->
               packageFolders
               |> List.exists (fun folder -> file.StartsWith(folder, StringComparison.OrdinalIgnoreCase))
           | None -> false

    let own =
        references
        |> List.filter (isPackages >> not)
        // The SDK's own aren't the project's change. F#'s, for FSharp.Core, isn't marked as one, and its version changes
        // with every SDK. It's still said to be the SDK's when the project gives it another version, with `Update`.
        |> List.filter (fun i ->
            let isFSharpSdks =
                metadata "DefiningProjectName" i
                |> Option.exists (sameName "Microsoft.FSharp.NetSdk")

            let hasSdksVersion =
                (metadata "VersionOverride" i).IsNone
                && metadata "Version" i
                   |> Option.forall (fun v ->
                       v = evaluated.Properties["FSCorePackageVersion"]
                       || v = evaluated.Properties["ValueTupleImplicitPackageVersion"])

            metadata "IsImplicitlyDefined" i |> Option.forall (sameName "true" >> not)
            && not (isFSharpSdks && hasSdksVersion))

    let version (item: Map<string, string>) =
        metadata "VersionOverride" item
        |> Option.orElse (metadata "Version" item)
        |> Option.orElseWith (fun () ->
            // Listed twice, NuGet warns and takes the first.
            evaluated.Items["PackageVersion"]
            |> List.tryFind (fun central -> sameName (identity central) (identity item))
            |> Option.bind (metadata "Version"))

    let changed =
        own
        |> List.map identity
        |> List.distinctBy _.ToLowerInvariant()
        |> List.tryPick (fun name ->
            // Referenced twice, NuGet warns and keeps one, which can be the SDK's.
            let items = references |> List.filter (identity >> sameName name)
            let given = own |> List.filter (identity >> sameName name) |> List.choose version

            match asked |> List.tryFind (fst >> sameName name) with
            | None -> Some $"{name} was added"
            | Some(_, recorded) ->
                match given, text "version" recorded with
                | now :: _, Some before when
                    not (items |> List.choose version |> List.exists (fun v -> sameVersion v before))
                    ->
                    Some $"{name} is now {now}"
                | _ -> None)

    let removed () =
        asked
        |> List.tryFind (fun (name, recorded) ->
            let isSdks =
                property "autoReferenced" recorded
                |> Option.exists (fun v -> v.ValueKind = JsonValueKind.True)

            not isSdks && not (references |> List.exists (identity >> sameName name)))
        |> Option.map (fun (name, _) -> $"{name} was removed")

    changed |> Option.orElseWith removed

/// How the versions that the repository keeps for other packages' packages (`CentralPackageTransitivePinningEnabled`)
/// differ from those the restore recorded.
let private pinChange
    (evaluated: Msbuild.Evaluation)
    (assets: JsonElement)
    (framework: string)
    (resolved: string list)
    =
    if not (sameName (evaluated.Properties["CentralPackageTransitivePinningEnabled"].Trim()) "true") then
        None
    else
        let recorded =
            frameworkEntry assets framework
            |> Option.bind (snd >> property "centralPackageVersions")
            |> entries
            |> List.map (fun (name, version) -> name, version.ToString().Trim())

        let now =
            evaluated.Items["PackageVersion"]
            |> List.map (fun item ->
                item["Identity"], Msbuild.metadata "Version" item |> Option.defaultValue "" |> _.Trim())

        let find (name: string) =
            List.tryFind (fst >> sameName name) >> Option.map snd

        resolved
        |> List.tryPick (fun name ->
            match find name recorded, find name now with
            | before, Some version when before <> Some version -> Some $"{name} is now {version}"
            | Some _, None -> Some $"{name}'s version was removed"
            | _ -> None)

/// How a project's references to projects differ from those its restore recorded for the framework, by full path.
let private referenceChange (evaluated: Msbuild.Evaluation) (assets: JsonElement) (framework: string) =
    let recorded =
        property "project" assets
        |> Option.bind (property "restore")
        |> Option.bind (property "frameworks")
        |> entries
        |> List.tryFind (fun (name, value) ->
            [ Some name; text "targetAlias" value ]
            |> List.choose id
            |> List.exists (fun name -> sameName (shortName name) framework))
        |> Option.bind (snd >> property "projectReferences")
        |> Option.map (fun references -> entries (Some references) |> List.map fst)

    let own =
        evaluated.Items["ProjectReference"]
        // As NuGet does, which leaves out one that's only built first, such as a source generator.
        |> List.filter (fun i ->
            Msbuild.metadata "ReferenceOutputAssembly" i
            |> Option.forall (fun value -> sameName (value.Trim()) "true"))
        |> List.map (fun i -> i["FullPath"])

    // NuGet records a path as the restore was given it, through a symbolic link too.
    let resolved (path: string) =
        // One restored on Windows has no folder here.
        match Path.GetDirectoryName path with
        | null
        | "" -> path
        | folder -> Path.Combine(Paths.physical folder, Path.GetFileName path)

    let without (others: string list) =
        List.tryFind (fun (path: string) ->
            not (
                others |> List.exists (sameName path)
                || others |> List.exists (resolved >> sameName (resolved path))
            ))

    let name (path: string) = Path.GetFileName path

    match recorded with
    | None -> None
    | Some recorded ->
        own
        // Only what NuGet can restore is recorded.
        |> List.filter (fun path ->
            File.Exists path
            && [ ".fsproj"; ".csproj"; ".vbproj" ]
               |> List.exists (sameName (Path.GetExtension path)))
        |> without recorded
        |> Option.map (fun path -> $"a reference to {name path} was added")
        |> Option.orElseWith (fun () ->
            recorded
            |> without own
            |> Option.map (fun path -> $"the reference to {name path} was removed"))

/// The properties that `entryPoint` reads, besides the items of `Msbuild.sourceItems`.
let private entryPointProperties =
    [
        "GenerateTestingPlatformEntryPoint"
        "GenerateSelfRegisteredExtensions"
        "XunitAutoGeneratedEntryPoint"
        "XunitRegisterBuiltInRunnerReporters"
        "XunitRegisterBuiltInResultWriters"
        "GenerateProgramFile"
        "DefineConstants"
        "OtherFlags"
    ]

let private entryPoint
    (evaluated: Msbuild.Evaluation)
    (isFSharp: bool)
    (framework: string)
    (packages: Map<string, string>)
    (importsTestSdk: bool)
    : EntryPoint =
    let isNot (value: string) (name: string) =
        not (sameName (evaluated.Properties[name].Trim()) value)

    let xunit3 =
        packages
        |> Map.tryFindKey (fun name _ -> name.StartsWith("xunit.v3.core", StringComparison.Ordinal))
        |> Option.map (fun name -> packages[name])

    // Without this package the platform generates nothing: the project starts it itself.
    let platform = packages |> Map.tryFind "microsoft.testing.platform.msbuild"

    let isFrom (major: int, minor: int) (version: string option) =
        match version |> Option.map (fun v -> Version.TryParse(v.Split('-')[0])) with
        | Some(true, v) -> v >= Version(major, minor)
        | _ -> false

    // `--define:A` in the compiler's own options too, quoted or not.
    let defined =
        Regex.Matches(evaluated.Properties["OtherFlags"].Replace("\"", ""), @"(?:^|\s)(?:--define:|-d:)(\S+)")
        |> Seq.map (fun m -> m.Groups[1].Value)
        |> List.ofSeq

    {
        // The platform's is on by default. xUnit v3 turns it off for its own.
        IsGenerated =
            (platform.IsSome && "GenerateTestingPlatformEntryPoint" |> isNot "false")
            || (xunit3.IsSome && "XunitAutoGeneratedEntryPoint" |> isNot "false")
        IsVSTestsGenerated =
            importsTestSdk
            // Its build files for .NET Framework (`net472`) don't.
            && framework.Contains '.'
            && not ("GenerateProgramFile" |> isNot "true")
            // It only warns then.
            && not (
                isFSharp
                && evaluated.Items["Compile"]
                   |> List.exists (fun i -> sameName i["Identity"] "Program.fs")
            )
        IsRegistrationGenerated =
            // Seen in 1.4.0 and not in 1.2.1.
            (platform |> isFrom (1, 4) && "GenerateSelfRegisteredExtensions" |> isNot "false")
            || (xunit3.IsSome && "XunitRegisterBuiltInRunnerReporters" |> isNot "false")
            // Its result writers came with version 4.
            || (xunit3 |> isFrom (4, 0) && "XunitRegisterBuiltInResultWriters" |> isNot "false")
        Sources =
            Msbuild.sources evaluated
            |> List.map (fun (item, isLate) -> item["FullPath"], isLate)
        Symbols = Msbuild.entries evaluated.Properties["DefineConstants"] @ defined
    }

/// The first error of a restore that failed: it's kept in `project.assets.json`, which NuGet writes all the same.
let private restoreError (assets: JsonElement) =
    match property "logs" assets with
    | Some logs when logs.ValueKind = JsonValueKind.Array ->
        logs.EnumerateArray()
        |> Seq.tryFind (text "level" >> Option.exists (sameName "Error"))
        |> Option.map (fun log ->
            let part name = text name log |> Option.defaultValue ""

            let firstLine = (part "message").Split('\n')[0]
            $"""{part "code"}: {firstLine.Trim()}""")
    | _ -> None

/// Paket's own checks of whether it must restore: the hash of `paket.lock` against the one kept at its last restore, and
/// the project's references file against the copy kept then. The project keeps a hash too, in the folder of its restore:
/// there can be several, each from its own time. `cached` gives the path of a file that Paket keeps there.
let private paketState (lockFile: string) (cacheFile: string) (references: string) (cached: string -> string) =
    let cachedReferences = cached "paket.references.cached"

    if not (File.Exists lockFile && File.Exists cacheFile) then
        Missing
    elif
        not (File.Exists cachedReferences)
        || File.ReadAllText references <> File.ReadAllText cachedReferences
    then
        Outdated $"{Path.GetFileName references} changed"
    else
        let hash = File.ReadAllBytes lockFile |> SHA256.HashData |> Convert.ToHexString
        let cache = File.ReadAllText cacheFile

        let isRestored =
            // Paket's first versions with this file kept a copy of paket.lock in it.
            cache = File.ReadAllText lockFile
            || (try
                    use cache = JsonDocument.Parse cache
                    text "projectsRestoredHash" cache.RootElement |> Option.exists (sameName hash)
                with :? JsonException ->
                    false)

        // Older versions of Paket's targets don't keep one.
        let projectHash = cached "paket.lock.hash"

        let isProjectRestored =
            not (File.Exists projectHash)
            || sameName hash (File.ReadAllText(projectHash).Trim())

        if isRestored && isProjectRestored then
            Current
        else
            Outdated "paket.lock changed"

/// What the project's restore with these global properties recorded. An error when MSBuild can't evaluate the project, or
/// the restore's files can't be read.
let read
    (workingDirectory: string)
    (globalProperties: (string * string) list)
    (project: ProjectFacts)
    : Result<Restored, string> =
    let missing =
        {
            State = Missing
            Frameworks = []
            Asked = Some []
        }

    let evaluate (framework: string) =
        let globals =
            if project.TargetFramework = "" then
                globalProperties @ [ "TargetFramework", framework ]
            else
                globalProperties

        Msbuild.query
            workingDirectory
            globals
            project.Path
            [
                "ProjectAssetsFile"
                "OutputType"
                "UsingMSTestSdk"
                "UseVSTest"
                "PaketRestoreCacheFile"
                "PaketLockFilePath"
                "PaketIntermediateOutputPath"
                "CentralPackageTransitivePinningEnabled"
                "FSCorePackageVersion"
                "ValueTupleImplicitPackageVersion"
                yield! entryPointProperties
            ]
            ([ "PackageReference"; "PackageVersion"; "ProjectReference" ]
             @ Msbuild.sourceItems)

    let inFolder (path: string) =
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName project.Path, path.Replace('\\', '/')))

    // Paket's targets can be imported for projects that don't use it: one that does has a references file, the first of
    // these.
    let paketReferences (evaluated: Msbuild.Evaluation) =
        if evaluated.Properties["PaketRestoreCacheFile"] = "" then
            None
        else
            [
                Path.GetFileName project.Path + ".paket.references"
                Path.GetFileNameWithoutExtension project.Path + ".paket.references"
                "paket.references"
            ]
            |> List.map inFolder
            |> List.tryFind File.Exists

    let asked (evaluated: Msbuild.Evaluation) =
        match paketReferences evaluated with
        | Some _ -> None
        | None ->
            evaluated.Items["PackageReference"]
            |> List.map (fun item -> item["Identity"])
            |> Some

    let readFramework (framework: string) (evaluated: Msbuild.Evaluation) =
        let file = evaluated.Properties["ProjectAssetsFile"]

        if file = "" then
            NotRestorable, None
        elif not (File.Exists(inFolder file)) then
            Missing, None
        else
            use document = JsonDocument.Parse(File.ReadAllText(inFolder file))

            match forFramework document.RootElement framework with
            | None -> Outdated $"{framework} was added", None
            | Some(resolved, asked) ->
                // One that's out of date may have been corrected since.
                let orFailed (state: State) =
                    match state, restoreError document.RootElement with
                    | Current, Some error -> Failed error
                    | _ -> state

                let packageFolders =
                    entries (property "packageFolders" document.RootElement) |> List.map fst

                let library (key: string) (value: string) =
                    property "libraries" document.RootElement
                    |> Option.bind (property key)
                    |> Option.bind (text value)

                let state =
                    match paketReferences evaluated with
                    // Paket gives NuGet its packages during the restore: the evaluation doesn't have them.
                    | Some references ->
                        paketState
                            (inFolder evaluated.Properties["PaketLockFilePath"])
                            (inFolder evaluated.Properties["PaketRestoreCacheFile"])
                            references
                            (fun name ->
                                Path.Combine(
                                    inFolder evaluated.Properties["PaketIntermediateOutputPath"],
                                    $"{Path.GetFileName project.Path}.{name}"
                                ))
                    | None ->
                        let names =
                            resolved
                            |> List.filter (fun (_, value) -> text "type" value = Some "package")
                            |> List.map (fun (key, _) -> key.Split('/')[0])

                        packageChange evaluated packageFolders asked
                        |> Option.orElseWith (fun () -> pinChange evaluated document.RootElement framework names)
                        |> Option.map Outdated
                        |> Option.defaultValue Current

                let state =
                    match state, referenceChange evaluated document.RootElement framework with
                    | Current, Some change -> Outdated change
                    | _ -> state

                let ofType (kind: string) =
                    resolved |> List.filter (fun (_, value) -> text "type" value = Some kind)

                // Without them, as when NuGet's cache was cleared, neither are their build files there.
                let state =
                    let isGone (key: string) =
                        match library key "path" with
                        | Some path when not packageFolders.IsEmpty ->
                            packageFolders
                            |> List.forall (fun folder -> not (Directory.Exists(Path.Combine(folder, path))))
                        | _ -> false

                    if ofType "package" |> List.exists (fst >> isGone) then
                        Missing
                    else
                        state

                // A project's key, `Lib/1.0.0`, has its package's name, not its file's.
                let pathOf (key: string) =
                    library key "msbuildProject" |> Option.map inFolder

                // `NUnit/4.4.0`
                let nameOf (key: string) = key.Split('/')[0]

                let packages =
                    ofType "package"
                    |> List.map (fun (key, _) -> (nameOf key).ToLowerInvariant(), key.Substring(key.IndexOf '/' + 1))
                    |> Map.ofList

                // One that only comes through another project is there without its build files: NuGet's `_._`.
                let importsTestSdk =
                    ofType "package"
                    |> List.filter (fst >> nameOf >> sameName "Microsoft.NET.Test.Sdk")
                    |> List.collect (snd >> property "build" >> entries)
                    |> List.exists (fst >> Path.GetFileName >> sameName "Microsoft.NET.Test.Sdk.targets")

                orFailed state,
                Some
                    {
                        Framework = framework
                        IsProgram =
                            [ "Exe"; "WinExe" ]
                            |> List.exists (sameName (evaluated.Properties["OutputType"].Trim()))
                        IsMSTestSdkOnVSTest =
                            [ "UsingMSTestSdk"; "UseVSTest" ]
                            |> List.forall (fun name -> sameName (evaluated.Properties[name].Trim()) "true")
                        EntryPoint = entryPoint evaluated project.IsFSharp framework packages importsTestSdk
                        Packages = packages
                        References =
                            ofType "project"
                            |> List.choose (fun (key, value) ->
                                (pathOf key, text "framework" value)
                                ||> Option.map2 (fun path framework -> path, shortName framework))
                            |> Map.ofList
                    }

    // One that can't be evaluated is already in the facts, with why.
    let frameworks =
        if project.TargetFramework = "" then
            project.TargetFrameworks
            |> List.filter (fun f -> project.Unevaluated |> List.exists (fst >> (=) f) |> not)
        else
            [ project.TargetFramework ]

    /// Without a framework: whether NuGet leaves it out, as a shared project, or fails.
    let withoutFramework () =
        Msbuild.properties workingDirectory globalProperties project.Path [ "UsingMicrosoftNETSdk" ]
        |> Result.map (fun p ->
            { missing with
                State =
                    if sameName p["UsingMicrosoftNETSdk"] "true" then
                        NoFramework
                    else
                        NotRestorable
            })

    try
        (Ok [], frameworks)
        ||> List.fold (fun all framework ->
            all
            |> Result.bind (fun all ->
                evaluate framework
                |> Result.map (fun e -> all @ [ readFramework framework e, asked e ])))
        |> Result.bind (fun read ->
            let all = List.map fst read
            let states = all |> List.map fst

            let isOutdated =
                function
                | Outdated _ -> true
                | _ -> false

            let asked =
                (Some [], List.map snd read)
                ||> List.fold (Option.map2 (@))
                |> Option.map List.distinct

            if states |> List.contains Missing then
                Ok { missing with Asked = asked }
            elif project.TargetFramework = "" && project.TargetFrameworks.IsEmpty then
                withoutFramework ()
            elif states.IsEmpty then
                Ok { missing with State = NotRestorable }
            else
                {
                    State =
                        // Before a failure, which the change may have corrected.
                        states
                        |> List.tryFind isOutdated
                        |> Option.orElse (states |> List.tryFind (fun s -> s <> Current))
                        |> Option.defaultValue Current
                    Frameworks = all |> List.choose snd
                    Asked = asked
                }
                |> Ok)
    with
    | :? IOException
    | :? UnauthorizedAccessException
    | :? JsonException as e -> Error $"reading the restore of {project.Path} failed: {e.Message}"
