using System.Diagnostics;

namespace Ample.Serendipity.Playback;

/// <summary>What the audio thread measured since the last reading.</summary>
/// <param name="Load">The time the renders took as a share of the time their buffers play (0.25: a quarter of the budget), over the readings window.</param>
/// <param name="Peak">The highest share of one render in the window.</param>
/// <param name="Dropouts">The dropouts since the output opened or was reset.</param>
public readonly record struct AudioLoadReading(double Load, double Peak, int Dropouts);

/// <summary>
/// How busy the audio output is. The audio thread calls <see cref="Record"/> once per buffer with two <see cref="Stopwatch"/> stamps; it only adds to fields
/// (no lock, no wait, no allocation). The UI takes a <see cref="Read"/> on a timer, which empties the window.
/// <para>
/// A window is one of two slots. A fill adds its render time, its budget and its peak to the slot that is open when it starts, so the three always belong to
/// the same fills. A reading opens the other slot and then waits (on the UI thread, never on the audio thread) until no fill is still adding to the slot it
/// closed, but only for a few spins: when the audio thread was stopped in the middle of a fill, the reading shows the last one again and reads that slot whole at
/// the next tick. It never reads the render time of a fill without its budget, and the UI never waits on the audio thread.
/// </para>
/// <para>
/// Load: the render time of the buffers in the window divided by the time those buffers play (frames / rate). A dropout: the time from the end of one fill to the
/// end of the next is longer than the latency of the output. After a fill the device holds at most the latency in its queue, so it ran dry before the next fill
/// landed. The latency is the one asked of the device; shared mode may round the buffer up, so a gap just past the latency can be counted although the larger
/// buffer still held sound.
/// </para>
/// </summary>
public sealed class AudioLoad
{
    private readonly Slot[] windows = [new(), new()];
    private const int SpinLimit = 64;   // how long a reading waits for a fill still adding (spins without a sleep; well under a millisecond)
    private readonly Lock readGate = new();   // one reading at a time (the UI side only)
    private int open;   // the slot fills add to (0 or 1)
    private int pending = -1;   // a closed slot a fill was still adding to at the last reading (-1: none); read at the next tick
    private AudioLoadReading last;   // the last coherent reading, shown again while a slot is pending
    private long lastEnd;   // the stamp of the end of the last fill (0: none since the reset)
    private long latencyTicks = Stopwatch.Frequency * StudioAudioOutput.DefaultLatencyMs / 1000;
    private int dropouts;

    /// <summary>Gets or sets a step a test runs inside <see cref="Read"/>, after the other slot opened and before the wait for fills still adding.</summary>
    internal Action? AfterSwitchForTests { get; set; }

    /// <summary>Gets or sets a step a test runs inside <see cref="Record"/>, between adding the render time and adding the budget.</summary>
    internal Action? BetweenAddsForTests { get; set; }

    /// <summary>Gets the dropouts since the last reset, without taking a reading.</summary>
    public int Dropouts => Volatile.Read(ref dropouts);

    /// <summary>
    /// Gets or sets the sound that waits in an output with small buffers (live playing, plan M25), in milliseconds; 0 for the normal output. While it is set, a reset
    /// measures the dropouts against it and not against the latency of plain playback.
    /// </summary>
    public double QueueMs
    {
        get => Volatile.Read(ref queueMs);
        set => Volatile.Write(ref queueMs, double.IsFinite(value) ? Math.Max(0, value) : 0);
    }

    private double queueMs;
    private long since;

    /// <summary>Gets when the count of dropouts started, or null before the first reset.</summary>
    public DateTimeOffset? Since => Interlocked.Read(ref since) is > 0 and var ticks ? new DateTimeOffset(ticks, TimeSpan.Zero) : null;

    /// <summary>Starts again: no dropouts, no last fill, an empty window (the output opened, or play started).</summary>
    /// <param name="latencyMs">The latency of the output in milliseconds.</param>
    public void Reset(int latencyMs)
    {
        double waits = QueueMs > 0 ? QueueMs : Math.Max(1, latencyMs);
        Interlocked.Exchange(ref latencyTicks, (long)(Stopwatch.Frequency * waits / 1000));
        Interlocked.Exchange(ref lastEnd, 0);
        foreach (Slot w in windows) w.Clear();
        lock (readGate)
        {
            pending = -1;
            last = default;
        }

        Interlocked.Exchange(ref dropouts, 0);
        Interlocked.Exchange(ref since, DateTimeOffset.UtcNow.UtcTicks);
    }

