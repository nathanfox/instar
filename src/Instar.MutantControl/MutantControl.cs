using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;

namespace Instar;

/// <summary>
/// Runtime switch compiled into mutated code: <c>if MutantControl.On(42) then mutated else original</c>.
///
/// Where the active mutant id comes from:
/// - INSTAR_MUTANT_FILE: a file, memory-mapped, whose first 4 bytes the host rewrites between runs (warm process).
///   Real-world trial: any bytes after the first 4 are a hit map, one byte per mutant id. On(id) sets byte 4 + id, so
///   the host can clear the map, run one test and read which mutant sites that test reached (per-test selection).
/// - INSTAR_ACTIVE: a fixed id for the whole process (cold process, one per mutant).
/// - neither: no mutant is active.
///
/// With INSTAR_COVERAGE_FILE set, every id passed to On is recorded and written out at process exit,
/// one line per id: "hit 42", plus "once 42" when any hit (of the first MaxOnceChecks) happened inside a
/// static initializer, code that only runs once per process, or else "lazy 42" when one happened inside a Lazy
/// factory, which runs once per Lazy value: once per process for a module's or a type's static Lazy, once per object
/// for one held by an instance. The host decides which (M2 decision D2).
/// </summary>
public static unsafe class MutantControl
{
    // Real-world trial: the view is read through a raw pointer taken once. Reading it through the accessor
    // (ReadInt32/Write, a safe-handle acquire and release per call) made FSharpx's warm baseline 5-10x slower than a
    // cold run, because instrumented hot loops check the switch millions of times.
    private static readonly MemoryMappedViewAccessor? View;
    private static readonly byte* Base; // start of the mapped file, or null
    private static readonly long HitCapacity; // number of ids the hit map holds (0: no hit map)
    private static readonly int FixedId = -1;
    private static readonly string? CoverageFile;
    private static readonly ConcurrentDictionary<int, (Reason Once, int Checks)> Hits = new();
    private static readonly ConcurrentDictionary<int, (Reason Once, string Why)> OnceWhy = new(); // the deciding frame

    // The stack walk is costly, so each id is checked on at most this many hits during the coverage run.
    private const int MaxOnceChecks = 1000;

    // Flush retries while another process holds the coverage file: up to about 10 seconds in all.
    private const int MaxFlushAttempts = 500;
    private const int FlushRetryMilliseconds = 20;

    // Frames in these assemblies are skipped: runtimes, test frameworks and their runners run static initializers of
    // their own (FsCheck's, for one) that would otherwise make every mutant look once-per-process. An assembly belongs
    // to a root when its name is the root, or the root and a dot and more, ignoring case: `NUnit3.TestAdapter` and
    // `expecto.visualstudio.dotnetcore.testadapter` do, a user's `SystemMonitor.Core` or `NUnitHelpers` doesn't (M0's
    // review). Other libraries count as user code, which is harmless: they don't call into the code under test.
    private static readonly string[] FrameworkRoots =
    [
        "System", "Microsoft", "mscorlib", "netstandard", "FSharp.Core", "xunit", "NUnit", "NUnit3", "MSTest",
        "MSTestAdapter", "NUnitLite", "Expecto", "YoloDev", "FsCheck", "TUnit", "CsCheck", "testhost", "testcentric",
    ];

