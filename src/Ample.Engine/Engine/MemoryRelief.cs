using System.Diagnostics;
using System.Runtime;

namespace Ample.Engine.Engine;

/// <summary>When a program gives memory back, and how. One class decides it for the server and the Studio; only the numbers differ.</summary>
/// <param name="Limit">No collection while the program is smaller than this (bytes).</param>
/// <param name="Growth">No collection when the program grew less than this since the last one (bytes): what stayed then is in use, and a second collection would only cost its pause.</param>
/// <param name="Apart">The shortest time between two collections.</param>
/// <param name="PrivateBytes">Whether the size is the private memory of the process; false for the managed heap in use.</param>
/// <param name="GiveBack">Whether the empty parts of the heap go back to the system. A plain forced collection of the server GC keeps them (measured 2026-12-23: 736 MB stayed 754 MB,
/// against 283 MB with this on).</param>
/// <param name="Scratch">Whether the pool of scratch arrays is emptied.</param>
/// <param name="TrackerCaches">Whether the cached tracker modules and plans are dropped.</param>
/// <param name="Inputs">Whether the takes that builds kept as input are let go, also those of an open project (at most 512 MB; a later build reads what it needs again).</param>
public sealed record ReliefRule(long Limit, long Growth, TimeSpan Apart, bool PrivateBytes, bool GiveBack, bool Scratch, bool TrackerCaches, bool Inputs = false)
{
    private const long Mb = 1024L * 1024;

    /// <summary>Gets the rule of the server after a build or an analysis.</summary>
    public static ReliefRule ServerAfterWork { get; } = new(512 * Mb, 0, TimeSpan.FromSeconds(15), PrivateBytes: false, GiveBack: false, Scratch: false, TrackerCaches: true);

    /// <summary>Gets the rule of the server once a minute.</summary>
    public static ReliefRule ServerWatch { get; } = ServerAfterWork with { Limit = 1024 * Mb };

    /// <summary>Gets the rule of the Studio after a build, when nothing plays.</summary>
    public static ReliefRule StudioAfterBuild { get; } = new(1536 * Mb, 512 * Mb, TimeSpan.FromMinutes(1), PrivateBytes: true, GiveBack: true, Scratch: true, TrackerCaches: false, Inputs: true);
}

/// <summary>What a collection did.</summary>
/// <param name="PrivateBefore">The private memory of the process before it.</param>
/// <param name="PrivateAfter">The private memory of the process after it.</param>
/// <param name="HeapBefore">The managed heap in use before it, with what was no longer needed.</param>
/// <param name="HeapAfter">The managed heap in use after it.</param>
/// <param name="ScratchFreed">The bytes the pool of scratch arrays let go.</param>
/// <param name="InputsFreed">The bytes of the inputs of builds that were let go.</param>
/// <param name="Pause">How long the program stood still.</param>
public readonly record struct ReliefReport(long PrivateBefore, long PrivateAfter, long HeapBefore, long HeapAfter, long ScratchFreed, long InputsFreed, TimeSpan Pause);

/// <summary>The memory of a process, as <see cref="MemoryRelief"/> reads and collects it (a test gives numbers of its own).</summary>
public interface IReliefMemory
{
    /// <summary>Gets the private memory of the process.</summary>
    long PrivateBytes { get; }

    /// <summary>Gets the managed heap in use.</summary>
    long HeapBytes { get; }

    /// <summary>Collects everything, with the big arrays moved together; every thread waits.</summary>
    /// <param name="giveBack">Whether the empty parts of the heap go back to the system.</param>
    void Collect(bool giveBack);
}

/// <summary>
/// Gives memory back after heavy work. Builds and analyses make big arrays, which .NET only collects in a full collection and does not move together on its own, so the process keeps growing.
/// </summary>
/// <param name="memory">The memory of the process.</param>
/// <param name="clock">The clock.</param>
public sealed class MemoryRelief(IReliefMemory memory, TimeProvider clock)
{
    private readonly object gate = new();
    private DateTimeOffset? last;
    private long left;   // the size after the last collection

    /// <summary>Gets the one of this process.</summary>
    public static MemoryRelief Shared { get; } = new(new ProcessMemory(), TimeProvider.System);

    /// <summary>Collects when the rule says so. It blocks every thread of the process while it runs: call it when nothing plays.</summary>
    /// <param name="rule">The rule.</param>
    /// <param name="stillQuiet">Asked once more right before the pause, after the caches were let go (which takes a moment): false stops it, and the next call may try again
    /// at once. Null: no last look.</param>
    /// <returns>What it did, or null when the rule said no or something started.</returns>
    public ReliefReport? CollectWhenLarge(ReliefRule rule, Func<bool>? stillQuiet = null)
    {
        ArgumentNullException.ThrowIfNull(rule);
        lock (gate)
        {
            long size = rule.PrivateBytes ? memory.PrivateBytes : memory.HeapBytes;
            if (size < rule.Limit || size - left < rule.Growth) return null;
            DateTimeOffset now = clock.GetUtcNow();
            if (last is { } before && now - before < rule.Apart) return null;
            long privateBefore = memory.PrivateBytes, heapBefore = memory.HeapBytes, scratch = 0;
            if (rule.TrackerCaches)
            {
                // modules and plans that are only kept in case they are asked again
                Ample.Audio.Tracker.TrackerPlanCache.Clear();
                Ample.Audio.Tracker.TrackerModuleCache.Clear();
            }

            if (rule.Scratch)
            {
                scratch = Ample.Audio.Engine.ScratchPool.RetainedBytes;
                Ample.Audio.Engine.ScratchPool.Clear();
            }

            long inputs = rule.Inputs ? BuildEngine.ReleaseInputs() : 0;
            // the last look: a note, a recording or playback that began while the caches were let go must not fall into the pause (nothing on the audio path waits for this)
            if (stillQuiet?.Invoke() == false) return null;
            last = now;
            long started = clock.GetTimestamp();
            memory.Collect(rule.GiveBack);
            TimeSpan pause = clock.GetElapsedTime(started);
            left = rule.PrivateBytes ? memory.PrivateBytes : memory.HeapBytes;
            return new ReliefReport(privateBefore, memory.PrivateBytes, heapBefore, memory.HeapBytes, scratch, inputs, pause);
        }
    }

    private sealed class ProcessMemory : IReliefMemory
    {
        public long PrivateBytes
        {
            get
            {
                using Process self = Process.GetCurrentProcess();
                return self.PrivateMemorySize64;
            }
        }

        public long HeapBytes => GC.GetTotalMemory(forceFullCollection: false);

        public void Collect(bool giveBack)
        {
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(GC.MaxGeneration, giveBack ? GCCollectionMode.Aggressive : GCCollectionMode.Forced, blocking: true, compacting: true);
        }
    }
}
