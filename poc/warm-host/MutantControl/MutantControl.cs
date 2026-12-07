using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;

namespace Instar;

/// <summary>
/// Runtime switch compiled into mutated code: <c>if MutantControl.On(42) then mutated else original</c>.
///
/// Where the active mutant id comes from:
/// - INSTAR_MUTANT_FILE: a 4-byte file, memory-mapped, that the host rewrites between runs (warm process).
/// - INSTAR_ACTIVE: a fixed id for the whole process (cold process, one per mutant).
/// - neither: no mutant is active.
///
/// With INSTAR_COVERAGE_FILE set, every id passed to On is recorded and written out at process exit,
/// one line per id: "hit 42", plus "once 42" when the first hit happened inside a static initialiser
/// or a Lazy value, i.e. code that only runs once per process.
/// </summary>
public static class MutantControl
{
    private static readonly MemoryMappedViewAccessor? View;
    private static readonly int FixedId = -1;
    private static readonly string? CoverageFile;
    private static readonly ConcurrentDictionary<int, bool> Hits = new();

    static MutantControl()
    {
        var mutantFile = Environment.GetEnvironmentVariable("INSTAR_MUTANT_FILE");
        if (!string.IsNullOrEmpty(mutantFile))
        {
            var stream = new FileStream(mutantFile, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
            var map = MemoryMappedFile.CreateFromFile(stream, null, sizeof(int), MemoryMappedFileAccess.ReadWrite,
                HandleInheritability.None, leaveOpen: false);
            View = map.CreateViewAccessor(0, sizeof(int), MemoryMappedFileAccess.Read);
        }
        else if (int.TryParse(Environment.GetEnvironmentVariable("INSTAR_ACTIVE"), out var id))
        {
            FixedId = id;
        }

        CoverageFile = Environment.GetEnvironmentVariable("INSTAR_COVERAGE_FILE");
        if (!string.IsNullOrEmpty(CoverageFile))
            AppDomain.CurrentDomain.ProcessExit += (_, _) => Flush();
    }

    public static int ActiveId => View?.ReadInt32(0) ?? FixedId;

    public static bool On(int id)
    {
        if (CoverageFile is not null && !Hits.ContainsKey(id))
            Hits.TryAdd(id, InOncePerProcessCode());
        return ActiveId == id;
    }

    // True when the mutated code is running inside its own assembly's static initialiser, or inside a Lazy
    // factory. Only frames up to the first one outside the mutated assembly count: test frameworks have static
    // initialisers of their own (FsCheck's, for one) that must not make every mutant look once-per-process.
    private static bool InOncePerProcessCode()
    {
        var frames = new StackTrace(2, false).GetFrames();
        if (frames is null || frames.Length == 0) return false;
        var mutated = frames[0].GetMethod()?.DeclaringType?.Assembly;
        foreach (var f in frames)
        {
            var m = f.GetMethod();
            var type = m?.DeclaringType;
            if (type?.FullName?.StartsWith("System.Lazy", StringComparison.Ordinal) == true) return true;
            if (type?.Assembly != mutated) return false;
            if (m!.Name == ".cctor") return true;
        }

        return false;
    }

    private static void Flush()
    {
        var lines = Hits.SelectMany(kv => kv.Value
            ? new[] { $"hit {kv.Key}", $"once {kv.Key}" }
            : new[] { $"hit {kv.Key}" });
        File.WriteAllLines(CoverageFile!, lines);
    }
}
