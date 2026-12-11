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

    member this.Succeeded = this.ExitCode = 0 && not this.TimedOut

/// Variables that Instar's own process gets from locating MSBuild for project loading (Ionide.ProjInfo). A child
/// `dotnet` must resolve its own MSBuild and SDK, as the user's would.
let private inheritedMsbuild =
    [
        "MSBUILD_EXE_PATH"
        "MSBuildExtensionsPath"
        "MSBuildSDKsPath"
        "MSBUILDNOINPROCNODE"
    ]

/// Runs `dotnet` (the first on PATH, as for the user's own builds and for project loading) with the arguments in
/// `workingDirectory`, and waits for it, at most `timeout`: then the process tree it started is killed. The terminal
/// logger is off so that MSBuild's errors come one per line, and messages are in English, since rollback reads them.
let run (workingDirectory: string) (timeout: TimeSpan) (arguments: string list) =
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

    let receive (isStandardOutput: bool) (e: DataReceivedEventArgs) =
        if not (isNull e.Data) then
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

    let timedOut =
        if proc.WaitForExit timeout then
            false
        else
            // Only through the handle that started it.
            proc.Kill(entireProcessTree = true)
            true

    // Drains the redirected output.
    proc.WaitForExit()

    {
        Arguments = arguments
        ExitCode = proc.ExitCode
        Output = lock gate (fun () -> List.ofSeq output)
        StandardOutput = lock gate (fun () -> List.ofSeq standardOutput)
        Duration = watch.Elapsed
        TimedOut = timedOut
    }
