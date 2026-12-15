namespace Instar.Host;

/// <summary>
/// What the test processes of a run share (M2 decision D8): slots, one per run of tests at once, and a memory budget,
/// of which each run holds its test project's expected peak while it runs, and each warm server for as long as it
/// lives. M2 T6's VM comparison: eight whole-suite processes of FSharpx's Experimental.Tests at once ran a 64 GB machine
/// out of memory, and the processes the kernel killed got crash verdicts. A run is let in when no other run holds a
/// slot, whatever its memory, so a budget smaller than one process still makes progress.
/// </summary>
/// <remarks>
/// Waiters are looked at in order, and one that fits goes past those waiting for memory: FSharpLint's 8-second runs
/// waited behind 100-second ones that needed 14 GB each, and its run took twice as long (M2 T4, VM session 10). A waiter
/// passed often enough holds back the runs that would take memory; one larger than the whole budget, which gets in only
/// when nothing else runs, holds back every run. One that only the warm servers' memory rules out holds back nothing, as
/// waiting runs wouldn't make room for it: it gets in once servers stop, which they do when their mutants are done. One
/// that needs every slot always holds back everything.
/// </remarks>
public sealed class RunSlots
{
    private readonly object _gate = new();
    private readonly LinkedList<Waiter> _queue = new();
    private readonly HashSet<Lease> _active = new(); // leases holding a slot
    private int _freeSlots;
    private long _usedMemory; // by runs and warm servers
    private long _reserved; // by warm servers alone

    /// <param name="slots">How many runs of tests may run at once.</param>
    /// <param name="memory">The memory budget in bytes (<see cref="long.MaxValue" />: none).</param>
    public RunSlots(int slots, long memory)
    {
        Slots = Math.Max(1, slots);
        Memory = memory;
        _freeSlots = Slots;
    }

    /// <summary>How many runs of tests may run at once.</summary>
    public int Slots { get; }

    /// <summary>The memory budget in bytes.</summary>
    public long Memory { get; }

    /// <summary>One slot and <paramref name="memory" /> bytes, held until the lease is disposed.</summary>
    public Task<Lease> TakeAsync(long memory, CancellationToken cancel) => Enqueue(1, memory, cancel);

    /// <summary>
    /// Every slot, so nothing else runs tests meanwhile: for running again what the kernel killed while others ran.
    /// </summary>
    public Task<Lease> TakeAllAsync(long memory, CancellationToken cancel) => Enqueue(Slots, memory, cancel);

    /// <summary>
    /// Memory for a process that lives across runs (a warm server), held without a slot until disposed. Forced, it's
    /// granted at once, over the budget if need be (a project's first warm server, which it can't do without);
    /// otherwise null when it doesn't fit now, with <paramref name="spare" /> bytes more left for other runs, or would
    /// take the room kept for a waiter that holds others back.
    /// </summary>
    public Lease? Reserve(long memory, bool force, long spare = 0)
    {
        lock (_gate)
        {
            if (!force && (_usedMemory + memory + spare > Memory ||
                           _queue.Any(w => HoldsMemory(w) && _reserved + memory + w.Memory > Memory)))
                return null;
            _usedMemory += memory;
            _reserved += memory;
            return new Lease(this, 0, memory);
        }
    }

    /// <summary>
    /// The memory a run may use: 80% of what the system has available now (on Linux, <c>MemAvailable</c>), at most the
    /// memory the process may have (a container's limit, as the runtime sees it); or half of that limit where
    /// <c>MemAvailable</c> can't be read.
    /// </summary>
    public static long AvailableMemory()
    {
        var limit = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        try
        {
            if (OperatingSystem.IsLinux())
                foreach (var line in File.ReadLines("/proc/meminfo"))
                    if (line.StartsWith("MemAvailable:", StringComparison.Ordinal))
                        return (long)(0.8 * Math.Min(limit,
                            long.Parse(line.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1]) * 1024));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException)
        {
        }

