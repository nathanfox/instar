# Runs on the Windows VM, started there by scripts/vm-run-windows.sh (M5 D2), which first copies the packed tool to
# C:\instar\feed, the repository's tracked files to C:\instar\src and the session's settings to C:\instar\session.txt:
#   sdks=<version> <version> ...   the SDKs to install (dotnet-install.ps1)
#   setup-only                     install, then end (the driver's --interactive)
#   run=<spec>                     one per run, in order
# A run is `tests` (the full `dotnet test` of Instar.slnx), `benchmark` (scripts/benchmark.sh in Git Bash), or an
# acceptance repository, <name>[:<sdk>][/<n>[,<class>...]][%<processes>], as scripts/vm-session.sh takes it.
#
# Installs the SDKs into C:\dotnet, Git for Windows (its bash runs repo.json's prepare commands and the benchmark), and
# the tool into C:\instar\tools, then runs each run and keeps in C:\instar\results:
#   - machine.txt: the VM's Windows, processor, memory, disk and SDKs;
#   - <run>\: console.txt; for an acceptance run what scripts/vm-session.sh keeps: run.fsx's comparison.md (reference.md
#     and instrumented\ for a first reference, run.md for a sample), Instar's run folders and profile.md, the report's
#     cost profile (tools/cost-profile); for the benchmark its scorecards;
#   - summary.tsv: each run's exit code and minutes.
# The log is C:\instar\session.log. Ends by writing its exit code to C:\instar\session.done, which the driver polls
# for: 0 when every run passed, 1 when a comparison or the tests failed, 2 when a step failed.
#
# Windows PowerShell 5.1, as the VM has it. No arguments: everything comes from session.txt, so the driver's command
# line on the VM needs no quoting.

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$base = 'C:\instar'
$log = Join-Path $base 'session.log'
$doneFile = Join-Path $base 'session.done'
$results = Join-Path $base 'results'
$src = Join-Path $base 'src'
# Short, for MAX_PATH: a run's clone and Instar's work folders nest deep below it.
$workRoot = 'C:\w'
$overall = 0
$finished = $false

# The driver copies the log while it grows: a write that meets its read handle is tried again, and a line that still
# can't be written is dropped rather than ending the session.
function Write-Line([string]$path, [string]$line) {
    for ($attempt = 1; $attempt -le 10; $attempt++) {
        try {
            Add-Content -Path $path -Value $line -Encoding UTF8 -ErrorAction Stop
            return
        } catch {
            Start-Sleep -Milliseconds 200
        }
    }
}

function Say([string]$message) {
    Write-Line $log $message
}

# Runs a program with its output in the log (and in `$capture` when given) and gives its exit code. Native stderr is
# taken as text, not as an error: Windows PowerShell 5.1 would otherwise stop on its first line.
function Invoke-Logged([string]$file, [string[]]$arguments, [string]$capture = '') {
    # A program that can't be found must fail its run, not pass with the previous program's exit code.
    if (-not (Get-Command $file -ErrorAction SilentlyContinue)) {
        Say "== not found: $file"
        return 2
    }
    $before = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        & $file @arguments 2>&1 | ForEach-Object {
            $line = $_.ToString()
            Write-Line $log $line
            if ($capture -ne '') { Write-Line $capture $line }
        }
        return $LASTEXITCODE
    } finally {
        $ErrorActionPreference = $before
    }
}

function Must([string]$file, [string[]]$arguments) {
    $code = Invoke-Logged $file $arguments
    if ($code -ne 0) { throw "$file $($arguments -join ' ') exited with $code" }
}

