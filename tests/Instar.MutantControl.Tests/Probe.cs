using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Instar.MutantControlTests;

/// <summary>
/// The probe program running in a child process. MutantControl reads its environment once, in its static
/// constructor, and writes coverage at process exit, so every test needs a fresh process.
/// </summary>
internal sealed class Probe : IDisposable
{
    private static readonly string[] InstarVariables = ["INSTAR_MUTANT_FILE", "INSTAR_ACTIVE", "INSTAR_COVERAGE_FILE"];

    private readonly Process _process;

    public Probe(params (string Name, string Value)[] environment)
    {
        var start = new ProcessStartInfo(DotnetHost())
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "Instar.MutantControl.Probe.dll"));
        // Only the variables a test sets: never inherit them (Instar may one day run on its own tests).
        foreach (var name in InstarVariables)
            start.Environment.Remove(name);
        foreach (var (name, value) in environment)
            start.Environment[name] = value;
        _process = Process.Start(start) ?? throw new InvalidOperationException("The probe did not start.");
    }

    public string Send(string command)
    {
        _process.StandardInput.WriteLine(command);
        return _process.StandardOutput.ReadLine() ?? throw new InvalidOperationException("The probe exited early.");
    }

    public bool On(int id) => bool.Parse(Send($"on {id}"));

    public int ActiveId => int.Parse(Send("active"));

    /// <summary>Closes stdin and waits for a clean exit, which is when MutantControl writes its coverage file.</summary>
    public void Exit()
    {
        CloseInput();
        WaitForCleanExit();
    }

    /// <summary>Closes stdin: the probe starts to exit. Lets a test make several probes exit together.</summary>
    public void CloseInput() => _process.StandardInput.Close();

    public void WaitForCleanExit()
    {
        if (!_process.WaitForExit(TimeSpan.FromSeconds(30)))
            throw new TimeoutException("The probe did not exit.");
        Assert.Equal(0, _process.ExitCode);
    }

    public void Dispose()
    {
        if (!_process.HasExited)
        {
            // Wait, too: on Windows the control file can't be deleted while the probe still has it mapped.
            _process.Kill();
            _process.WaitForExit();
        }

        _process.Dispose();
    }

    // The dotnet executable that runs this test process (it may not be on PATH, or not be the default install).
    private static string DotnetHost()
    {
        var fromSdk = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        if (!string.IsNullOrEmpty(fromSdk) && File.Exists(fromSdk))
            return fromSdk;
        // The runtime directory is <dotnet root>/shared/Microsoft.NETCore.App/<version>/.
        var root = Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", ".."));
        var host = Path.Combine(root, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");
        return File.Exists(host) ? host : "dotnet";
    }
}

/// <summary>A temporary file, deleted on dispose.</summary>
internal sealed class TempFile : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"instar-test-{Guid.NewGuid():N}");

    public void Dispose()
    {
        try
        {
            File.Delete(Path);
        }
        catch (IOException)
        {
            // Cleanup only: never hide a test's real failure behind a delete error.
        }
    }
}

/// <summary>Writes and reads the control file the way the host does: a 4-byte active id, then the hit map.</summary>
internal static class ControlFile
{
    public static void Create(string path, int activeId, int hitCapacity)
    {
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
        fs.SetLength(sizeof(int) + hitCapacity);
        fs.Write(BitConverter.GetBytes(activeId));
    }

    // Rewritten in place, never recreated: the probe keeps the file mapped.
    public static void WriteActive(string path, int id)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
        fs.Write(BitConverter.GetBytes(id));
    }

    // Zeroed in place, as the host does between tests: truncating a mapped file fails on Windows.
    public static void ClearHits(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
        var hitCapacity = (int)fs.Length - sizeof(int);
        fs.Position = sizeof(int);
        fs.Write(new byte[hitCapacity]);
    }

    public static byte[] ReadHitMap(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var map = new byte[fs.Length - sizeof(int)];
        fs.Position = sizeof(int);
        fs.ReadExactly(map);
        return map;
    }
}
