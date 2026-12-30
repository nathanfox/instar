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

[<Fact>]
let ``only commands that read are taken for ones that read`` () =
    let reads =
        [
            [ "--version" ]
            [ "--list-sdks" ]
            [ "sln"; "/r/S.slnx"; "list" ]
            [ "tool"; "list" ]
            [ "tool"; "list"; "--global" ]
            [
                "msbuild"
                "/r/L.fsproj"
                "-nologo"
                "-noAutoResponse"
                "-p:A=b"
                "-getProperty:OutputType"
            ]
            [ "msbuild"; "/r/L.fsproj"; "-noAutoResponse"; "-getItem:PackageReference" ]
        ]

    let others =
        [
            [ "restore"; "/r/S.slnx" ]
            [ "build" ]
            [ "sln"; "/r/S.slnx"; "add"; "L.fsproj" ]
            [ "tool"; "restore" ]
            [ "tool"; "install"; "paket" ]
            [ "msbuild"; "/r/L.fsproj" ]
            [ "msbuild"; "/r/L.fsproj"; "-p:A=b" ]
            // With a target, it's run first.
            [
                "msbuild"
                "/r/L.fsproj"
                "-noAutoResponse"
                "-t:Build"
                "-getProperty:OutputType"
            ]
            [
                "msbuild"
                "/r/L.fsproj"
                "-noAutoResponse"
                "-restore"
                "-getProperty:OutputType"
            ]
            // A Directory.Build.rsp can give one.
            [ "msbuild"; "/r/L.fsproj"; "-getProperty:OutputType" ]
            []
        ]

    Assert.All(reads, (fun command -> Assert.True(Dotnet.onlyReads command, $"%A{command}")))
    Assert.All(others, (fun command -> Assert.False(Dotnet.onlyReads command, $"%A{command}")))

[<Fact>]
let ``within reading, a command that doesn't only read isn't started`` () =
    withTempDir "instar-dotnet-" (fun dir ->
        let run = Dotnet.run dir (TimeSpan.FromMinutes 2.0)

        Dotnet.reading (fun () ->
            Assert.True(Dotnet.succeeded (run [ "--version" ]))

            // On the threads that work for it too.
            let restoring = async { return run [ "new"; "globaljson" ] }

            let e =
                Assert.Throws<InvalidOperationException>(fun () ->
                    Async.Parallel([ restoring ], 2) |> Async.RunSynchronously |> ignore)

            Assert.Contains("dotnet new globaljson", e.Message))

        Assert.Empty(Directory.GetFiles dir)
        Assert.NotEmpty(Dotnet.installedSdks dir))

