/// Running a provider's command: arguments as a list (never through a shell), text on stdin, a working folder, a time
/// limit and cancellation.
module Instar.Ai.Command

open System
open System.ComponentModel
open System.Diagnostics
open System.IO
open System.Text
open System.Threading

/// A finished (or killed) command.
type Finished =
    {
        /// -1 when it was killed and hadn't exited by the end of the drain limit.
        ExitCode: int
        StandardOutput: string
        StandardError: string
        /// Killed at the time limit.
        TimedOut: bool
        Duration: TimeSpan
    }

/// Runs a command: the program (a full path), its arguments, the working folder, what goes on stdin, the time limit,
/// and what stops it. Error when the program can't be started; OperationCanceledException once `stop` is cancelled.
type Runner = string -> string list -> string -> string -> TimeSpan -> CancellationToken -> Result<Finished, string>

/// How long to wait for a killed or finished process's output to end: a process it started may hold the pipes open.
let private drainLimit = TimeSpan.FromSeconds 5.0

let private utf8 = UTF8Encoding(false)

/// Runs `work` on a background thread of its own, not the thread pool's, so a starved pool can't hold a call up. No
/// exception escapes it (one would end Instar). The task completes when `work` has ended, however it ended.
let private onThread (name: string) (work: unit -> unit) =
    let ended = Tasks.TaskCompletionSource()

    Thread(
        (fun () ->
            try
                try
                    work ()
                with _ ->
                    ()
            finally
                ended.TrySetResult() |> ignore),
        IsBackground = true,
        Name = name
    )
        .Start()

    ended.Task

/// Reads a stream to its end as UTF-8 on a thread of its own; `read ()` gives what has arrived so far. What was read is
/// kept even when the stream never ends, as when a process the command started still holds the pipe after the
/// command exited with its answer written.
let private collect (name: string) (stream: Stream) =
    let text = StringBuilder()
    let decoder = utf8.GetDecoder()

    let ended =
        onThread name (fun () ->
            let bytes = Array.zeroCreate<byte> 8192
            let chars = Array.zeroCreate<char>(utf8.GetMaxCharCount bytes.Length)
            let mutable n = stream.Read(bytes, 0, bytes.Length)

            while n > 0 do
                let c = decoder.GetChars(bytes, 0, n, chars, 0)
                lock text (fun () -> text.Append(chars, 0, c) |> ignore)
                n <- stream.Read(bytes, 0, bytes.Length)

            let c = decoder.GetChars(bytes, 0, 0, chars, 0, true)
            lock text (fun () -> text.Append(chars, 0, c) |> ignore))

    ended, (fun () -> lock text (fun () -> text.ToString()))

/// The longest time limit a call may have.
let maxTimeLimit = TimeSpan.FromHours 1.0

/// The runner for real processes. The text on stdin is written as UTF-8 bytes, no byte-order mark, then stdin is
/// closed; stdout and stderr are read as UTF-8 meanwhile, each on a thread of its own, so no side waits on another or
/// on the thread pool. On the time limit, on `stop`, or if anything here fails once it has started, the process's
/// whole tree is killed, through the handle that started it.
let run: Runner =
    fun program arguments workingDirectory input timeLimit stop ->
        stop.ThrowIfCancellationRequested()

        if timeLimit <= TimeSpan.Zero || timeLimit > maxTimeLimit then
            invalidArg (nameof timeLimit) $"the time limit must be more than zero and at most {maxTimeLimit}"

        let info = ProcessStartInfo(program, arguments)
        info.WorkingDirectory <- workingDirectory
        info.UseShellExecute <- false
        info.RedirectStandardInput <- true
        info.RedirectStandardOutput <- true
        info.RedirectStandardError <- true

        let watch = Stopwatch.StartNew()
        use proc = new Process(StartInfo = info)

        let started =
            try
                Ok(proc.Start())
            with
            | :? Win32Exception as e -> Error $"{program} can't be started: {e.Message}"
            | :? IOException as e -> Error $"{program} can't be started: {e.Message}"

        match started with
        | Error e -> Error e
        | Ok _ ->
            let kill () =
                try
                    proc.Kill(entireProcessTree = true)
                with _ ->
                    () // it has ended, or part of its tree has

            let mutable finished = false

            try
                use _ = stop.Register kill
                let outputEnded, output = collect "instar-stdout" proc.StandardOutput.BaseStream
                let errorEnded, error = collect "instar-stderr" proc.StandardError.BaseStream

                // The command waits for the end of stdin. One that exits, or closes stdin, before reading all of it
                // breaks the pipe: its exit says what happened, so no error of the write is the result.
                let written =
                    onThread "instar-stdin" (fun () ->
                        let stream = proc.StandardInput.BaseStream
                        stream.Write(utf8.GetBytes(input: string))
                        stream.Flush()
                        proc.StandardInput.Close())

                let timedOut =
                    if proc.WaitForExit timeLimit then
                        false
                    else
                        kill ()
                        proc.WaitForExit drainLimit |> ignore
                        true

                // These tasks never fault (onThread), so waiting can't throw.
                Tasks.Task.WaitAll([| outputEnded; errorEnded; written |], drainLimit) |> ignore
                stop.ThrowIfCancellationRequested()
                finished <- true

                Ok
                    {
                        ExitCode = if proc.HasExited then proc.ExitCode else -1
                        StandardOutput = output ()
                        StandardError = error ()
                        TimedOut = timedOut
                        Duration = watch.Elapsed
                    }
            finally
                // Cancelled, or something here failed: the command mustn't go on running without Instar.
                if not finished then
                    kill ()
