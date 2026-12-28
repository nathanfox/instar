module Instar.Build.Tests.DotnetTests

open System
open System.Diagnostics
open System.IO
open Xunit
open Instar.Build
open Instar.Build.Tests.Fixtures

[<Fact>]
let ``a child that keeps the output open doesn't hold the run past dotnet's exit`` () =
    withTempDir "instar-dotnet-" (fun dir ->
        // The script starts the fake claude in linger mode (it waits 60 s), which inherits dotnet's redirected output,
        // and exits at once. Through the dotnet that runs the script, and with its input alone redirected, so that on
        // Windows too .NET hands it the script's output and error.
        File.WriteAllText(
            Path.Combine(dir, "leave.fsx"),
            String.concat
                "\n"
                [
                    "open System.Diagnostics"
                    "let info = ProcessStartInfo(System.Environment.ProcessPath, [ fsi.CommandLineArgs[1]; \"--fake-claude-linger\"; \"60\" ], UseShellExecute = false, RedirectStandardInput = true)"
                    "let p = Process.Start info"
                    "printfn \"started %d\" p.Id"
                    ""
                ]
        )

        let fake =
            Path.Combine(AppContext.BaseDirectory.Replace("Instar.Build.Tests", "Instar.FakeClaude"), "claude.dll")

        Assert.True(File.Exists fake, $"no fake claude at {fake}")
        let watch = Stopwatch.StartNew()
        let run = Dotnet.run dir (TimeSpan.FromMinutes 2.0) [ "fsi"; "leave.fsx"; fake ]
        watch.Stop()

        let pid =
            run.Output
            |> List.tryPick (fun l ->
                if l.StartsWith "started " then
                    Some(int (l.Substring 8))
                else
                    None)

        try
            Assert.True(Dotnet.succeeded run, String.concat "\n" run.Output)
            Assert.True(pid.IsSome, String.concat "\n" run.Output)
            // The output is kept, and the run says it may not be all.
            Assert.False(run.OutputEnded)
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds 45.0, $"took {watch.Elapsed}")
        finally
            pid
            |> Option.iter (fun p ->
                try
                    Process.GetProcessById(p).Kill()
                with _ ->
                    ()))

[<Fact>]
let ``the SDK's version is the one dotnet resolves in the folder`` () =
    withTempDir "instar-sdk-" (fun dir ->
        match Dotnet.sdkVersion dir with
        | Ok version -> Assert.Matches(@"^\d+\.\d+\.\d+", version)
        | Error e -> failwith e

        // One that isn't installed: an error, not the version of another.
        File.WriteAllText(
            Path.Combine(dir, "global.json"),
            "{ \"sdk\": { \"version\": \"99.0.100\", \"rollForward\": \"disable\" } }"
        )

        match Dotnet.sdkVersion dir with
        | Ok version -> failwith $"found {version}"
        | Error e -> Assert.Contains("99.0.100", e))

[<Fact>]
let ``a command is killed when its run is stopped, and no other starts`` () =
    withTempDir "instar-dotnet-" (fun dir ->
        File.WriteAllText(Path.Combine(dir, "wait.fsx"), "System.Threading.Thread.Sleep 60000\n")
        use stop = new Threading.CancellationTokenSource(TimeSpan.FromSeconds 3.0)
        let watch = Stopwatch.StartNew()

        Dotnet.stoppable stop.Token (fun () ->
            let run = Dotnet.run dir (TimeSpan.FromMinutes 2.0) [ "fsi"; "wait.fsx" ]
            Assert.False(Dotnet.succeeded run)
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds 30.0, $"took {watch.Elapsed}")

            Assert.ThrowsAny<OperationCanceledException>(fun () ->
                Dotnet.run dir (TimeSpan.FromMinutes 2.0) [ "--version" ] |> ignore)
            |> ignore)

        // Only within `stoppable`.
        Assert.True(Dotnet.succeeded (Dotnet.run dir (TimeSpan.FromMinutes 2.0) [ "--version" ])))
