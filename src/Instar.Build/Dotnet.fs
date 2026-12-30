/// Running `dotnet` commands and capturing their output.
module Instar.Build.Dotnet

open System
open System.Diagnostics

/// A finished command: its exit code, its output, and how long it took.
type Run =
    {
        Arguments: string list
        ExitCode: int
        /// Standard output and error, interleaved as they arrived.
        Output: string list
        /// Standard output alone.
        StandardOutput: string list
        Duration: TimeSpan
        /// Killed after the timeout.
        TimedOut: bool
        /// Both streams reached their end within the drain limit of the exit. False when a process `dotnet` started
        /// still holds them, or their reading fell behind: what was read is kept, but it may not be all.
        OutputEnded: bool
    }

/// Exited with code 0 before the timeout.
let succeeded (run: Run) = run.ExitCode = 0 && not run.TimedOut

/// Variables that Instar's own process gets from locating MSBuild for project loading (Ionide.ProjInfo). A child
/// `dotnet` must resolve its own MSBuild and SDK, as the user's would.
let private inheritedMsbuild =
    [
        "MSBUILD_EXE_PATH"
        "MSBuildExtensionsPath"
        "MSBuildSDKsPath"
        "MSBUILDNOINPROCNODE"
    ]

/// How long to wait for a finished process's output to end.
let private drainLimit = TimeSpan.FromSeconds 5.0

/// Reads a stream's lines on a background thread of its own, not the thread pool's, and gives each to `take`: a
/// starved pool held the process's output events back past the drain limit, so the run kept only part of its output,
/// or none (Windows CI, 2026-12-26). No exception escapes (one would end Instar). The task completes at the stream's
/// end. A process the command started can hold that off until it exits, and the thread waits with it: disposing the
/// reader doesn't end a read in progress, but waits for it (60 s for the test's `sleep 60`), so it isn't done.
let private readLines (name: string) (reader: IO.StreamReader) (take: string -> unit) =
    // True at the stream's end; false if reading failed first, as what was read may then not be all.
    let ended = Threading.Tasks.TaskCompletionSource<bool>()

    Threading
        .Thread(
            (fun () ->
                try
                    try
                        // A loop, not a recursion: a long output mustn't depend on tail calls (none in Debug).
                        let mutable line = reader.ReadLine()

                        while not (isNull line) do
                            take line
                            line <- reader.ReadLine()

                        ended.TrySetResult true |> ignore
                    with _ ->
                        ()
                finally
                    // Process.Dispose leaves a stream read this way open: this thread, its only reader, closes it.
                    try
                        reader.Dispose()
                    with _ ->
                        ()

                    ended.TrySetResult false |> ignore),
            IsBackground = true,
            Name = name
        )
        .Start()

    ended.Task

/// What stops the commands run by the current flow of control (`stoppable`): ambient, as a command can be many calls
/// down, in parallel evaluations too.
let private stopping = Threading.AsyncLocal<Threading.CancellationToken>()

