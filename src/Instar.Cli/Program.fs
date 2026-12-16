module Instar.Cli.Program

open System
open System.Diagnostics
open System.Runtime.InteropServices
open System.Threading

/// How long after the first Ctrl+C another one is taken for the same: stopping the test processes takes a moment, and
/// Instar ending before that would leave those that hang running.
let private repeated = TimeSpan.FromSeconds 1.0

/// Ctrl+C: the first stops the run, which writes its report; a later one gets the system's own handling, and ends
/// Instar at once. The tests and builds Instar runs get a terminal's Ctrl+C too.
let private onInterrupt (interrupt: CancellationTokenSource) =
    let first = ref 0L

    PosixSignalRegistration.Create(
        PosixSignal.SIGINT,
        fun signal ->
            let now = Stopwatch.GetTimestamp()

            match Interlocked.CompareExchange(first, now, 0L) with
            | 0L ->
                signal.Cancel <- true
                // Not on the signal's thread, which what this stops would hold up.
                interrupt.CancelAsync() |> ignore
            | before -> signal.Cancel <- Stopwatch.GetElapsedTime(before, now) < repeated
    )

[<EntryPoint>]
let main argv =
    use interrupt = new CancellationTokenSource()
    use _ = onInterrupt interrupt
    CommandLine.runInterruptible interrupt.Token Environment.CurrentDirectory stdout stderr argv