[<Fact>]
let ``within reading, a query takes only the properties from a Directory.Build.rsp`` () =
    withTempDir "instar-dotnet-" (fun dir ->
        // As the command line does: on macOS the temporary folder is a link.
        let dir = Instar.Config.Paths.physical dir
        let folder = Path.Combine(dir, "L")
        Directory.CreateDirectory folder |> ignore
        let project = Path.Combine(folder, "L.proj")

        File.WriteAllText(
            project,
            "<Project><Target Name=\"Build\"><WriteLinesToFile File=\"built.txt\" Lines=\"x\" /></Target></Project>"
        )

        File.WriteAllText(
            Path.Combine(dir, "Directory.Build.rsp"),
            "# -p:Zero=0\n-t:Build -v:q \"-p:One=a b\" /p:Two=%MSBuildThisFileDirectory%x\n-Property:Three=3;Four=4\n-p:Five=\"1;2,3\";Six=6 \"/p:Seven=7;Eight=8\" -p:\"Nine=9;Ten=10\"\n\"@more/other.rsp\""
        )

        // Another one's path is from the working folder.
        Directory.CreateDirectory(Path.Combine(dir, "more")) |> ignore

        File.WriteAllText(
            Path.Combine(dir, "more", "other.rsp"),
            "-p:Eleven=%MSBuildThisFileDirectory%y\n-restore -p:Three=other"
        )

        let query () =
            Msbuild.properties
                dir
                [ "One", "mine" ]
                project
                [
                    "Zero"
                    "One"
                    "Two"
                    "Three"
                    "Four"
                    "Five"
                    "Six"
                    "Seven"
                    "Eight"
                    "Nine"
                    "Ten"
                    "Eleven"
                ]
            |> Result.defaultWith failwith

        let ofFile =
            Map
                [
                    "Zero", ""
                    "Two", Path.Combine(dir, "x")
                    "Three", "other"
                    "Four", "4"
                    "Five", "1;2,3"
                    "Six", "6"
                    "Seven", "7"
                    "Eight", "8"
                    "Nine", "9;Ten=10"
                    "Ten", ""
                    "Eleven", Path.Combine(dir, "more", "y")
                ]
        // The query's own come last, as MSBuild has it.
        let expected = ofFile.Add("One", "mine")
        let read = Dotnet.reading query
        Assert.Equal<Map<string, string>>(expected, read |> Map.remove "MSBuildProjectFullPath")
        Assert.Single(Directory.GetFiles folder) |> ignore
        Assert.Contains("-p:One=a b", Msbuild.responseFileProperties dir project |> Result.defaultWith failwith)

        // As MSBuild itself reads it, and what it does then.
        Assert.Equal<Map<string, string>>(read, query ())
        Assert.Equal(2, (Directory.GetFiles folder).Length)

        // One that can't be read.
        if not (OperatingSystem.IsWindows()) then
            let file = Path.Combine(dir, "Directory.Build.rsp")
            File.SetUnixFileMode(file, UnixFileMode.None)

            // Root can read it all the same.
            if Environment.UserName <> "root" then
                match Msbuild.responseFileProperties dir project with
                | Error e -> Assert.Contains("MSB1023", e)
                | Ok _ -> Assert.Fail "it's read"

            File.SetUnixFileMode(file, UnixFileMode.UserRead ||| UnixFileMode.UserWrite)

        // What stops MSBuild for any command does here too.
        for more, code in [ "@none.rsp", "MSB1022"; "@more/other.rsp @more/other.rsp", "MSB1013" ] do
            File.WriteAllText(Path.Combine(dir, "Directory.Build.rsp"), more)

            for asked in
                [
                    (fun () -> Msbuild.properties dir [] project [ "One" ])
                    (fun () -> Dotnet.reading (fun () -> Msbuild.properties dir [] project [ "One" ]))
                ] do
                match asked () with
                | Error e -> Assert.Contains(code, e)
                | Ok _ -> Assert.Fail $"{more} is accepted")

[<Fact>]
let ``the tools of a folder's manifests are listed, restored or not`` () =
    withTempDir "instar-dotnet-" (fun dir ->
        let manifest = Path.Combine(dir, "dotnet-tools.json")

        File.WriteAllText(
            manifest,
            "{ \"version\": 1, \"isRoot\": true, \"tools\": { \"paket\": { \"version\": \"9.0.2\", \"commands\": [ \"paket\" ] }, \"dotnet-stryker\": { \"version\": \"5.2.0-beta1\", \"commands\": [ \"dotnet-stryker\" ] } } }"
        )

        Dotnet.reading (fun () ->
            match Dotnet.tools dir false with
            | Error e -> failwith e
            | Ok tools ->
                Assert.Equal<(string * string) list>(
                    [ "dotnet-stryker", "5.2.0-beta1"; "paket", "9.0.2" ],
                    List.sort tools
                )

            // Whatever this machine has.
            Assert.True(Result.isOk (Dotnet.tools dir true)))

        File.WriteAllText(manifest, "{ \"version\": 1, \"isRoot\": true, \"tools\": {} }")
        Assert.Equal(Ok [], Dotnet.tools dir false)
        File.WriteAllText(manifest, "{")
        Assert.True(Result.isError (Dotnet.tools dir false)))
