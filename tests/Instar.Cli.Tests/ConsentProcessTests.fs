/// Exit criterion 4 end to end (M4 decision D2): the built `instar`, run as its own process with the fake `claude`
/// (tests/Instar.FakeClaude) first on PATH and HOME in a temporary folder, on every command path, with and without a
/// terminal. A terminal is a pseudo-terminal that python3 makes and answers the question on, so on Windows, and
/// without python3, only the cases without a terminal run. The fake records each time it's started, so "nothing
/// reached the provider" is checked as "it was never started", `--version` included.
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

/// The fake's build output, beside this assembly's: `tests/Instar.FakeClaude/bin/<configuration>/<framework>`.
let private fakeBuilt =
    AppContext.BaseDirectory.Replace("Instar.Cli.Tests", "Instar.FakeClaude")

/// The fake's program as a folder holds it, and as instar finds `claude` on PATH.
let private programName =
    if OperatingSystem.IsWindows() then
        "claude.exe"
    else
        "claude"

/// Drives a command on a pseudo-terminal: answers the question (`[y/N]`) with its first argument, or ends the input
/// with `<eof>`, and prints everything the command wrote. Its exit code is the command's. On Linux, a Ctrl-D that
/// arrives before .NET's console starts reading is lost (typed characters aren't), and the driver answers as soon as
/// the question appears: so it sends Ctrl-D again every half second until the command ends, for at most 30 seconds.
let private ptyDriver =
    """import os, pty, select, sys, time
answer = sys.argv[1]
argv = sys.argv[2:]
pid, fd = pty.fork()
if pid == 0:
    os.execv(argv[0], argv)
out = bytearray()
answered = 0.0
resent = 0
deadline = time.time() + 240
while time.time() < deadline:
    ready, _, _ = select.select([fd], [], [], 0.5)
    if fd in ready:
        try:
            data = os.read(fd, 65536)
        except OSError:
            break
        if not data:
            break
        out += data
        if not answered and b"[y/N]" in out:
            answered = time.time()
            os.write(fd, b"\x04" if answer == "<eof>" else answer.encode() + b"\n")
    if answered and answer == "<eof>" and resent < 60 and time.time() - answered >= 0.5:
        answered = time.time()
        resent += 1
        try:
            os.write(fd, b"\x04")
        except OSError:
            pass
else:
    os.kill(pid, 9)
_, status = os.waitpid(pid, 0)
sys.stdout.buffer.write(bytes(out))
sys.stdout.flush()
sys.exit(os.WEXITSTATUS(status) if os.WIFEXITED(status) else 128 + os.WTERMSIG(status))
"""

/// A program on PATH: on Windows, its `.exe`.
let private onPath (name: string) =
    let file = if OperatingSystem.IsWindows() then name + ".exe" else name

    (Environment.GetEnvironmentVariable "PATH"
     |> Option.ofObj
     |> Option.defaultValue "")
        .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
    |> Array.map (fun d -> Path.Combine(d, file))
    |> Array.tryFind File.Exists

let private python = lazy (onPath "python3")

let private dotnet =
    lazy
        (Environment.GetEnvironmentVariable "DOTNET_HOST_PATH"
         |> Option.ofObj
         |> Option.filter File.Exists
         |> Option.orElse (onPath "dotnet")
         |> Option.defaultWith (fun () -> failwith "dotnet not found"))

/// A pseudo-terminal can be made: python3's pty module is POSIX only.
let private hasTerminal =
    lazy (not (OperatingSystem.IsWindows()) && python.Value.IsSome)

/// For a test that's all on a terminal.
let private skipWithoutTerminal () =
    if OperatingSystem.IsWindows() then
        Assert.Skip "No pseudo-terminal on Windows: python3's pty module is POSIX only."

    if python.Value.IsNone then
        Assert.Skip "python3 isn't on PATH: it makes the pseudo-terminal."

/// The answers a test can give here: on a terminal (Some) only where one can be made, without one (None) always.
let private answers (all: string option list) =
    all |> List.filter (fun a -> a.IsNone || hasTerminal.Value)

