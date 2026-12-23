/// Exit criterion 4 end to end (M4 decision D2): the built `instar`, run as its own process with the fake `claude`
/// (tests/fake-claude/claude) first on PATH and HOME in a temporary folder, on every command path, with and without a
/// terminal. A terminal is a pseudo-terminal that python3 makes and answers the question on. The fake records each
/// time it's started, so "nothing reached the provider" is checked as "it was never started", `--version` included.
/// POSIX only (the fake is a shell script); skipped without python3.
module Instar.Cli.Tests.ConsentProcessTests

open System
open System.Diagnostics
open System.IO
open System.Text
open Xunit
open Instar.Ai
open Instar.Cli

/// The repository's folder, found from the test assembly's.
let private repository =
    let rec up (dir: DirectoryInfo) =
        if File.Exists(Path.Combine(dir.FullName, "Instar.slnx")) then
            dir.FullName
        elif isNull dir.Parent then
            failwith "repository not found"
        else
            up dir.Parent

    up (DirectoryInfo AppContext.BaseDirectory)

let private fakeScript =
    use stream =
        typeof<RankTests.Seen>.Assembly.GetManifestResourceStream "Instar.Cli.Tests.fake-claude"

    use reader = new StreamReader(stream, Encoding.UTF8)
    reader.ReadToEnd()

/// Drives a command on a pseudo-terminal: answers the question (`[y/N]`) with its first argument, or ends the input
/// with `<eof>`, and prints everything the command wrote. Its exit code is the command's.
let private ptyDriver =
    """import os, pty, select, sys, time
answer = sys.argv[1]
argv = sys.argv[2:]
pid, fd = pty.fork()
if pid == 0:
    os.execv(argv[0], argv)
out = bytearray()
answered = False
deadline = time.time() + 240
while time.time() < deadline:
    ready, _, _ = select.select([fd], [], [], 1.0)
    if fd in ready:
        try:
            data = os.read(fd, 65536)
        except OSError:
            break
        if not data:
            break
        out += data
        if not answered and b"[y/N]" in out:
            answered = True
            os.write(fd, b"\x04" if answer == "<eof>" else answer.encode() + b"\n")
else:
    os.kill(pid, 9)
_, status = os.waitpid(pid, 0)
sys.stdout.buffer.write(bytes(out))
sys.stdout.flush()
sys.exit(os.WEXITSTATUS(status) if os.WIFEXITED(status) else 128 + os.WTERMSIG(status))
"""

let private onPath (name: string) =
    (Environment.GetEnvironmentVariable "PATH"
     |> Option.ofObj
     |> Option.defaultValue "")
        .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
    |> Array.map (fun d -> Path.Combine(d, name))
    |> Array.tryFind File.Exists

let private python = lazy (onPath "python3")

let private dotnet =
    lazy
        (Environment.GetEnvironmentVariable "DOTNET_HOST_PATH"
         |> Option.ofObj
         |> Option.filter File.Exists
         |> Option.orElse (onPath "dotnet")
         |> Option.defaultWith (fun () -> failwith "dotnet not found"))

let private skipUnlessPosix () =
    if OperatingSystem.IsWindows() then
        Assert.Skip "The fake claude is a POSIX script."

    if python.Value.IsNone then
        Assert.Skip "python3 isn't on PATH: it makes the pseudo-terminal."

/// A test's machine: a working folder, HOME, and the fake first on PATH.
type Box =
    {
        /// Where instar runs: the repository consent is keyed by, with links resolved.
        Work: string
        Home: string
        Fake: string
        /// The consent store as instar finds it under this HOME.
        Store: Consent.Store
    }

/// How many times the fake was started, `--version` included, and the calls other than `--version`.
let private started (box: Box) =
    let kind (k: string) =
        let dir = Path.Combine(box.Fake, k)

        if Directory.Exists dir then
            Directory.GetDirectories dir
            |> Array.sortBy (fun d -> int (Path.GetFileName d))
            |> List.ofArray
        else
            []

    kind "versions", kind "calls"

let private nothingStarted (box: Box) =
    let versions, calls = started box
    Assert.Empty versions
    Assert.Empty calls