    static MutantControl()
    {
        var mutantFile = Environment.GetEnvironmentVariable("INSTAR_MUTANT_FILE");
        if (!string.IsNullOrEmpty(mutantFile))
        {
            var stream = new FileStream(mutantFile, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
            var length = Math.Max(sizeof(int), stream.Length);
            var map = MemoryMappedFile.CreateFromFile(stream, null, length, MemoryMappedFileAccess.ReadWrite,
                HandleInheritability.None, leaveOpen: false);
            View = map.CreateViewAccessor(0, length, MemoryMappedFileAccess.ReadWrite);
            HitCapacity = length - sizeof(int);
            byte* p = null;
            View.SafeMemoryMappedViewHandle.AcquirePointer(ref p); // held for the life of the process
            Base = p + View.PointerOffset;
        }
        else if (int.TryParse(Environment.GetEnvironmentVariable("INSTAR_ACTIVE"), out var id))
        {
            FixedId = id;
        }

        // Set but empty (as `INSTAR_COVERAGE_FILE=` leaves it on Unix) means off: On checks only for null.
        var coverageFile = Environment.GetEnvironmentVariable("INSTAR_COVERAGE_FILE");
        CoverageFile = string.IsNullOrEmpty(coverageFile) ? null : coverageFile;
        if (CoverageFile is not null)
            AppDomain.CurrentDomain.ProcessExit += (_, _) => Flush();
    }

    public static int ActiveId => Base != null ? Volatile.Read(ref *(int*)Base) : FixedId;

    public static bool On(int id)
    {
        if (CoverageFile is not null) Record(id);
        if (id >= 0 && id < HitCapacity)
        {
            // Write only on the first hit: a store per check would bounce the cache line between test threads.
            var hit = Base + sizeof(int) + id;
            if (*hit == 0) *hit = 1;
        }
        return ActiveId == id;
    }

    internal static bool IsFramework(string asm) =>
        FrameworkRoots.Any(r => asm.Equals(r, StringComparison.OrdinalIgnoreCase) ||
                                (asm.Length > r.Length && asm[r.Length] == '.' &&
                                 asm.StartsWith(r, StringComparison.OrdinalIgnoreCase)));

    /// <summary>Why a hit may not happen again in the same process; a static initializer outranks a Lazy.</summary>
    private enum Reason : byte
    {
        None,
        Lazy,
        StaticInitializer,
    }

    // Not inlined: InOncePerProcessCode skips exactly its own frame and this one to start at On.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Record(int id)
    {
        var current = Hits.GetOrAdd(id, (Reason.None, 0));
        // A Lazy-only reason keeps checking: a later hit may come from a static initializer.
        if (current.Once == Reason.StaticInitializer || current.Checks >= MaxOnceChecks) return;
        var (reason, why) = InOncePerProcessCode();
        if (reason != Reason.None)
            OnceWhy.AddOrUpdate(id, (reason, why!), (_, prev) => reason > prev.Once ? (reason, why!) : prev);
        Hits.AddOrUpdate(id, (reason, 1), (_, prev) => (reason > prev.Once ? reason : prev.Once, prev.Checks + 1));
    }

    // A static initializer when any frame on the stack, outside runtime and test-framework assemblies, is one (.cctor,
    // which is also how F# initializes module values, in libraries and test executables alike); else a Lazy when any
    // frame is a user Lazy factory. That covers the mutated library's own initialization and a test assembly's
    // module value that calls into it (`let expected = add 2 3`).
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (Reason, string?) InOncePerProcessCode()
    {
        var frames = new StackTrace(2, false).GetFrames();
        if (frames is null) return (Reason.None, null);
        string? factoryAsm = null; // nearest frame inside a Lazy that isn't runtime plumbing: the factory's code
        string? lazy = null; // the innermost user Lazy, if any
        foreach (var f in frames)
        {
            var m = f.GetMethod();
            var type = m?.DeclaringType;
            if (type is null) continue;
            var asm = type.Assembly.GetName().Name ?? "";
            // A Lazy counts only when its factory is user code: FsCheck and test runners evaluate properties and
            // tests inside Lazy factories of their own, which say nothing about the code under test.
            if (type.FullName?.StartsWith("System.Lazy", StringComparison.Ordinal) == true)
            {
                if (lazy is null && factoryAsm is not null && !IsFramework(factoryAsm))
                    lazy = $"{type.FullName} with a factory in {factoryAsm}";
                continue;
            }

            if (asm != "System.Private.CoreLib") factoryAsm = asm;
            if (IsFramework(asm)) continue;
            if (m!.Name == ".cctor") return (Reason.StaticInitializer, $"{type.FullName}..cctor in {asm}");
        }

        return lazy is null ? (Reason.None, null) : (Reason.Lazy, lazy);
    }

    private static void Flush()
    {
        var lines = Hits.SelectMany(kv => kv.Value.Once switch
            {
                Reason.StaticInitializer => new[] { $"hit {kv.Key}", $"once {kv.Key}" },
                Reason.Lazy => new[] { $"hit {kv.Key}", $"lazy {kv.Key}" },
                _ => new[] { $"hit {kv.Key}" },
            })
            .Concat(OnceWhy.Select(kv => $"why {kv.Key} {kv.Value.Why}"));
        var bytes = Encoding.UTF8.GetBytes(string.Concat(lines.Select(l => l + "\n")));

        // Append: test code may start child processes that load the same instrumented assembly and inherit
        // INSTAR_COVERAGE_FILE (FSharpLint's FunctionalTest runs the console). Each process adds its own hits;
        // overwriting would keep only the last process to exit. The host deletes the file before the run.
        // Processes can exit together, so each takes the file exclusively (FileShare.None: a sharing violation on
        // Windows, an flock on Unix), retries while another holds it, and writes everything in one call.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var file = new FileStream(CoverageFile!, FileMode.Append, FileAccess.Write, FileShare.None,
                    bufferSize: 1);
                file.Write(bytes, 0, bytes.Length);
                return;
            }
            // Retry only what another process holding the file can cause. A missing directory or a bad path won't
            // fix itself, so it isn't worth stalling the process's exit.
            catch (IOException e) when (attempt < MaxFlushAttempts &&
                                        e is not (DirectoryNotFoundException or PathTooLongException
                                            or DriveNotFoundException))
            {
                Thread.Sleep(FlushRetryMilliseconds);
            }
            catch (Exception e)
            {
                // Never fail the user's test process over coverage. The host sees the ids missing.
                Console.Error.WriteLine($"instar: could not write coverage to {CoverageFile}: {e.Message}");
                return;
            }
        }
    }
}
