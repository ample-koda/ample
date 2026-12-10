using Ample.Audio.Engine;

namespace Ample.Engine.Engine;

/// <summary>
/// A measuring gauge, no behaviour: how many block outputs (distinct byte arrays) and how many bytes a build holds in memory between the end of a render and the end of the
/// commit to the takebank, at the same time over all running builds in the process. Interlocked counters only; <see cref="Reset"/> is for tests and benchmarks.
/// </summary>
public static class OutputGauge
{
    private static long currentBytes;
    private static long peakBytes;
    private static long currentCount;
    private static long peakCount;
    private static long totalBytes;
    private static long totalCount;

    /// <summary>Gets the bytes held now.</summary>
    public static long CurrentBytes => Interlocked.Read(ref currentBytes);

    /// <summary>Gets the most bytes held at one time since the last reset.</summary>
    public static long PeakBytes => Interlocked.Read(ref peakBytes);

    /// <summary>Gets the output arrays held now.</summary>
    public static long CurrentCount => Interlocked.Read(ref currentCount);

    /// <summary>Gets the most output arrays held at one time since the last reset.</summary>
    public static long PeakCount => Interlocked.Read(ref peakCount);

    /// <summary>Gets the bytes of all outputs that were held since the last reset.</summary>
    public static long TotalBytes => Interlocked.Read(ref totalBytes);

    /// <summary>Gets the number of output arrays that were held since the last reset.</summary>
    public static long TotalCount => Interlocked.Read(ref totalCount);

    /// <summary>Sets every counter to zero.</summary>
    public static void Reset()
    {
        Interlocked.Exchange(ref currentBytes, 0);
        Interlocked.Exchange(ref peakBytes, 0);
        Interlocked.Exchange(ref currentCount, 0);
        Interlocked.Exchange(ref peakCount, 0);
        Interlocked.Exchange(ref totalBytes, 0);
        Interlocked.Exchange(ref totalCount, 0);
    }

    internal static void Enter(IReadOnlyList<RenderOutput> outputs, out int count, out long bytes)
    {
        count = 0;
        bytes = 0;
        for (int i = 0; i < outputs.Count; i++)
        {
            byte[] data = outputs[i].Data;
            bool shared = false;
            for (int j = 0; j < i && !shared; j++) shared = ReferenceEquals(outputs[j].Data, data);   // aliased roles are one buffer
            if (shared) continue;
            count++;
            bytes += data.Length;
        }

        Raise(ref peakBytes, Interlocked.Add(ref currentBytes, bytes));
        Raise(ref peakCount, Interlocked.Add(ref currentCount, count));
        Interlocked.Add(ref totalBytes, bytes);
        Interlocked.Add(ref totalCount, count);
    }

    internal static void Exit(int count, long bytes)
    {
        Interlocked.Add(ref currentBytes, -bytes);
        Interlocked.Add(ref currentCount, -count);
    }

    private static void Raise(ref long peak, long value)
    {
        long seen = Interlocked.Read(ref peak);
        while (value > seen && Interlocked.CompareExchange(ref peak, value, seen) is var before && before != seen) seen = before;
    }
}