        return limit / 2;
    }

    /// <summary>A size in bytes as the console says it: MB, or GB from 1 GB.</summary>
    public static string Size(long bytes) =>
        bytes == long.MaxValue ? "unlimited"
        : bytes >= 10L << 30 ? $"{bytes / (double)(1L << 30):F0} GB"
        : bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):F1} GB"
        : $"{bytes >> 20} MB";

    private Task<Lease> Enqueue(int slots, long memory, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        var waiter = new Waiter(Math.Min(slots, Slots), memory);
        lock (_gate)
        {
            waiter.Node = _queue.AddLast(waiter);
            Pump();
        }

        if (!waiter.Done.Task.IsCompleted && cancel.CanBeCanceled)
        {
            var registration = cancel.Register(() =>
            {
                lock (_gate)
                {
                    if (waiter.Node?.List is null) return; // granted already
                    _queue.Remove(waiter.Node);
                    waiter.Node = null;
                    Pump(); // the head may have changed
                }

                waiter.Done.TrySetCanceled(cancel);
            });
            _ = waiter.Done.Task.ContinueWith(_ => registration.Dispose(), TaskScheduler.Default);
        }

        return waiter.Done.Task;
    }

    /// <summary>How many runs taking memory may go past one waiting for it, before it holds them back.</summary>
    private int PassLimit => 2 * Slots;

    /// <summary>Grants the waiters that fit, in order (see the remarks above). Called under the lock.</summary>
    private void Pump()
    {
        var passed = new List<Waiter>();
        var holdMemory = false; // a passed waiter holds back the runs that take memory
        for (var node = _queue.First; node is not null && _freeSlots > 0;)
        {
            var (w, next) = (node.Value, node.Next);
            if (Fits(w) && !(holdMemory && w.Memory > 0))
            {
                _queue.Remove(node);
                Grant(w);
                foreach (var p in passed)
                    if (w.Memory > 0 || p.Memory > Memory) p.Passed++;
            }
            else
            {
                passed.Add(w);
            }

            if (passed.Any(HoldsAll)) return;
            holdMemory = passed.Any(HoldsMemory);
            node = next;
        }
    }

    private bool HoldsAll(Waiter w) => w.Slots > 1 || (w.Memory > Memory && w.Passed >= PassLimit);

    private bool HoldsMemory(Waiter w) => w.Passed >= PassLimit && _reserved + w.Memory <= Memory;

    private void Grant(Waiter w)
    {
        w.Node = null;
        _freeSlots -= w.Slots;
        _usedMemory += w.Memory;
        var lease = new Lease(this, w.Slots, w.Memory);
        // Each run that overlaps another learns it: a SIGKILL then may be the memory they used together.
        if (_active.Count > 0)
        {
            lease.Shared = true;
            foreach (var other in _active) other.Shared = true;
        }

        _active.Add(lease);
        // Continuations run outside the lock (RunContinuationsAsynchronously).
        w.Done.TrySetResult(lease);
    }

    // A run that needs no memory of its own (a warm server's, held while the server lives) waits for a slot only.
    private bool Fits(Waiter w) =>
        _freeSlots >= w.Slots && (w.Memory == 0 || _active.Count == 0 || _usedMemory + w.Memory <= Memory);

    private void Release(Lease lease)
    {
        lock (_gate)
        {
            _freeSlots += lease.Slots;
            _active.Remove(lease);
            _usedMemory -= lease.Memory;
            if (lease.Slots == 0) _reserved -= lease.Memory;
            Pump();
        }
    }

    private sealed class Waiter(int slots, long memory)
    {
        public int Slots { get; } = slots;
        public long Memory { get; } = memory;
        public LinkedListNode<Waiter>? Node { get; set; }

        /// <summary>How many runs that took memory went past it.</summary>
        public int Passed { get; set; }

        public TaskCompletionSource<Lease> Done { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    /// <summary>A run's slots and memory, or a warm server's memory, until disposed.</summary>
    public sealed class Lease : IDisposable
    {
        private readonly RunSlots _owner;
        private int _disposed;

        internal Lease(RunSlots owner, int slots, long memory)
        {
            _owner = owner;
            Slots = slots;
            Memory = memory;
        }

        internal int Slots { get; }
        internal long Memory { get; }

        /// <summary>Whether another run held a slot at any time while this one did.</summary>
        public bool Shared { get; internal set; }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0) _owner.Release(this);
        }
    }
}