try {
    Remove-Item -Force -ErrorAction SilentlyContinue $doneFile
    New-Item -ItemType Directory -Force -Path $results, $workRoot | Out-Null

    $settings = Get-Content (Join-Path $base 'session.txt')
    $sdks = (($settings | Where-Object { $_ -like 'sdks=*' }) -replace '^sdks=', '') -split ' ' | Where-Object { $_ -ne '' }
    $setupOnly = [bool]($settings | Where-Object { $_ -eq 'setup-only' })
    $runs = @($settings | Where-Object { $_ -like 'run=*' } | ForEach-Object { $_ -replace '^run=', '' })
    if ($sdks.Count -eq 0) { throw 'session.txt names no SDKs' }
    if (-not $setupOnly -and $runs.Count -eq 0) { throw 'session.txt names no runs' }

    Say "== installing SDKs: $($sdks -join ' ')"
    $installer = Join-Path $base 'dotnet-install.ps1'
    Invoke-WebRequest -UseBasicParsing -Uri 'https://dot.net/v1/dotnet-install.ps1' -OutFile $installer
    foreach ($version in $sdks) {
        & $installer -Version $version -InstallDir 'C:\dotnet' -NoPath *>&1 | ForEach-Object { Say $_.ToString() }
    }
    $env:DOTNET_ROOT = 'C:\dotnet'
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_NOLOGO = '1'

    Say '== installing Git for Windows (the latest release)'
    $release = Invoke-RestMethod -UseBasicParsing -Uri 'https://api.github.com/repos/git-for-windows/git/releases/latest'
    $asset = $release.assets | Where-Object { $_.name -match '^Git-[0-9.]+-64-bit\.exe$' } | Select-Object -First 1
    if (-not $asset) { throw 'no 64-bit installer in the latest Git for Windows release' }
    $gitSetup = Join-Path $base $asset.name
    Invoke-WebRequest -UseBasicParsing -Uri $asset.browser_download_url -OutFile $gitSetup
    $setup = Start-Process -FilePath $gitSetup -ArgumentList '/VERYSILENT', '/NORESTART', '/NOCANCEL', '/SP-', '/SUPPRESSMSGBOXES' -Wait -PassThru
    if ($setup.ExitCode -ne 0) { throw "the Git for Windows installer exited with $($setup.ExitCode)" }
    # Git's bin has git, bash and sh: run.fsx runs repo.json's prepare commands with `bash -c`.
    $env:PATH = "C:\dotnet;C:\Program Files\Git\cmd;C:\Program Files\Git\bin;$env:PATH"
    # By its full path: a bare `bash` can start System32's WSL launcher, which Windows searches before PATH.
    $env:INSTAR_ACCEPTANCE_BASH = 'C:\Program Files\Git\bin\bash.exe'
    # The patches are LF, and so are the pinned commits: no conversion, or `git apply` fails. Long paths for the clones.
    Must 'git' @('config', '--global', 'core.autocrlf', 'false')
    Must 'git' @('config', '--global', 'core.longpaths', 'true')

    $os = Get-CimInstance Win32_OperatingSystem
    $cpu = Get-CimInstance Win32_Processor | Select-Object -First 1
    $disk = Get-CimInstance Win32_LogicalDisk -Filter "DeviceID='C:'"
    $machine = @(
        "# $env:COMPUTERNAME, $((Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ'))"
        "$($os.Caption) $($os.Version) (build $($os.BuildNumber)), $($os.OSArchitecture)"
        "Processor: $($cpu.Name), $([Environment]::ProcessorCount) logical processors"
        "Memory: $([math]::Round($os.TotalVisibleMemorySize / 1MB, 1)) GiB"
        "C: $([math]::Round($disk.FreeSpace / 1GB, 1)) GiB free of $([math]::Round($disk.Size / 1GB, 1))"
        "Long paths: $((Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\FileSystem').LongPathsEnabled)"
        "Windows Defender real-time protection: $((Get-MpComputerStatus -ErrorAction SilentlyContinue).RealTimeProtectionEnabled)"
        "Git: $(& git --version)"
        'SDKs:'
    ) + @(& dotnet --list-sdks)
    $machine | Set-Content -Path (Join-Path $results 'machine.txt') -Encoding UTF8
    $machine | ForEach-Object { Say $_ }

    # C:\instar\src holds Instar's global.json, so the tool installs and run.fsx runs with SDK 10, as on the laptop.
    Set-Location $src
    $package = Get-ChildItem (Join-Path $base 'feed') -Filter 'Instar.*.nupkg' |
        Where-Object { $_.Name -match '^Instar\.[0-9]' } | Select-Object -First 1
    if (-not $package) { throw 'no Instar package in C:\instar\feed' }
    $version = $package.Name -replace '^Instar\.', '' -replace '\.nupkg$', ''
    Say "== installing Instar $version"
    Must 'dotnet' @('tool', 'install', 'Instar', '--version', $version, '--add-source', (Join-Path $base 'feed'),
        '--tool-path', (Join-Path $base 'tools'))
    $instar = Join-Path $base 'tools\instar.exe'
    Must $instar @('--version')

    if ($setupOnly) {
        # For the shells the user opens: the machine's PATH and DOTNET_ROOT, and sshd restarted so that new SSH
        # sessions get them (this session runs outside sshd).
        $machinePath = [Environment]::GetEnvironmentVariable('PATH', 'Machine')
        foreach ($dir in 'C:\dotnet', (Join-Path $base 'tools'), 'C:\Program Files\Git\bin') {
            if (($machinePath -split ';') -notcontains $dir) { $machinePath = "$dir;$machinePath" }
        }
        [Environment]::SetEnvironmentVariable('PATH', $machinePath, 'Machine')
        [Environment]::SetEnvironmentVariable('DOTNET_ROOT', 'C:\dotnet', 'Machine')
        Restart-Service sshd
        Say '== set up: the tools are installed, on the machine PATH (setup-only)'
        $finished = $true
        return
    }

    "run`texit`tminutes" | Set-Content -Path (Join-Path $results 'summary.tsv') -Encoding UTF8
    foreach ($spec in $runs) {
        $start = Get-Date
        $label = $spec
        $code = 2
        try {
            if ($spec -eq 'tests') {
                $label = 'tests'
                $out = Join-Path $results $label
                New-Item -ItemType Directory -Force -Path $out | Out-Null
                Say '== run tests: dotnet test --solution Instar.slnx'
                $code = Invoke-Logged 'dotnet' @('test', '--solution', 'Instar.slnx') (Join-Path $out 'console.txt')
                # Microsoft.Testing.Platform's codes: 2 is a test that failed, so the session's 1; others stay a failed step.
                if ($code -eq 2) { $code = 1 }
            } elseif ($spec -eq 'benchmark') {
                $label = 'benchmark'
                $out = Join-Path $results $label
                New-Item -ItemType Directory -Force -Path $out | Out-Null
                Say '== run benchmark: bash scripts/benchmark.sh'
                $code = Invoke-Logged 'C:\Program Files\Git\bin\bash.exe' @('scripts/benchmark.sh', '--out', (($out -replace '\\', '/') + '/scorecards')) (Join-Path $out 'console.txt')
            } else {
                # <name>[:<sdk>][/<n>[,<class>...]][%<processes>], checked by the driver.
                $rest = $spec
                $processes = ''
                if ($rest -match '%') { $processes = $rest.Substring($rest.LastIndexOf('%') + 1); $rest = $rest.Substring(0, $rest.LastIndexOf('%')) }
                $perClass = ''
                if ($rest -match '/') { $perClass = $rest.Substring($rest.IndexOf('/') + 1); $rest = $rest.Substring(0, $rest.IndexOf('/')) }
                $classes = ''
                if ($perClass -match ',') { $classes = $perClass.Substring($perClass.IndexOf(',') + 1); $perClass = $perClass.Substring(0, $perClass.IndexOf(',')) }
                $name = $rest
                $sdk = ''
                if ($rest -match ':') { $name = $rest.Substring(0, $rest.IndexOf(':')); $sdk = $rest.Substring($rest.IndexOf(':') + 1) }
                $label = $name
                if ($sdk) { $label += "-sdk$sdk" }
                if ($perClass) { $label += "-per-class$perClass" }
                if ($classes) { $label += '-' + ($classes -replace ',', '-') }
                if ($processes) { $label += "-parallel$processes" }
                $work = Join-Path $workRoot $label
                $arguments = @('fsi', 'acceptance/run.fsx', $name, '--instar', $instar, '--work', $work)
                if ($sdk) { $arguments += @('--sdk', $sdk) }
                if ($perClass) { $arguments += @('--sample-per-class', $perClass, '--seed', '1') }
                if ($classes) { $arguments += @('--sample-class', $classes) }
                if ($processes) { $arguments += @('--parallel', $processes) }
                $out = Join-Path $results $label
                New-Item -ItemType Directory -Force -Path $out | Out-Null
                Say "== run ${label}: dotnet $($arguments -join ' ')"
                $code = Invoke-Logged 'dotnet' $arguments
                # run.fsx makes one folder under --work per run: <name>-<time>\ with console.txt, comparison.md and the clone.
                $run = Get-ChildItem $work -Directory -Filter "$name-*" -ErrorAction SilentlyContinue |
                    Sort-Object LastWriteTime -Descending | Select-Object -First 1
                # What scripts/vm-session.sh keeps: run.fsx's files, the instrumented builds of a first reference (for the
                # survivor audit's probes), Instar's run folders, and the report's cost profile. An error while copying
                # them is logged; the run's own code stands.
                try {
                    if ($run) {
                        foreach ($f in 'console.txt', 'comparison.md', 'new-mutants.tsv', 'reference.md', 'run.md', 'estimate.txt', 'estimate.md') {
                            $path = Join-Path $run.FullName $f
                            if (Test-Path $path) { Copy-Item $path $out }
                        }
                        $instrumented = Join-Path $run.FullName 'instrumented'
                        if (Test-Path $instrumented) { Copy-Item -Recurse $instrumented (Join-Path $out 'instrumented') }
                        $instarRuns = Join-Path $run.FullName 'repo\.instar\runs'
                        if (Test-Path $instarRuns) { Copy-Item -Recurse $instarRuns (Join-Path $out 'runs') }
                    }
                    $report = Get-ChildItem (Join-Path $out 'runs') -Recurse -Filter 'mutation-report.json' -ErrorAction SilentlyContinue |
                        Sort-Object LastWriteTime -Descending | Select-Object -First 1
                    if ($report) {
                        $profiled = Invoke-Logged 'dotnet' @('fsi', 'tools/cost-profile/profile.fsx', $report.FullName, '--name', $label,
                            '--out', (Join-Path $out 'profile.md'))
                        if ($profiled -ne 0) { Say "== run ${label}: the cost profile failed" }
                    }
                } catch {
                    Say "== run ${label}: collecting its results failed: $($_.Exception.Message)"
                }
            }
        } catch {
            Say "== run ${label}: failed: $($_.Exception.Message)"
            $code = 2
        }
        $minutes = [math]::Round(((Get-Date) - $start).TotalMinutes, 1)
        Say "== run ${label}: exit $code after $minutes min"
        "$label`t$code`t$minutes" | Add-Content -Path (Join-Path $results 'summary.tsv') -Encoding UTF8
        if ($code -eq 1) {
            if ($overall -eq 0) { $overall = 1 }
        } elseif ($code -ne 0) {
            $overall = 2
        }
    }
    $finished = $true
} catch {
    Say "== failed: $($_.Exception.Message)"
} finally {
    $status = if ($finished) { $overall } else { 2 }
    Say "== session ended with $status"
    Set-Content -Path $doneFile -Value $status -Encoding ASCII
}
