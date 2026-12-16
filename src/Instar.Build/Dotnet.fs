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

/// Runs `dotnet` (the first on PATH, as for the user's own builds and for project loading) with the arguments in
/// `workingDirectory`, and waits for it, at most `timeout`: then the process tree it started is killed. The terminal
/// logger is off so that MSBuild's errors come one per line, and messages are in English, since rollback reads them.
let run (workingDirectory: string) (timeout: TimeSpan) (arguments: string list) =
    let stop = stopping.Value
    stop.ThrowIfCancellationRequested()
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

    // Complete when each stream reaches its end (its event's data is null).
    let outputEnded = Threading.Tasks.TaskCompletionSource()
    let errorEnded = Threading.Tasks.TaskCompletionSource()

    let receive (isStandardOutput: bool) (e: DataReceivedEventArgs) =
        if isNull e.Data then
            (if isStandardOutput then outputEnded else errorEnded).TrySetResult() |> ignore
        else
            lock gate (fun () ->
                output.Add e.Data

                if isStandardOutput then
                    standardOutput.Add e.Data)

    let watch = Stopwatch.StartNew()
    use proc = new Process(StartInfo = info)
    proc.OutputDataReceived.Add(receive true)
    proc.ErrorDataReceived.Add(receive false)
    proc.Start() |> ignore
    proc.BeginOutputReadLine()
    proc.BeginErrorReadLine()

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
    Threading.Tasks.Task.WaitAll([| outputEnded.Task; errorEnded.Task |], drainLimit)
    |> ignore

    {
        Arguments = arguments
        // A killed process that hasn't exited within the drain limit has no exit code yet.
        ExitCode = if proc.HasExited then proc.ExitCode else -1
        Output = lock gate (fun () -> List.ofSeq output)
        StandardOutput = lock gate (fun () -> List.ofSeq standardOutput)
        Duration = watch.Elapsed
        TimedOut = timedOut
    }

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
    | _ -> Error $"finding the .NET SDK failed:\n{String.concat Environment.NewLine asked.Output}"