/// Runs `f` in a new box, deleted after.
let private inBox (f: Box -> 'a) =
    let root = Directory.CreateTempSubdirectory("instar-consent-process-").FullName

    try
        let work = Path.Combine(root, "work")
        let home = Path.Combine(root, "home")
        let fake = Path.Combine(root, "fake")

        for d in [ work; home; fake ] do
            Directory.CreateDirectory d |> ignore

        let command = Path.Combine(fake, "claude")
        File.WriteAllText(command, fakeScript)
        File.SetUnixFileMode(command, enum<UnixFileMode> 0o755)

        let folder =
            Consent.folderFrom false (OperatingSystem.IsMacOS()) (fun name -> if name = "HOME" then Some home else None)
            |> Result.defaultWith failwith

        f
            {
                Work = CommandLine.physicalPath work
                Home = home
                Fake = CommandLine.physicalPath fake
                Store = Consent.store folder
            }
    finally
        try
            Directory.Delete(root, true)
        with _ ->
            ()

/// The fake's full path, as instar finds it on PATH.
let private fakeCommand (box: Box) = Path.Combine(box.Fake, "claude")

/// PATH with the fake first, and no other folder holding a `claude`: a test that sends must reach the fake, never
/// a real CLI.
let private path (box: Box) =
    let others =
        (Environment.GetEnvironmentVariable "PATH"
         |> Option.ofObj
         |> Option.defaultValue "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
        |> Array.filter (fun d -> not (File.Exists(Path.Combine(d, "claude"))))

    String.Join(string Path.PathSeparator, Array.append [| box.Fake |] others)

/// `instar <args>` in the box: on a terminal answering `answer` when it's Some, else with stdin, stdout and stderr
/// redirected (no terminal). Gives the exit code and the output, stdout and stderr together, with `\n` line ends.
let private instar (box: Box) (answer: string option) (args: string list) =
    let cli = Path.Combine(AppContext.BaseDirectory, "Instar.Cli.dll")
    let command = [ dotnet.Value; cli ] @ args

    let info =
        match answer with
        | None -> ProcessStartInfo(List.head command, List.tail command)
        | Some typed ->
            let driver = Path.Combine(box.Home, "pty-driver.py")
            File.WriteAllText(driver, ptyDriver)
            ProcessStartInfo(python.Value.Value, [ driver; typed ] @ command)

    info.WorkingDirectory <- box.Work
    info.RedirectStandardInput <- true
    info.RedirectStandardOutput <- true
    info.RedirectStandardError <- true
    info.UseShellExecute <- false
    let realHome = Environment.GetEnvironmentVariable "HOME"
    info.Environment["PATH"] <- path box
    info.Environment["HOME"] <- box.Home
    info.Environment.Remove "XDG_CONFIG_HOME" |> ignore
    // dotnet's own state and the package cache stay where they are, so builds restore offline as usual.
    info.Environment["DOTNET_CLI_HOME"] <-
        (Environment.GetEnvironmentVariable "DOTNET_CLI_HOME"
         |> Option.ofObj
         |> Option.defaultValue realHome)

    info.Environment["NUGET_PACKAGES"] <-
        (Environment.GetEnvironmentVariable "NUGET_PACKAGES"
         |> Option.ofObj
         |> Option.defaultValue (Path.Combine(realHome, ".nuget", "packages")))

    info.Environment["DOTNET_ROOT"] <- Path.GetDirectoryName dotnet.Value
    info.Environment["DOTNET_NOLOGO"] <- "1"
    use proc = Process.Start info
    proc.StandardInput.Close()
    let out = proc.StandardOutput.ReadToEndAsync()
    let err = proc.StandardError.ReadToEndAsync()

    if not (proc.WaitForExit(TimeSpan.FromMinutes 4.0)) then
        proc.Kill true
        failwith $"instar {String.Join(' ', args)} didn't end"

    proc.ExitCode, (out.Result + err.Result).Replace("\r\n", "\n")

let private give (box: Box) =
    box.Store.Give
        {
            Repository = box.Work
            Command = fakeCommand box
        }
        DateTime.UtcNow
    |> Result.defaultWith failwith

let private kept (box: Box) =
    box.Store.Has
        {
            Repository = box.Work
            Command = fakeCommand box
        }
    |> Result.defaultWith failwith

/// The fake was checked once and asked once per survivor; each saved prompt is one call's stdin, byte for byte, and
/// each call's working folder was empty and is gone.
let private sent (box: Box) (survivors: int) =
    let versions, calls = started box
    Assert.Equal(1, versions.Length)
    Assert.Equal(survivors, calls.Length)

    let prompts =
        Directory.GetDirectories(Path.Combine(box.Work, ".instar", "rank"))
        |> Array.sort
        |> Array.last
        |> fun folder -> Path.Combine(folder, "prompts")

    // Calls run 4 at a time, so they may start in any order: each saved prompt is one call's stdin.
    let saved =
        [
            for i in 1..survivors ->
                File.ReadAllBytes(Path.Combine(prompts, $"{i:D4}.txt"))
                |> Convert.ToBase64String
        ]
        |> List.sort

    let stdins =
        calls
        |> List.map (fun call -> File.ReadAllBytes(Path.Combine(call, "stdin")) |> Convert.ToBase64String)
        |> List.sort

    Assert.Equal<string list>(saved, stdins)

    calls
    |> List.iter (fun call ->
        Assert.Equal("", File.ReadAllText(Path.Combine(call, "listing")))
        Assert.False(Directory.Exists(File.ReadAllText(Path.Combine(call, "cwd")).TrimEnd '\n'))
        Assert.True(File.Exists(Path.Combine(call, "ended"))))

// ---------------------------------------------------------------- instar rank, on a report

let private withReport (f: Box -> string list -> unit) =
    inBox (fun box ->
        File.Copy(RankTests.tinyReport, Path.Combine(box.Work, "report.json"))
        f box [ "rank"; "report.json" ])

[<Fact>]
let ``rank without a terminal: not started, with or without consent kept; started with --consent`` () =
    skipUnlessPosix ()

    withReport (fun box rank ->
        let code, out = instar box None rank
        nothingStarted box
        Assert.Equal(ExitCode.CannotRun, code)
        Assert.Contains("Nothing was sent: there is no terminal to ask on", out)

        give box
        let code, _ = instar box None rank
        nothingStarted box
        Assert.Equal(ExitCode.CannotRun, code)

        let code, out = instar box None (rank @ [ "--consent" ])
        Assert.Equal(ExitCode.Success, code)
        Assert.Contains($"Command:   {fakeCommand box} -p --model", out)
        sent box 2)

[<Fact>]
let ``rank --dry-run: not started, on a terminal or not, and the prompts are written`` () =
    skipUnlessPosix ()

    withReport (fun box rank ->
        give box

        for answer in [ None; Some "y" ] do
            let code, out = instar box answer (rank @ [ "--dry-run" ])
            nothingStarted box
            Assert.Equal(ExitCode.Success, code)
            Assert.Contains("Dry run: nothing was sent.", out)
            Assert.DoesNotContain("[y/N]", out)

        let folders = Directory.GetDirectories(Path.Combine(box.Work, ".instar", "rank"))
        Assert.Equal(2, folders.Length)

        for folder in folders do
            Assert.True(File.Exists(Path.Combine(folder, "prompts", "0002.txt"))))

[<Fact>]
let ``rank on a terminal: no is not started, yes is started and kept, kept is started without asking`` () =
    skipUnlessPosix ()

    withReport (fun box rank ->
        for answer in [ "n"; ""; "<eof>" ] do
            let code, out = instar box (Some answer) rank
            nothingStarted box
            Assert.Equal(ExitCode.CannotRun, code)
            Assert.Contains($"Send this code to {fakeCommand box}, for {box.Work}?", out)
            Assert.False(kept box)

        let code, out = instar box (Some "y") rank
        Assert.Equal(ExitCode.Success, code)
        Assert.Contains("Consent kept in", out)
        Assert.True(kept box)
        sent box 2

        // Every verdict cached (M4 T6): nothing to send, so no question and nothing started, on a terminal or not.
        for answer in [ Some "n"; None ] do
            let code, out = instar box answer rank
            Assert.Equal(ExitCode.Success, code)
            Assert.DoesNotContain("[y/N]", out)
            Assert.Contains("Ranked 2 of 2 (2 from the cache)", out)
            let versions, calls = started box
            Assert.Equal(1, versions.Length)
            Assert.Equal(2, calls.Length)

        // Kept: no question, and two more calls (--no-cache, so there is something to send).
        let code, out = instar box (Some "n") (rank @ [ "--no-cache" ])
        Assert.Equal(ExitCode.Success, code)
        Assert.DoesNotContain("[y/N]", out)
        let _, calls = started box
        Assert.Equal(4, calls.Length)

        // Withdrawn: asked again.
        let code, out = instar box None [ "rank"; "--withdraw-consent" ]
        Assert.Equal(ExitCode.Success, code)
        Assert.Contains("Consent withdrawn for", out)
        Assert.False(kept box)
        let _, out = instar box (Some "n") (rank @ [ "--no-cache" ])
        Assert.Contains("[y/N]", out)
        let _, calls = started box
        Assert.Equal(4, calls.Length))

[<Fact>]
let ``instar.json can't give consent: refused on a terminal or not, nothing started`` () =
    skipUnlessPosix ()

    withReport (fun box rank ->
        File.WriteAllText(Path.Combine(box.Work, "instar.json"), """{ "ai": { "consent": true } }""")

        for answer in [ None; Some "y" ] do
            let code, out = instar box answer rank
            nothingStarted box
            Assert.Equal(ExitCode.UsageError, code)
            Assert.Contains("never by a file in the repository", out))

// ---------------------------------------------------------------- instar run, on the tiny solution

/// A copy of fixtures/Tiny in the box's working folder, with the repository's global.json (SDK 10) and an
/// instar.json whose break threshold the run's 60% is under, so the run exits 1 and ranking must keep that.
let private withTiny (f: Box -> unit) =
    inBox (fun box ->
        let source =
            Path.Combine(repository, "tests", "Instar.Cli.Tests", "fixtures", "Tiny")

        for file in Directory.GetFiles(source, "*", SearchOption.AllDirectories) do
            let relative = Path.GetRelativePath(source, file)

            if
                not (
                    relative.Split(Path.DirectorySeparatorChar)
                    |> Array.exists (fun p -> p = "bin" || p = "obj")
                )
            then
                let target = Path.Combine(box.Work, relative)
                Directory.CreateDirectory(Path.GetDirectoryName target) |> ignore
                File.Copy(file, target)

        File.Copy(Path.Combine(repository, "global.json"), Path.Combine(box.Work, "global.json"))

        File.WriteAllText(
            Path.Combine(box.Work, "instar.json"),
            """{ "thresholds": { "high": 90, "low": 80, "break": 70 } }"""
        )

        f box)

[<Fact>]
let ``run: never started, with consent kept, on a terminal or not`` () =
    skipUnlessPosix ()

    withTiny (fun box ->
        give box

        for answer in [ None; Some "y" ] do
            let code, out = instar box answer [ "run"; "--full" ]
            nothingStarted box
            Assert.Equal(ExitCode.BelowThreshold, code)
            Assert.Contains("Survived (2):", out)
            Assert.DoesNotContain("[y/N]", out))

[<Fact>]
let ``run --rank without a terminal: not started without --consent, started with it, the run's exit code kept`` () =
    skipUnlessPosix ()

    withTiny (fun box ->
        give box
        let code, out = instar box None [ "run"; "--full"; "--rank" ]
        nothingStarted box
        Assert.Equal(ExitCode.BelowThreshold, code)
        Assert.Contains("WARNING: --rank will send nothing after the run", out)

        let code, _ = instar box None [ "run"; "--full"; "--rank"; "--dry-run" ]
        nothingStarted box
        Assert.Equal(ExitCode.BelowThreshold, code)

        let code, out = instar box None [ "run"; "--full"; "--rank"; "--consent" ]
        Assert.Equal(ExitCode.BelowThreshold, code)
        Assert.Contains("Ranked 2 of 2", out)
        sent box 2)

[<Fact>]
let ``run --rank on a terminal: dry run and no are not started, yes is started, the run's exit code kept`` () =
    skipUnlessPosix ()

    withTiny (fun box ->
        let code, out = instar box (Some "y") [ "run"; "--full"; "--rank"; "--dry-run" ]
        nothingStarted box
        Assert.Equal(ExitCode.BelowThreshold, code)
        Assert.DoesNotContain("[y/N]", out)

        let code, out = instar box (Some "n") [ "run"; "--full"; "--rank" ]
        nothingStarted box
        Assert.Equal(ExitCode.BelowThreshold, code)
        Assert.Contains("[y/N]", out)
        Assert.False(kept box)

        let code, out = instar box (Some "y") [ "run"; "--full"; "--rank" ]
        Assert.Equal(ExitCode.BelowThreshold, code)
        Assert.Contains("Ranked 2 of 2", out)
        Assert.True(kept box)
        sent box 2)