/// A test's machine: a working folder, HOME, and the fake first on PATH.
type Box =
    {
        /// Where instar runs: the repository consent is keyed by, with links resolved.
        Work: string
        Home: string
        Fake: string
        /// The consent store as instar finds it under this HOME.
        Store: Consent.Store
        /// Each `instar` run in the box: its arguments, exit code and output, for a failure's message.
        Log: Collections.Generic.List<string>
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

/// A file's text, or what stood in its way, cut to `limit` characters.
let private textOf (limit: int) (file: string) =
    try
        let text = File.ReadAllText file

        if text.Length > limit then
            text.Substring(0, limit) + $"... ({text.Length} characters)"
        else
            text
    with e ->
        $"({e.GetType().Name}: {e.Message})"

/// Everything the box shows about what happened, for a failing test's message: each `instar` run with its output;
/// each start of the fake, with its arguments, times and whether its process is still running; and the latest
/// ranking's summary and `ranking.json`.
let private describe (box: Box) =
    let text = StringBuilder()
    let line (s: string) = text.AppendLine s |> ignore
    line "---- instar runs in the box"
    lock box.Log (fun () -> box.Log |> Seq.iter line)

    let versions, calls = started box

    for kind, records in [ "versions", versions; "calls", calls ] do
        line $"---- the fake's {kind}: {records.Length}"

        for record in records do
            let file name = Path.Combine(record, name)
            let args = (textOf 300 (file "args")).Replace('\000', ' ').TrimEnd()

            let running =
                match Int32.TryParse((textOf 100 (file "pid")).Trim()) with
                | true, pid ->
                    try
                        use p = Process.GetProcessById pid
                        if p.HasExited then "ended" else $"pid {pid} still running"
                    with _ ->
                        "ended"
                | _ -> "no pid"

            let ended =
                if File.Exists(file "ended") then
                    (textOf 100 (file "ended")).Trim()
                else
                    "never"

            let began = (textOf 100 (file "started")).Trim()
            line $"{Path.GetFileName record}: started {began}, ended {ended}, {running}; args: {args}"

        let log = Path.Combine(box.Fake, $"{kind}.log")

        if File.Exists log then
            line $"-- {kind}.log"
            line (textOf 4000 log)

    let rank = Path.Combine(box.Work, ".instar", "rank")

    if Directory.Exists rank then
        match Directory.GetDirectories rank |> Array.sort |> Array.tryLast with
        | Some latest ->
            line $"---- the latest ranking, {Path.GetFileName latest}"

            for name in [ "summary.txt"; "ranking.json" ] do
                if File.Exists(Path.Combine(latest, name)) then
                    line $"-- {name}"
                    line (textOf 6000 (Path.Combine(latest, name)))
        | None -> line "---- no ranking folder"

    text.ToString()

/// The variables that place the box's consent store, as instar is given them: HOME, and on Windows APPDATA.
let private boxVariable (home: string) (name: string) =
    match name with
    | "HOME" -> Some home
    | "APPDATA" -> Some(Path.Combine(home, "AppData", "Roaming"))
    | _ -> None

/// Runs `f` in a new box, deleted after. A failure's message gets what the box shows (`describe`).
let private inBox (f: Box -> 'a) =
    let root = Directory.CreateTempSubdirectory("instar-consent-process-").FullName

    try
        let work = Path.Combine(root, "work")
        let home = Path.Combine(root, "home")
        let fake = Path.Combine(root, "fake")

        for d in [ work; home; fake ] do
            Directory.CreateDirectory d |> ignore

        for file in Directory.GetFiles fakeBuilt do
            File.Copy(file, Path.Combine(fake, Path.GetFileName file))

        let folder =
            Consent.folderFrom (OperatingSystem.IsWindows()) (OperatingSystem.IsMacOS()) (boxVariable home)
            |> Result.defaultWith failwith

        let box =
            {
                Work = CommandLine.physicalPath work
                Home = home
                Fake = CommandLine.physicalPath fake
                Store = Consent.store folder
                Log = Collections.Generic.List<string>()
            }

        try
            f box
        with e ->
            raise (Exception($"{e.Message}\n\n{describe box}", e))
    finally
        try
            Directory.Delete(root, true)
        with _ ->
            ()

/// The fake's full path, as instar finds it on PATH.
let private fakeCommand (box: Box) = Path.Combine(box.Fake, programName)

/// PATH with the fake first, and no other folder holding a `claude`: a test that sends must reach the fake, never
/// a real CLI.
let private path (box: Box) =
    let others =
        (Environment.GetEnvironmentVariable "PATH"
         |> Option.ofObj
         |> Option.defaultValue "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
        |> Array.filter (fun d -> not (File.Exists(Path.Combine(d, programName))))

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
    // Windows doesn't set HOME, as a rule.
    let realHome =
        [ "HOME"; "USERPROFILE" ]
        |> List.tryPick (Environment.GetEnvironmentVariable >> Option.ofObj)
        |> Option.defaultWith (fun () -> failwith "neither HOME nor USERPROFILE is set")

    info.Environment["PATH"] <- path box
    info.Environment["HOME"] <- box.Home
    info.Environment["APPDATA"] <- (boxVariable box.Home "APPDATA").Value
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

    // For the fake, a framework-dependent program: the .NET this test runs on (its runtime folder is
    // `<root>/shared/Microsoft.NETCore.App/<version>/`), as `dotnet` on PATH may be a link or a shim.
    info.Environment["DOTNET_ROOT"] <-
        DirectoryInfo(Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory()).Parent.Parent.Parent.FullName

    info.Environment["DOTNET_NOLOGO"] <- "1"
    use proc = Process.Start info
    proc.StandardInput.Close()
    let out = proc.StandardOutput.ReadToEndAsync()
    let err = proc.StandardError.ReadToEndAsync()
    let shown = String.Join(' ', args)

    let typed =
        answer
        |> Option.map (fun a -> $" (on a terminal, answering {a})")
        |> Option.defaultValue ""

    // Longer than the terminal driver's own 240 seconds: when instar hangs on a terminal, the driver kills it and
    // prints what it wrote, which the log keeps.
    if not (proc.WaitForExit(TimeSpan.FromMinutes 5.0)) then
        proc.Kill true
        proc.WaitForExit(TimeSpan.FromSeconds 10.0) |> ignore

        let partial =
            [ out; err ]
            |> List.map (fun t ->
                if t.Wait(TimeSpan.FromSeconds 5.0) then
                    t.Result
                else
                    "(not read)")
            |> String.concat ""

        lock box.Log (fun () -> box.Log.Add $"$ instar {shown}{typed}: didn't end, killed\n{partial}")
        failwith $"instar {shown} didn't end"

    let output = (out.Result + err.Result).Replace("\r\n", "\n")
    lock box.Log (fun () -> box.Log.Add $"$ instar {shown}{typed}: exit {proc.ExitCode}\n{output}")
    proc.ExitCode, output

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
        // Quoted as a shell would need it: on Windows, for its backslashes.
        Assert.Contains($"Command:   {Rank.quoted (fakeCommand box)} -p --model", out)
        sent box 2)

[<Fact>]
let ``rank --dry-run: not started, on a terminal or not, and the prompts are written`` () =
    withReport (fun box rank ->
        give box

        let given = answers [ None; Some "y" ]

        for answer in given do
            let code, out = instar box answer (rank @ [ "--dry-run" ])
            nothingStarted box
            Assert.Equal(ExitCode.Success, code)
            Assert.Contains("Dry run: nothing was sent.", out)
            Assert.DoesNotContain("[y/N]", out)

        let folders = Directory.GetDirectories(Path.Combine(box.Work, ".instar", "rank"))
        Assert.Equal(given.Length, folders.Length)

        for folder in folders do
            Assert.True(File.Exists(Path.Combine(folder, "prompts", "0002.txt"))))

[<Fact>]
let ``rank on a terminal: no is not started, yes is started and kept, kept is started without asking`` () =
    skipWithoutTerminal ()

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
    withReport (fun box rank ->
        File.WriteAllText(Path.Combine(box.Work, "instar.json"), """{ "ai": { "consent": true } }""")

        for answer in answers [ None; Some "y" ] do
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
    withTiny (fun box ->
        give box

        for answer in answers [ None; Some "y" ] do
            let code, out = instar box answer [ "run"; "--full" ]
            nothingStarted box
            Assert.Equal(ExitCode.BelowThreshold, code)
            Assert.Contains("Survived (2):", out)
            Assert.DoesNotContain("[y/N]", out))

[<Fact>]
let ``run --rank without a terminal: not started without --consent, started with it, the run's exit code kept`` () =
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
    skipWithoutTerminal ()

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