    /// <summary>Counts one fill of the device (the audio thread).</summary>
    /// <param name="start">The <see cref="Stopwatch.GetTimestamp"/> before the render.</param>
    /// <param name="end">The stamp after it.</param>
    /// <param name="frames">The frames of the buffer.</param>
    /// <param name="sampleRate">The rate of the mix.</param>
    public void Record(long start, long end, int frames, int sampleRate)
    {
        if (frames <= 0 || sampleRate <= 0) return;
        long render = Math.Max(0, end - start), budget = Math.Max(1, frames * Stopwatch.Frequency / sampleRate);
        Slot w;
        while (true)
        {
            // count in on the slot that is open, then look again: a reading that switched before the count is seen here, or it sees the count (both full fences)
            w = windows[Volatile.Read(ref open)];
            Interlocked.Increment(ref w.Adding);
            if (ReferenceEquals(w, windows[Volatile.Read(ref open)])) break;
            Interlocked.Decrement(ref w.Adding);   // the slot closed in between: nothing was added, take the open one
        }

        Interlocked.Add(ref w.RenderTicks, render);
        BetweenAddsForTests?.Invoke();
        Interlocked.Add(ref w.BudgetTicks, budget);
        long share = render * 1000 / budget, seen = Volatile.Read(ref w.PeakPermille);
        while (share > seen)
        {
            long was = Interlocked.CompareExchange(ref w.PeakPermille, share, seen);
            if (was == seen) break;
            seen = was;
        }

        Interlocked.Decrement(ref w.Adding);
        long previous = Interlocked.Exchange(ref lastEnd, end);
        if (previous != 0 && end - previous > Volatile.Read(ref latencyTicks)) Interlocked.Increment(ref dropouts);
    }

    /// <summary>Takes what was measured since the last reading and starts a new window (the UI timer).</summary>
    /// <returns>The reading; a load of 0 when no buffer was filled.</returns>
    public AudioLoadReading Read()
    {
        lock (readGate) return ReadLocked();
    }

    private AudioLoadReading ReadLocked()
    {
        int closed = pending;
        if (closed < 0)
        {
            closed = Volatile.Read(ref open);
            Interlocked.Exchange(ref open, 1 - closed);   // a full fence, before the count of fills still adding is read
            AfterSwitchForTests?.Invoke();
        }

        Slot w = windows[closed];
        SpinWait spin = default;
        for (int i = 0; i < SpinLimit && Volatile.Read(ref w.Adding) != 0; i++) spin.SpinOnce(-1);   // a fill ends its adds in a few instructions
        if (Volatile.Read(ref w.Adding) != 0)
        {
            // the audio thread was stopped in the middle of a fill: the UI does not wait for it; the slot is read whole at the next tick
            pending = closed;
            return last with { Dropouts = Volatile.Read(ref dropouts) };
        }

        pending = -1;
        long render = Interlocked.Exchange(ref w.RenderTicks, 0), budget = Interlocked.Exchange(ref w.BudgetTicks, 0);
        long peak = Interlocked.Exchange(ref w.PeakPermille, 0);
        last = new AudioLoadReading(budget > 0 ? (double)render / budget : 0, peak / 1000.0, Volatile.Read(ref dropouts));
        return last;
    }

    // what the fills of one window added
    private sealed class Slot
    {
        public long RenderTicks;   // the render time in the window
        public long BudgetTicks;   // the play time of the buffers in the window
        public long PeakPermille;   // the highest render share of one buffer in the window, in thousandths
        public int Adding;   // fills between counting in on this slot and the end of their adds

        public void Clear()
        {
            Interlocked.Exchange(ref RenderTicks, 0);
            Interlocked.Exchange(ref BudgetTicks, 0);
            Interlocked.Exchange(ref PeakPermille, 0);
        }
    }
}