/// Runs `work` with the commands it runs killed, and no further one started, once `stop` is cancelled: those commands
/// fail, and starting another throws OperationCanceledException.
let stoppable (stop: Threading.CancellationToken) (work: unit -> 'a) : 'a =
    let before = stopping.Value
    stopping.Value <- stop

    try
        work ()
    finally
        stopping.Value <- before

/// Whether a command only reads: it changes no file of the user's, and restores, builds and runs nothing.
let internal onlyReads (arguments: string list) =
    let asksOnly =
        List.forall (fun (a: string) ->
            a = "-nologo"
            || a = "-noAutoResponse"
            || [ "-p:"; "-getProperty:"; "-getItem:" ]
               |> List.exists (fun prefix -> a.StartsWith(prefix, StringComparison.Ordinal)))

    match arguments with
    | [ "--version" ]
    | [ "--list-sdks" ]
    | [ "sln"; _; "list" ]
    | [ "tool"; "list" ]
    | [ "tool"; "list"; "--global" ] -> true
    // Without a target, MSBuild answers `-getProperty` and `-getItem` from the evaluation alone. A Directory.Build.rsp can
    // hold one, or `-restore`.
    | "msbuild" :: _ :: options ->
        asksOnly options
        && options |> List.contains "-noAutoResponse"
        && options |> List.exists _.StartsWith("-get", StringComparison.Ordinal)
    | _ -> false

/// Whether only commands that read may run (`reading`): ambient, as `stopping` is.
let private readOnly = Threading.AsyncLocal<bool>()

/// Whether this is within `reading`.
let isReading () = readOnly.Value

/// Runs `work`, in which any command but one that only reads (`onlyReads`) throws InvalidOperationException instead of
/// starting: what makes sure that `instar doctor` builds nothing.
let reading (work: unit -> 'a) : 'a =
    let before = readOnly.Value
    readOnly.Value <- true

    try
        work ()
    finally
        readOnly.Value <- before

/// Runs `dotnet` (the first on PATH, as for the user's own builds and for project loading) with the arguments in
/// `workingDirectory`, and waits for it, at most `timeout`: then the process tree it started is killed. The terminal
/// logger is off so that MSBuild's errors come one per line, and messages are in English, since rollback reads them.
let run (workingDirectory: string) (timeout: TimeSpan) (arguments: string list) =
    let stop = stopping.Value
    stop.ThrowIfCancellationRequested()

    if readOnly.Value && not (onlyReads arguments) then
        let command = String.concat " " ("dotnet" :: arguments)
        invalidOp $"`{command}` isn't a command that only reads"

    let info = ProcessStartInfo("dotnet", arguments)
    info.WorkingDirectory <- workingDirectory
    info.RedirectStandardOutput <- true
    info.RedirectStandardError <- true
    info.UseShellExecute <- false

    for name in inheritedMsbuild do
        info.Environment.Remove name |> ignore

    info.Environment["MSBUILDTERMINALLOGGER"] <- "off"
    info.Environment["DOTNET_CLI_UI_LANGUAGE"] <- "en"
    info.Environment["VSLANG"] <- "1033"
    info.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] <- "1"
    info.Environment["DOTNET_NOLOGO"] <- "1"
    info.Environment["DOTNET_SKIP_FIRST_TIME_EXPERIENCE"] <- "1"

    let output = ResizeArray<string>()
    let standardOutput = ResizeArray<string>()
    let gate = obj ()

    let watch = Stopwatch.StartNew()
    use proc = new Process(StartInfo = info)
    proc.Start() |> ignore

    let outputEnded =
        readLines "instar-dotnet-stdout" proc.StandardOutput (fun line ->
            lock gate (fun () ->
                output.Add line
                standardOutput.Add line))

    let errorEnded =
        readLines "instar-dotnet-stderr" proc.StandardError (fun line -> lock gate (fun () -> output.Add line))

    // Only through the handle that started it.
    let kill () =
        try
            proc.Kill(entireProcessTree = true)
        with _ ->
            () // it has ended, or part of its tree has

    use _ = stop.Register kill

    let timedOut =
        if proc.WaitForExit timeout then
            false
        else
            kill ()
            proc.WaitForExit drainLimit |> ignore
            true

    // Drains the redirected output, for a bounded time: a process `dotnet` started (a build server or worker node)
    // can keep the pipes open after `dotnet` exits, and waiting for them to close would then never end (M1's closing
    // review; the test host bounds it the same way).
    let ended =
        Threading.Tasks.Task.WaitAll([| outputEnded :> Threading.Tasks.Task; errorEnded |], drainLimit)
        && outputEnded.Result
        && errorEnded.Result

    {
        Arguments = arguments
        // A killed process that hasn't exited within the drain limit has no exit code yet.
        ExitCode = if proc.HasExited then proc.ExitCode else -1
        Output = lock gate (fun () -> List.ofSeq output)
        StandardOutput = lock gate (fun () -> List.ofSeq standardOutput)
        Duration = watch.Elapsed
        TimedOut = timedOut
        OutputEnded = ended
    }

/// The error for a command whose output didn't end: what it gave can't be taken for all of it.
let cutShort (run: Run) =
    let command = String.concat " " ("dotnet" :: run.Arguments)

    $"`{command}`'s output didn't end within {drainLimit.TotalSeconds} s of its exit, so what it gave may not be all of it:\n{String.concat Environment.NewLine run.Output}"

/// How long asking for the SDK's version may take.
let private versionTimeout = TimeSpan.FromMinutes 1.0

/// The version of the SDK `dotnet` resolves in `workingDirectory`, its global.json applied: the one builds there use.
let sdkVersion (workingDirectory: string) =
    let asked = run workingDirectory versionTimeout [ "--version" ]

    match
        asked.StandardOutput
        |> List.filter (String.IsNullOrWhiteSpace >> not)
        |> List.tryLast
    with
    | Some version when succeeded asked -> Ok(version.Trim())
    // A version line is the whole answer, ended or not. Without one, output that didn't end may be why: it says so
    // (Windows CI, 2026-12-26).
    | _ when not asked.OutputEnded -> Error(cutShort asked)
    | _ -> Error $"finding the .NET SDK failed:\n{String.concat Environment.NewLine asked.Output}"

/// The versions of the SDKs installed beside the `dotnet` on PATH, in its order.
let installedSdks (workingDirectory: string) =
    (run workingDirectory versionTimeout [ "--list-sdks" ]).StandardOutput
    // Each line is `10.0.400 [/usr/share/dotnet/sdk]`.
    |> List.choose (fun line ->
        match line.Trim().Split(' ') |> List.ofArray with
        | version :: _ when version <> "" && Char.IsDigit version[0] -> Some version
        | _ -> None)

/// The .NET tools that commands in `workingDirectory` can use, each with its version: those of the nearest tool manifests,
/// restored or not, or with `isGlobal` the user's own. An error carries what `dotnet` said, as of a manifest it can't read.
let tools (workingDirectory: string) (isGlobal: bool) : Result<(string * string) list, string> =
    let asked =
        run
            workingDirectory
            versionTimeout
            [
                "tool"
                "list"
                if isGlobal then
                    "--global"
            ]

    if not (succeeded asked) then
        Error(String.concat Environment.NewLine asked.Output)
    elif not asked.OutputEnded then
        Error(cutShort asked)
    else
        // A header and a rule of dashes, then `paket   12.0.1   paket   /r/dotnet-tools.json`.
        asked.StandardOutput
        |> List.skipWhile (fun line -> not (line.StartsWith("---", StringComparison.Ordinal)))
        |> List.choose (fun line ->
            match line.Split(' ', StringSplitOptions.RemoveEmptyEntries) |> List.ofArray with
            | name :: version :: _ -> Some(name, version)
            | _ -> None)
        |> Ok
