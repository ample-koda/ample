using System.Globalization;
using System.Runtime;
using System.Text;

namespace Ample.Testing;

/// <summary>
/// Counts what the audio thread allocates while a twin plays a take, without counting what a background gen2 collection adds to the counter
/// (plan D step 10, piece 3b). <see cref="GC.GetAllocatedBytesForCurrentThread"/> moved by up to one allocation quantum (under 8 KiB) on a thread
/// that allocated nothing while a background gen2 ran: 22 to 30 times a minute in a loop of plain arithmetic beside threads that churn the heap,
/// never with background collections switched off (DOTNET_gcConcurrent=0). So each pass runs in a no-GC region, where no collection can run; a
/// pass whose region was lost (the region is process-wide and other tests allocate) may be tried again, at most three times, only when one buffer
/// alone counted bytes, under 8 KiB, and a gen2 collection completed in that pass (a real allocation counts in buffer after buffer).
/// Used by every test that asks the audio thread of a twin, Fuse, Pulse or the Studio to allocate nothing (plan D step 10).
/// </summary>
public static class AudioThreadBytes
{
    /// <summary>The most a retired allocation context can add to the counter: the runtime hands out 8 KiB at a time.</summary>
    public const long Quantum = 8192;

    /// <summary>What the region allows the whole process to allocate during one pass. A measured pass of the synth twin allocates about 83 KB on all
    /// threads together (the voices the preparer makes); the rest is for the tests that run beside it.</summary>
    public const long RegionBytes = 128L * 1024 * 1024;

    private const int Passes = 3;

    /// <summary>How long a background gen2 collection that began before or in a pass may take to complete. The counter moves before it is counted: measured 50 to 170 ms before, and once
    /// 3.3 s, on a PC with four threads that churn. With the 2 s of before, such a pass was blamed on the twin. Only a pass that fails anyway waits this long.</summary>
    private static readonly TimeSpan Gen2Patience = TimeSpan.FromSeconds(30);

    /// <summary>One pass of a twin through its take.</summary>
    /// <param name="Buffers">Per buffer that counted bytes: its first frame and the bytes.</param>
    /// <param name="Detail">What the test adds to a failure (late voices and the like).</param>
    public sealed record Pass(IReadOnlyList<(long Frame, long Bytes)> Buffers, string Detail)
    {
        public long Used => Buffers.Sum(b => b.Bytes);
    }

    /// <summary>Makes a pass with <paramref name="prepare"/> (a fresh twin, warmed up outside the region) and runs it in a region, until one counts
    /// nothing; returns null then, else why it failed, the reason first (xUnit cuts a long message off).
    /// <paramref name="region"/> false runs without the region, <paramref name="patience"/> is the wait for
    /// the gen2 collection (both for the tests of the rule itself).</summary>
    public static string? Measure(Func<Func<Pass>> prepare, bool region = true, TimeSpan? patience = null)
    {
        StringBuilder why = new();
        for (int attempt = 1; attempt <= Passes; attempt++)
        {
            Func<Pass> pass = prepare();
            int gen2 = GC.CollectionCount(2);
            bool started = region && Start();
            Pass p;
            bool held;
            try
            {
                p = pass();
            }
            finally
            {
                held = End(started);
            }

            if (p.Used == 0) return null;
            why.Append(CultureInfo.InvariantCulture, $"pass {attempt} ({(held ? "no GC could run" : started ? "region lost" : "no region")}): {p.Used} B");
            why.Append(string.Concat(p.Buffers.Take(8).Select(b => $" [frame {b.Frame}: {b.Bytes} B]"))).Append(p.Detail).Append("; ");

            // a pass inside a region that held saw no collection: what it counted, the twin allocated
            if (held) return "allocated on this thread while no GC could run: " + why;
            if (p.Buffers.Count(b => b.Bytes != 0) != 1) return "allocated in more than one buffer: " + why;
            if (p.Buffers.Any(b => b.Bytes >= Quantum)) return "allocated 8 KiB or more in one buffer: " + why;
            if (!SpinWait.SpinUntil(() => GC.CollectionCount(2) != gen2, patience ?? Gen2Patience)) return "no gen2 collection completed: " + why;
        }

        return "every pass counted bytes: " + why;
    }

    /// <summary>
    /// The common case: a twin or a chain that is already made and warmed up plays <paramref name="buffers"/> buffers, each by one call of
    /// <paramref name="play"/> (given the buffer's number), and must allocate nothing on this thread. A pass that is tried again plays on from where
    /// the pass before it stopped. Returns null when a pass counted nothing, else why it failed (for <c>Assert.Null</c>).
    /// </summary>
    /// <param name="buffers">How many buffers one pass plays.</param>
    /// <param name="play">Plays one buffer.</param>
    /// <param name="detail">What a failure adds (late voices and the like); read after the pass.</param>
    /// <returns>Null, or why it failed.</returns>
    public static string? Steady(int buffers, Action<int> play, Func<string>? detail = null)
    {
        ArgumentNullException.ThrowIfNull(play);
        long[] counted = new long[buffers];
        return Measure(() => () =>
        {
            for (int k = 0; k < buffers; k++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                play(k);
                counted[k] = GC.GetAllocatedBytesForCurrentThread() - before;
            }

            List<(long Frame, long Bytes)> list = [];
            for (int k = 0; k < buffers; k++)
            {
                if (counted[k] != 0) list.Add((k, counted[k]));
            }

            return new Pass(list, detail?.Invoke() ?? "");
        });
    }

    private static bool Start()
    {
        try
        {
            return GC.TryStartNoGCRegion(RegionBytes);
        }
        catch (InvalidOperationException)
        {
            return false;   // a region is already running
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;   // more than this runtime's region can hold
        }
    }

    private static bool End(bool region)
    {
        if (!region) return false;
        if (GCSettings.LatencyMode != GCLatencyMode.NoGCRegion) return false;
        try
        {
            GC.EndNoGCRegion();
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;   // the process allocated more than the region allowed, or a collection was induced: the region was lost
        }
    }
}
