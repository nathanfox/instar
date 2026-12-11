namespace Instar.Host;

/// <summary>
/// The file MutantControl maps in a warm test process (INSTAR_MUTANT_FILE): 4 bytes of active mutant id, then the hit
/// map, one byte per mutant id, which MutantControl.On sets when the mutant's site runs. Rewritten in place, never
/// recreated, since the server process keeps it mapped. Created, sized and set to "no mutant" before any process
/// starts: a missing file would make every instrumented call throw (M0's closing review).
/// </summary>
public sealed class ControlFile : IDisposable
{
    private readonly int _hitCapacity;

    /// <summary>Creates the file with room for mutant ids 0 to <paramref name="hitCapacity" /> - 1.</summary>
    public ControlFile(string path, int hitCapacity)
    {
        Path = path;
        _hitCapacity = hitCapacity;
        using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite))
            fs.SetLength(sizeof(int) + hitCapacity);
        SetActive(-1);
    }

    /// <summary>The file's path, for INSTAR_MUTANT_FILE.</summary>
    public string Path { get; }

    /// <summary>Activates a mutant, or none with -1.</summary>
    public void SetActive(int id)
    {
        using var fs = new FileStream(Path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
        fs.Write(BitConverter.GetBytes(id));
        fs.Flush(flushToDisk: false);
    }

    /// <summary>Clears the hit map.</summary>
    public void ClearHits()
    {
        if (_hitCapacity == 0) return;
        using var fs = new FileStream(Path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
        fs.Position = sizeof(int);
        fs.Write(new byte[_hitCapacity]);
        fs.Flush(flushToDisk: false);
    }

    /// <summary>The mutant ids whose sites ran since the hit map was last cleared.</summary>
    public HashSet<int> ReadHits()
    {
        var ids = new HashSet<int>();
        if (_hitCapacity == 0) return ids;
        using var fs = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var buffer = new byte[_hitCapacity];
        fs.Position = sizeof(int);
        fs.ReadExactly(buffer);
        for (var i = 0; i < buffer.Length; i++)
            if (buffer[i] != 0)
                ids.Add(i);
        return ids;
    }

    /// <summary>Deletes the file.</summary>
    public void Dispose()
    {
        try
        {
            File.Delete(Path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A process that hasn't exited yet may still map it; the run's folder is removed later anyway.
        }
    }
}
