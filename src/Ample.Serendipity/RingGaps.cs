using System.Diagnostics;
using System.Globalization;
using System.IO;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity;

/// <summary>
/// Says in a log when a part of the live sound was not there in time: a line with the time, the block, what its ring held and what was asked. The clock of the window asks; the thread
/// that plays only counts. One line per block per second at most, with the number of gaps since the line before.
/// </summary>
public sealed class RingGaps
{
    private static readonly TimeSpan Between = TimeSpan.FromSeconds(1);
    private readonly Dictionary<string, DateTime> told = new(StringComparer.Ordinal);
    private readonly Dictionary<long, long> seen = [];   // the gaps that were told, by ring

    /// <summary>Gets whether a gap waits for its line, because its block had one less than a second ago.</summary>
    public bool Waits { get; private set; }

    /// <summary>The state of a ring now.</summary>
    /// <param name="ring">The ring.</param>
    /// <returns>Its row.</returns>
    internal static RingGapRow RowOf(FuseBranch ring)
    {
        long gaps = ring.Underruns;   // before the numbers: the thread that plays writes those first and counts then
        (int had, int asked, long at) = ring.LastGap;
        double ms = 1000.0 / Math.Max(1, ring.Voice.Input.SampleRate);
        DateTime when = gaps > 0 ? DateTime.Now - Stopwatch.GetElapsedTime(at) : default;
        return new RingGapRow(ring.Id, ring.Block, gaps, ring.Interactive, ring.CapacityFrames * ms, had * ms, asked * ms, when);
    }

    /// <summary>Looks at the rings and gives the lines for what came since the last look.</summary>
    /// <param name="gone">The rings that went since the last look, as they were then (read before <paramref name="rings"/>): their gaps do not wait.</param>
    /// <param name="rings">The rings that play now.</param>
    /// <param name="now">The time.</param>
    /// <param name="outputMs">The latency of the output.</param>
    /// <param name="last">Whether nobody looks again soon (Stop): nothing waits.</param>
    /// <returns>The lines; none when nothing was late.</returns>
    public IReadOnlyList<string> Look(IReadOnlyList<RingGapRow> gone, IReadOnlyList<RingGapRow> rings, DateTime now, double outputMs, bool last = false)
    {
        ArgumentNullException.ThrowIfNull(gone);
        ArgumentNullException.ThrowIfNull(rings);
        List<string> lines = [];
        Waits = false;
        foreach (RingGapRow r in gone)
        {
            Tell(r, now, outputMs, lines, waits: false);
            seen.Remove(r.Ring);
        }

        foreach (RingGapRow r in rings) Tell(r, now, outputMs, lines, waits: !last);
        return lines;
    }

    private void Tell(RingGapRow r, DateTime now, double outputMs, List<string> lines, bool waits)
    {
        long gaps = r.Gaps - seen.GetValueOrDefault(r.Ring);
        if (gaps <= 0) return;
        if (waits && told.TryGetValue(r.Block, out DateTime before) && now >= before && now - before < Between)
        {
            Waits = true;
            return;
        }

        told[r.Block] = now;
        seen[r.Ring] = r.Gaps;
        string count = gaps == 1 ? "1 gap" : string.Create(CultureInfo.InvariantCulture, $"{gaps} gaps");
        string what = string.Create(CultureInfo.InvariantCulture, $"{(r.Short ? "short" : "long")} ring of {r.DepthMs:0} ms, held {r.HadMs:0.0} of {r.AskedMs:0.0} ms asked");
        lines.Add(string.Create(CultureInfo.InvariantCulture, $"{r.When:yyyy-MM-ddTHH:mm:ss.fff} {r.Block}: {count}, {what}, output {outputMs:0} ms"));
    }
}

/// <summary>One ring as <see cref="RingGaps"/> looks at it.</summary>
/// <param name="Ring">The number of the ring: two rings can have one block.</param>
/// <param name="Block">Its block.</param>
/// <param name="Gaps">How often it was empty so far.</param>
/// <param name="Short">Whether it is a short ring now.</param>
/// <param name="DepthMs">Its depth.</param>
/// <param name="HadMs">What it had at the last gap.</param>
/// <param name="AskedMs">What was asked then.</param>
/// <param name="When">When that was.</param>
public readonly record struct RingGapRow(long Ring, string Block, long Gaps, bool Short, double DepthMs, double HadMs, double AskedMs, DateTime When);

/// <summary>The file of <see cref="RingGaps"/>: written off the thread of the window, and begun again when it is large (the one before it is kept).</summary>
/// <param name="path">The file.</param>
/// <param name="most">The size at which a new one begins, in bytes.</param>
public sealed class RingGapFile(string path, long most = 1_000_000)
{
    private readonly Lock gate = new();
    private Task writes = Task.CompletedTask;

    /// <summary>Adds lines, in the order they are given.</summary>
    /// <param name="lines">The lines.</param>
    /// <returns>When they are written, or could not be.</returns>
    public Task Add(IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        if (lines.Count == 0) return Task.CompletedTask;
        lock (gate) return writes = writes.ContinueWith(_ => Write(lines), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }

    private void Write(IReadOnlyList<string> lines)
    {
        try
        {
            FileInfo there = new(path);
            if (there.Exists && there.Length > most) there.MoveTo(Path.ChangeExtension(path, ".old.log"), overwrite: true);
            File.AppendAllLines(path, lines);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // a log that cannot be written stops nothing
        }
    }
}
