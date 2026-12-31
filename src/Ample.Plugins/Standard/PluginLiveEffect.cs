using System.Globalization;
using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Plugins.Standard;

/// <summary>Why a plugin effect plays its take instead of live. One place for the words, for the desktop, the web and the server.</summary>
public static class PluginEffectLiveRules
{
    /// <summary>The reason a plugin effect cannot play live, or null when it can.</summary>
    /// <param name="installed">Whether the plugin is installed and approved on this machine.</param>
    /// <param name="pluginId">The plugin the block names.</param>
    /// <param name="latencyFrames">The latency the effect adds (the plugin's own plus the live buffer).</param>
    /// <param name="budgetFrames">The most look-ahead the chain can hide.</param>
    /// <param name="sampleRate">The rate, for the milliseconds in the text.</param>
    /// <returns>The reason, or null.</returns>
    public static string? Refusal(bool installed, string pluginId, int latencyFrames, int budgetFrames, int sampleRate)
    {
        if (!installed) return $"the plugin {pluginId} is not installed, its take plays";
        if (latencyFrames <= budgetFrames) return null;
        int ms = (int)Math.Round(1000.0 * (latencyFrames - budgetFrames) / Math.Max(1, sampleRate));
        return string.Create(CultureInfo.InvariantCulture, $"latency {ms} ms over the budget, its take plays");
    }

    /// <summary>
    /// Why a link that reads an extra output of a plugin effect plays the take, or null when the output can be live. The plugin must have that output; it is known once
    /// the plugin of the block runs (a twin was made for it), so with no session yet the answer is null and the twin decides.
    /// </summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="block">The block name.</param>
    /// <param name="output">The output the link reads (audio, or out2 to out5).</param>
    /// <returns>The reason, or null.</returns>
    public static string? AuxRefusal(string projectRoot, string block, string output)
    {
        if (PluginLiveEffect.BusOf(output) is not { } bus)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{block} reads {output}, which a plugin does not have: it plays from its take.");
        }

        if (bus == 0 || PluginLiveSessions.FindFor(projectRoot, block) is not { } session || session.AuxBuses >= bus) return null;
        return string.Create(
            CultureInfo.InvariantCulture, $"{block} reads {output}, but the plugin has {session.AuxBuses + 1} output bus(es): it plays from its take.");
    }
}

/// <summary>
/// The rings and the pump of a plugin effect. It is apart from <see cref="PluginLiveEffect"/> so that the thread holds only this object: when the chain drops the
/// effect (nothing ends a twin there) the finalizer of the effect stops the thread.
/// </summary>
internal sealed class PluginLiveEffectCore : IDisposable, IPluginCounts
{
    private const int RingFrames = 1 << 16;
    private const int LapSlots = 16;   // the laps a reader may be behind the driver and still be found
    /// <summary>The frames over which the output moves from the plugin to the delayed input (and back) when the plugin stops or starts again: 5 ms at 44.1 kHz.</summary>
    internal const int CrossfadeFrames = 220;

    private readonly PluginRestartSchedule schedule;
    private readonly float[] inRing = new float[RingFrames * 2];
    private readonly float[] keyRing = new float[RingFrames * 2];
    private readonly float[] outRing = new float[RingFrames * 2];
    private readonly float[]?[] auxRing = new float[]?[PluginProcess.MaxAux];   // out2 to out5, made at the first block that has them; same index as outRing
    private readonly long[] stampIndex = new long[RingFrames / PluginLiveEffect.Block];   // per block of the rings: the first frame index it holds
    private readonly long[] stampPlace = new long[RingFrames / PluginLiveEffect.Block];   // and the take frame that frame stands for
    private readonly int[] stampSeq = new int[RingFrames / PluginLiveEffect.Block];   // odd while the pump writes the pair of that slot: a reader re-reads
    private readonly long[] lapIndex = new long[LapSlots];   // per loop: the input frame index where its lap starts
    private readonly long[] lapPlace = new long[LapSlots];   // and the take frame that index stands for
    private int laps;   // how many times the take looped since the last reset: the number of the lap in progress
    private readonly ManualResetEventSlim wake = new(false);
    private readonly CancellationTokenSource stop = new();
    private readonly Thread pump;
    private readonly int jitterFrames;
    private long pushed;
    private long produced;
    private int generation;
    private int underruns;
    private int bypass;
    private int failed;
    private float fade;   // the audio thread only: 0 plays the plugin, 1 plays the delayed input
    private string? message;
    private int restarts;
    private int disposed;
    private int handleVotes;
    private int waitTurns;
    private int misses;

    private readonly PluginTimeline? timeline;
    private long place;
    private Retune? retunes;   // new values that wait for the pump, the newest first

    public PluginLiveEffectCore(PluginLiveSession session, int jitterFrames, TimeProvider? clock = null, PluginTimeline? timeline = null)
    {
        Session = session;
        this.timeline = timeline;
        this.jitterFrames = jitterFrames;
        schedule = new PluginRestartSchedule(clock);
        schedule.Started();
        PluginLiveCounts.Add(session.Key.Block, this);
        pump = new Thread(PumpGuarded) { IsBackground = true, Name = "plugin effect " + session.Key.Block };
        pump.Start();
    }

    public PluginLiveSession Session { get; }

    public int LatencyFrames => Session.Latency + jitterFrames;

    public bool Bypass
    {
        get => Volatile.Read(ref bypass) != 0;
        set => Volatile.Write(ref bypass, value ? 1 : 0);
    }

    public bool Stopped => stop.IsCancellationRequested;

    /// <inheritdoc/>
    public bool Ended => Stopped || Volatile.Read(ref disposed) != 0;

    /// <inheritdoc/>
    public PluginLiveCount CountsOf(string block) => new(block, Underruns, Restarts, Misses, Session.Changes.Dropped);

    public long Produced => Volatile.Read(ref produced);

    public int Underruns => Volatile.Read(ref underruns);

    /// <summary>Gets how many frames a reader of a bus found no matching frame for (a seek, an overrun): they were silence.</summary>
    public int Misses => Volatile.Read(ref misses);

    /// <summary>Gets the frames the output is read behind the input (the look-ahead of the live buffer).</summary>
    internal int JitterFrames => jitterFrames;

    public bool Failed => Volatile.Read(ref failed) != 0;

    /// <summary>Gets whether the source and the event were let go (the pump has ended and Dispose ran).</summary>
    internal bool HandlesReleased => Volatile.Read(ref handleVotes) >= 2;

    /// <summary>Gets the one line that says why the plugin stopped ("plugin stopped: ..."), or null while it runs.</summary>
    public string? Message => Volatile.Read(ref message);

    /// <summary>Gets how many times the plugin was started again.</summary>
    public int Restarts => Volatile.Read(ref restarts);

    /// <summary>Gets how many restarts were planned since the pauses last started from the beginning (a test seam: a test waits for the plan, not for a sleep).</summary>
    internal int Planned => schedule.Attempts;

    /// <summary>Gets how many times the pump looked at the clock while the plugin was stopped (a test seam: a test waits for turns, not for time).</summary>
    internal int WaitTurns => Volatile.Read(ref waitTurns);

    /// <summary>Sets the take frame the effect's first frame after the next <see cref="Reset"/> stands for.</summary>
    /// <param name="takeFrame">The take frame.</param>
    public void SetPlace(long takeFrame) => Volatile.Write(ref place, Math.Max(0, takeFrame));

    /// <summary>Tells the core that the take looped: the frames pushed from now on are those from <paramref name="takeFrame"/> on (the ring is not reset).</summary>
    /// <param name="takeFrame">The take frame the next lap starts at.</param>
    public void Wrapped(long takeFrame)
    {
        long at = Volatile.Read(ref pushed);
        // the start of the new lap, kept by its number: a reader that is a lap behind reads from the anchor of its own lap
        int lap = Volatile.Read(ref laps) + 1;
        Volatile.Write(ref lapPlace[lap % LapSlots], Math.Max(0, takeFrame));
        Volatile.Write(ref lapIndex[lap % LapSlots], at);
        Volatile.Write(ref laps, lap);
    }

    /// <summary>Gets how many times the take looped since the last reset (the number of the lap in progress).</summary>
    internal int Laps => Volatile.Read(ref laps);

    /// <summary>Gets the take frame the block that starts at <paramref name="processed"/> frames of the twin's own count stands for.</summary>
    /// <param name="processed">The frames made since the last reset.</param>
    /// <returns>The take frame, after a loop counted from the start of the lap.</returns>
    internal long PlaceOf(long processed)
    {
        // the newest lap that had started at that frame: the pump runs behind the input, so after the second loop a block can still belong to the lap before the newest
        int current = Volatile.Read(ref laps);
        for (int lap = current; lap > 0 && current - lap < LapSlots; lap--)
        {
            long from = Volatile.Read(ref lapIndex[lap % LapSlots]);
            if (processed >= from) return Volatile.Read(ref lapPlace[lap % LapSlots]) + (processed - from);
        }

        return Volatile.Read(ref place) + processed;
    }

    public void Reset()
    {
        Volatile.Write(ref laps, 0);
        // a seek or a stop: what is in the rings belongs to another place. The pump sees the new generation, starts again from frame 0 and tells the plugin
        // (which clears what rings).
        Interlocked.Increment(ref generation);
        Volatile.Write(ref pushed, 0);
        Volatile.Write(ref produced, 0);
        wake.Set();
    }

    /// <summary>A twin gets the values of a newer one. The audio thread calls it: it takes no lock, and the pump sends what differs before its next block.</summary>
    /// <param name="mine">The values of the twin, by the key of the plugin.</param>
    /// <param name="fresh">Those of the newer one. Only the values are held here, never a twin: one that is dropped has to be finalized.</param>
    public void Retuned(Dictionary<string, double> mine, Dictionary<string, double> fresh)
    {
        Retune made = new(mine, fresh, PluginLiveSession.NextPlace());
        Retune? had;
        do
        {
            had = Volatile.Read(ref retunes);
            made.Before = Without(had, mine);
        }
        while (Interlocked.CompareExchange(ref retunes, made, had) != had);
    }

    /// <summary>Gets how many sets of new values wait for the pump (a test seam).</summary>
    internal int WaitingRetunes
    {
        get
        {
            int count = 0;
            for (Retune? at = Volatile.Read(ref retunes); at is not null; at = at.Before) count++;
            return count;
        }
    }

    // the newest values of a twin are all of its values, so older ones of it that still wait are of no use. No item is changed: another thread may read them
    private static Retune? Without(Retune? at, Dictionary<string, double> mine)
    {
        if (at is null || ReferenceEquals(at.Mine, mine)) return at?.Before;
        Retune? rest = Without(at.Before, mine);
        return ReferenceEquals(rest, at.Before) ? at : new Retune(at.Mine, at.Fresh, at.Place) { Before = rest };
    }

    // the pump: the oldest first, each at the place in the order it was given at, so a newer turn in the window and a newer state stay
    private void SendRetunes()
    {
        if (Volatile.Read(ref retunes) is null) return;
        Stack<Retune> waiting = new();
        for (Retune? at = Interlocked.Exchange(ref retunes, null); at is not null; at = at.Before) waiting.Push(at);
        foreach (Retune one in waiting)
        {
            KeyValuePair<string, double>[] next;
            lock (one.Fresh) next = [.. one.Fresh];
            foreach ((string key, double value) in next)
            {
                bool same;
                lock (one.Mine)
                {
                    same = one.Mine.TryGetValue(key, out double was) && was == value;
                    one.Mine[key] = value;
                }

                // refused only when a newer turn or state came: that one stays, and the next edit of something else does not bring this one back
                if (!same) Session.SetEarlier(key, value, one.Place);
            }
        }
    }

    private sealed class Retune(Dictionary<string, double> mine, Dictionary<string, double> fresh, long place)
    {
        public Dictionary<string, double> Mine => mine;

        public Dictionary<string, double> Fresh => fresh;

        public long Place => place;

        public Retune? Before { get; set; }
    }

    /// <summary>Asks the pump to end (no wait: the finalizer thread calls it too).</summary>
    public void Stop()
    {
        if (Volatile.Read(ref disposed) != 0) return;   // after Dispose the source and the event are gone: nothing to end
        try
        {
            stop.Cancel();
            wake.Set();
        }
        catch (ObjectDisposedException)
        {
            // a Dispose on another thread won the race: the pump is already ending
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        stop.Cancel();
        wake.Set();
        pump.Join(2000);
        // a pump that is still inside a call of a hung plugin owns the source and the event until it ends: it releases them when it leaves (the second of the two to arrive)
        ReleaseHandles();
    }

    // the source and the event go when both the pump and Dispose are done with them
    private void ReleaseHandles()
    {
        if (Interlocked.Increment(ref handleVotes) != 2) return;
        stop.Dispose();
        wake.Dispose();
    }

    // the input goes into the rings (the driver only); gives the index of its first frame
    private long Push(ReadOnlySpan<float> io, ReadOnlySpan<float> key, int frames)
    {
        long start = Volatile.Read(ref pushed);
        for (int i = 0; i < frames; i++)
        {
            int at = (int)((start + i) % RingFrames) * 2;
            inRing[at] = io[i * 2];
            inRing[at + 1] = io[(i * 2) + 1];
            keyRing[at] = key.Length > i * 2 ? key[i * 2] : 0;
            keyRing[at + 1] = key.Length > (i * 2) + 1 ? key[(i * 2) + 1] : 0;
        }

        Volatile.Write(ref pushed, start + frames);
        return start;
    }

    /// <summary>The driver of an extra output: pushes the input like <see cref="Move"/> and reads the bus at the same place.</summary>
    /// <param name="io">The input in, the bus out (interleaved stereo).</param>
    /// <param name="key">The key, or empty.</param>
    /// <param name="frames">The frames.</param>
    /// <param name="bus">1 for out2 to 4 for out5 (0 is the main output).</param>
    public void MoveBus(Span<float> io, ReadOnlySpan<float> key, int frames, int bus)
    {
        long start = Push(io, key, frames);
        wake.Set();
        ReadBus(io, frames, bus, start);
    }

    /// <summary>A reader of a bus: never pushes input and never wakes the pump; reads the bus at the frames that stand for <paramref name="takeFrame"/>.</summary>
    /// <param name="io">Receives the bus (interleaved stereo).</param>
    /// <param name="frames">The frames.</param>
    /// <param name="bus">0 for the main output, 1 for out2 to 4 for out5.</param>
    /// <param name="takeFrame">The take frame of the first frame of the block (as the driver's input), or negative when unknown.</param>
    /// <param name="lap">How many times the reader's own chain has gone round the loop point: the lap it reads (a lap behind the driver reads the anchor of its own lap).</param>
    public void ReadAt(Span<float> io, int frames, int bus, long takeFrame, int lap = int.MaxValue)
    {
        if (takeFrame < 0 || !TryIndexOf(takeFrame, out long start, lap))
        {
            io[..(frames * 2)].Clear();
            Interlocked.Add(ref misses, frames);
            return;
        }

        ReadBus(io, frames, bus, start);
    }

    /// <summary>Gets the index in the rings of the input frame that stands for a take frame, checked against the stamps of the processed blocks.</summary>
    /// <param name="takeFrame">The take frame.</param>
    /// <param name="index">The index.</param>
    /// <param name="lap">The lap to read (clamped to the lap in progress); a reader that does not know passes the largest value.</param>
    /// <returns>False when no processed block matches (a seek, a lap too far back, an overrun).</returns>
    internal bool TryIndexOf(long takeFrame, out long index, int lap = int.MaxValue)
    {
        // the stamps of the blocks are the truth: whatever these reads give (they are separate and may mix two laps), a position counts only when a stamp agrees
        int current = Volatile.Read(ref laps);
        int want = Math.Min(Math.Max(lap, 0), current);
        if (current - want < LapSlots && TryLap(takeFrame, want, out index)) return true;
        // the driver changed hands or the reader's own count is off: the lap in progress still answers when its stamp agrees
        if (want != current && TryLap(takeFrame, current, out index)) return true;
        index = 0;
        return false;
    }

    private bool TryLap(long takeFrame, int lap, out long index)
    {
        long from = lap == 0 ? 0 : Volatile.Read(ref lapIndex[lap % LapSlots]);
        long place0 = lap == 0 ? Volatile.Read(ref place) : Volatile.Read(ref lapPlace[lap % LapSlots]);
        index = 0;
        if (takeFrame < place0) return false;
        long candidate = from + (takeFrame - place0);
        long read = candidate - jitterFrames;
        if (read < 0)
        {
            index = candidate;   // before the first processed frame: nothing to verify, the read is silence anyway
            return true;
        }

        if (!Stamped(read, takeFrame - jitterFrames)) return false;
        index = candidate;
        return true;
    }

    /// <summary>A test seam, null in production: called with the slot between the reads of a stamp and the second read of its number.</summary>
    internal Action<int>? StampTestHook;

    // the pump's write of one stamp, in three steps so that a test can stop in the middle: open (number odd), write the pair, close (number even)
    internal void OpenStamp(int slot) => Interlocked.Increment(ref stampSeq[slot]);   // odd: a reader that sees it, or a changed number after its reads, tries again

    internal void CloseStamp(int slot) => Interlocked.Increment(ref stampSeq[slot]);

    internal void PublishStamp(long processed, long stampedPlace)
    {
        int slot = (int)(processed / PluginLiveEffect.Block % stampIndex.Length);
        OpenStamp(slot);
        Volatile.Write(ref stampPlace[slot], stampedPlace);
        Volatile.Write(ref stampIndex[slot], processed);
        CloseStamp(slot);
    }

    // whether the block that holds ring index <paramref name="read"/> was made, is still in the ring and stands for take frame <paramref name="expected"/> there
    private bool Stamped(long read, long expected)
    {
        long have = Volatile.Read(ref produced);
        if (read >= have || read <= have - RingFrames) return false;
        int slot = (int)(read / PluginLiveEffect.Block % stampIndex.Length);
        long from = read / PluginLiveEffect.Block * PluginLiveEffect.Block;
        int before = Volatile.Read(ref stampSeq[slot]);
        if ((before & 1) != 0) return false;   // the pump is writing this slot
        long stampedFrom = Volatile.Read(ref stampIndex[slot]), stampedPlace = Volatile.Read(ref stampPlace[slot]);
        StampTestHook?.Invoke(slot);
        Interlocked.MemoryBarrier();
        if (Volatile.Read(ref stampSeq[slot]) != before) return false;   // the pump reused the slot between the two reads
        return stampedFrom == from && stampedPlace + (read - from) == expected;
    }

    // a bus at the frames start - jitter on: the main output reads outRing (a bypassed or stopped plugin: the delayed input), an extra output reads its ring
    // (a bypassed or stopped plugin: silence)
    private void ReadBus(Span<float> io, int frames, int bus, long start)
    {
        float[]? ring = bus == 0 ? outRing : Volatile.Read(ref auxRing[bus - 1]);
        bool plain = !Bypass && !Failed;
        long have = Volatile.Read(ref produced);
        int latency = LatencyFrames;
        for (int i = 0; i < frames; i++)
        {
            float left = 0, right = 0;
            if (bus == 0 && !plain)
            {
                long dry = start + i - latency;
                if (dry >= 0)
                {
                    int dryAt = (int)(dry % RingFrames) * 2;
                    left = inRing[dryAt];
                    right = inRing[dryAt + 1];
                }
            }
            else if (plain && ring is not null)
            {
                long index = start + i - jitterFrames;
                if (index >= 0 && index < have && index > have - RingFrames)
                {
                    int at = (int)(index % RingFrames) * 2;
                    left = ring[at];
                    right = ring[at + 1];
                }
                else if (index >= 0)
                {
                    Interlocked.Increment(ref misses);
                }
            }

            io[i * 2] = left;
            io[(i * 2) + 1] = right;
        }
    }

    // the audio thread: copy the input in, copy what the plugin made earlier out; never wait
    public void Move(Span<float> io, ReadOnlySpan<float> key, int frames)
    {
        long start = Push(io, key, frames);
        bool bypassed = Bypass;
        bool stopped = Failed;
        long have = Volatile.Read(ref produced);
        int latency = LatencyFrames;
        for (int i = 0; i < frames; i++)
        {
            // a plugin that stops (or comes back) is crossfaded with the delayed input over a few milliseconds, never switched at once
            if (stopped && fade < 1f) fade = Math.Min(1f, fade + (1f / CrossfadeFrames));
            else if (!stopped && fade > 0f) fade = Math.Max(0f, fade - (1f / CrossfadeFrames));
            bool delayedInput = bypassed || (stopped && fade >= 1f);
            if (!bypassed && fade > 0f && fade < 1f)
            {
                long plugged = start + i - jitterFrames, dryIndex = start + i - latency;
                int pluggedAt = (int)(plugged % RingFrames) * 2, dryAt = (int)(Math.Max(0, dryIndex) % RingFrames) * 2;
                bool hasPlug = plugged >= 0 && plugged < have, hasDry = dryIndex >= 0;
                io[i * 2] = ((hasPlug ? outRing[pluggedAt] : 0f) * (1f - fade)) + ((hasDry ? inRing[dryAt] : 0f) * fade);
                io[(i * 2) + 1] = ((hasPlug ? outRing[pluggedAt + 1] : 0f) * (1f - fade)) + ((hasDry ? inRing[dryAt + 1] : 0f) * fade);
                continue;
            }

            // the plugin's output of input frame x is at x + latency; the chain gives input LatencyFrames ahead, so the take frame now is start + i - jitter - latency
            long index = start + i - (delayedInput ? latency : jitterFrames);
            float left = 0, right = 0;
            if (index >= 0 && (delayedInput || index < have))
            {
                int at = (int)(index % RingFrames) * 2;
                float[] from = delayedInput ? inRing : outRing;
                left = from[at];
                right = from[at + 1];
            }
            else if (index >= 0)
            {
                Interlocked.Increment(ref underruns);
            }

            io[i * 2] = left;
            io[(i * 2) + 1] = right;
        }

        wake.Set();
    }

    // waits for the wake or the time; a stop cancels the wait without an exception on this thread (an unhandled one ends the process)
    private void Sleep(int milliseconds, CancellationToken token)
    {
        try
        {
            wake.Wait(milliseconds, token);
        }
        catch (OperationCanceledException)
        {
            // stopped: the loop sees the token
        }
    }

    // the thread: whatever goes wrong ends in a failed twin (the take or the delayed input plays), never in an exception that nobody catches (that ends the process)
    private void PumpGuarded()
    {
        try
        {
            Pump();
        }
        catch (Exception ex)
        {
            Fail(ex);
        }
        finally
        {
            ReleaseHandles();
        }
    }

    // the plugin stopped: the reason, a planned restart, the extra outputs silent, then the flag (a reader of the flag sees the rest)
    private void Fail(Exception ex)
    {
        if (stop.IsCancellationRequested) return;
        Volatile.Write(ref message, Session.Failure ?? ("plugin stopped: " + ex.Message));
        if (Session.CanRestart) schedule.Stopped();   // planned before the flag, so a reader of the flag sees a planned restart
        ClearAux();
        Volatile.Write(ref failed, 1);
    }

    private void Pump()
    {
        const int Block = PluginLiveEffect.Block;
        long processed = 0;
        int seen = Volatile.Read(ref generation);
        float[] input = new float[Block * 2], keyBlock = new float[Block * 2];
        CancellationToken token = stop.Token;
        while (!token.IsCancellationRequested)
        {
            try
            {
                RunBlocks(ref processed, ref seen, input, keyBlock, token);
                return;
            }
            catch (Exception ex)
            {
                // the known ones (the plugin ended, did not answer) and the unexpected ones alike: the twin is failed and plays its fallback
                if (token.IsCancellationRequested) return;
                Fail(ex);
            }

            // the plugin stopped: the block plays the delayed input; a new process is tried after a growing pause (never in a loop)
            if (!Session.CanRestart) return;
            while (!token.IsCancellationRequested)
            {
                bool again = false;
                bool due = schedule.Due;   // read once: a clock that moves between the reads must not count a pause that no start was tried in
                if (due)
                {
                    try
                    {
                        again = Session.TryRestartAsync(token).GetAwaiter().GetResult();
                    }
                    catch (Exception ex)
                    {
                        // a start that threw something unexpected counts as a start that did not work: the pause grows and the twin stays failed
                        if (token.IsCancellationRequested) return;
                        Volatile.Write(ref message, "plugin stopped: it did not start again: " + ex.Message);
                    }
                }

                if (again)
                {
                    long now = Volatile.Read(ref pushed);
                    processed = now / Block * Block;
                    seen = Volatile.Read(ref generation);
                    Array.Clear(outRing);
                    ClearAux();
                    Volatile.Write(ref produced, processed);
                    Volatile.Write(ref message, null);
                    Interlocked.Increment(ref restarts);
                    schedule.Started();
                    Volatile.Write(ref failed, 0);
                    break;
                }

                if (due) Volatile.Write(ref message, Session.Failure ?? Message);
                if (due) schedule.Stopped();
                Interlocked.Increment(ref waitTurns);
                Sleep(100, token);
            }
        }
    }

    // copies the extra outputs the session gave for the last block into their rings (made at the first block that has them); an output the plugin
    // did not send this time is zeros
    private void StoreAux(long processed, int block, IReadOnlyList<float[]> aux)
    {
        for (int bus = 0; bus < Math.Min(PluginProcess.MaxAux, Math.Max(aux.Count, Session.AuxBuses)); bus++)
        {
            float[] ring = auxRing[bus] ?? new float[RingFrames * 2];
            for (int i = 0; i < block; i++)
            {
                int at = (int)((processed + i) % RingFrames) * 2;
                bool has = bus < aux.Count && aux[bus].Length >= (i * 2) + 2;
                ring[at] = has ? aux[bus][i * 2] : 0f;
                ring[at + 1] = has ? aux[bus][(i * 2) + 1] : 0f;
            }

            if (auxRing[bus] is null) Volatile.Write(ref auxRing[bus], ring);
        }
    }

    // a stopped plugin gives zeros on every extra output, as the main ring is cleared when it starts again
    private void ClearAux()
    {
        foreach (float[]? ring in auxRing) if (ring is not null) Array.Clear(ring);
    }

    private void RunBlocks(ref long processed, ref int seen, float[] input, float[] keyBlock, CancellationToken token)
    {
        const int Block = PluginLiveEffect.Block;
        while (!token.IsCancellationRequested)
        {
            Sleep(20, token);
            wake.Reset();
            while (!token.IsCancellationRequested)
            {
                int now = Volatile.Read(ref generation);
                if (now != seen)
                {
                    seen = now;
                    processed = 0;
                    Session.ResetAsync(token).GetAwaiter().GetResult();
                }

                long have = Volatile.Read(ref pushed);
                if (have - processed > RingFrames / 2) processed = (have / Block * Block) - Block;   // far behind: what was overwritten is dropped (silent, counted)
                if (processed < 0 || have - processed < Block) break;
                for (int i = 0; i < Block; i++)
                {
                    int at = (int)((processed + i) % RingFrames) * 2;
                    input[i * 2] = inRing[at];
                    input[(i * 2) + 1] = inRing[at + 1];
                    keyBlock[i * 2] = keyRing[at];
                    keyBlock[(i * 2) + 1] = keyRing[at + 1];
                }

                SendRetunes();
                // the place in the song counts the frames since the pump started or was reset (the chain does not tell a twin where a seek went)
                JsonArray events = timeline is null ? [] : [timeline.At(PlaceOf(processed))];
                (float[] audio, IReadOnlyList<float[]> aux) = Session.ProcessWithAuxAsync(Block, events, input, keyBlock, token).GetAwaiter().GetResult();
                if (now != Volatile.Read(ref generation)) continue;   // a seek came while the block was made: it is not for the new place
                for (int i = 0; i < Block; i++)
                {
                    int at = (int)((processed + i) % RingFrames) * 2;
                    outRing[at] = audio[i * 2];
                    outRing[at + 1] = audio[(i * 2) + 1];
                }

                // the extra outputs of the same block go in the same step, at the same indexes, so each belongs to the same frame range as the main output
                StoreAux(processed, Block, aux);
                PublishStamp(processed, PlaceOf(processed));
                processed += Block;
                Volatile.Write(ref produced, processed);
            }
        }
    }
}

/// <summary>
/// The live twin of a plugin effect (stereo). The audio thread only copies: it puts the frames it is given into an input ring and returns what the plugin made a few blocks
/// ago from an output ring; a thread of its own sends blocks of the input (and the key) through the borrowed <see cref="PluginLiveSession"/>. The effect reports its delay
/// (the plugin's own latency plus the blocks of look-ahead) as <see cref="LatencyFrames"/>, so the chain runs the sound that far ahead and the output stays in time
/// with the take. When the plugin fails, or <see cref="Bypass"/> is set, the input comes out delayed by the same frames. It is an audition: the take is the truth.
/// </summary>
internal sealed class PluginLiveEffect : IFloatKeyedStreamingEffect, IRetunableEffect, ILiveParameters, ITailedEffect, IPlaceAwareEffect, IDisposable
{
    /// <summary>The frames of one block sent to the plugin.</summary>
    internal const int Block = 256;

    /// <summary>How many blocks the output may be late before the audio thread plays silence.</summary>
    internal const int JitterBlocks = 3;

    /// <summary>The blocks of a project in Safe mode: a long fixed buffer (8192 frames) that a late plugin rarely misses, as the fixed lead of the instrument twin.</summary>
    internal const int SafeJitterBlocks = 32;

    private const int Chunk = 4096;

    private readonly PluginLiveEffectCore core;
    private readonly PluginLiveEffectHub hub;
    private readonly long id;
    private readonly string output;
    private readonly int bus;
    private readonly bool floats;
    private readonly int jitterBlocks;
    private readonly int tailFrames;
    private readonly Dictionary<string, double> values;
    private readonly float[] scratch = new float[Chunk * 2];
    private readonly float[] keyScratch = new float[Chunk * 2];
    private int detached;
    private int readerLaps;   // a reader: how many times its own chain went round the loop point (the core counts the driver's)

    /// <summary>Initializes a new instance of the <see cref="PluginLiveEffect"/> class.</summary>
    /// <param name="session">The running plugin, borrowed (this effect never ends it).</param>
    /// <param name="floats">Whether the take of the block is a float take (ample 3): the floats are given as they are.</param>
    /// <param name="jitterBlocks">The blocks of look-ahead (<see cref="JitterBlocks"/>, or <see cref="SafeJitterBlocks"/> in Safe mode).</param>
    /// <param name="tailFrames">The tail the block asks for (its <c>tail</c> in frames); the plugin's own report counts too.</param>
    /// <param name="values">The values of the plugin's parameters this effect was made with, by id (for <see cref="TryRetune"/>).</param>
    /// <param name="clock">The clock of the restart pauses; null: the system clock.</param>
    /// <param name="timeline">The tempo and meter sent with every block (the position counts from the start of the twin), or null for none.</param>
    /// <param name="output">The output this twin gives: <c>audio</c> (the default) or <c>out2</c> to <c>out5</c>. Twins of one session and buffer share one core: the
    /// first one is the driver (it pushes the input), every other one only reads its output.</param>
    public PluginLiveEffect(
        PluginLiveSession session, bool floats, int jitterBlocks = JitterBlocks, int tailFrames = 0, IReadOnlyDictionary<string, double>? values = null,
        TimeProvider? clock = null, PluginTimeline? timeline = null, string output = "audio")
    {
        ArgumentNullException.ThrowIfNull(session);
        if (BusOf(output) is not { } named)
        {
            GC.SuppressFinalize(this);   // nothing is attached yet: the finalizer has nothing to leave
            throw new ArgumentOutOfRangeException(nameof(output), output, "A plugin has audio and out2 to out5.");
        }

        bus = named;
        this.output = output;
        this.floats = floats;
        this.jitterBlocks = jitterBlocks;
        this.tailFrames = tailFrames;
        this.values = values is null ? [] : new Dictionary<string, double>(values, StringComparer.Ordinal);
        hub = PluginLiveEffectHub.Attach(session, jitterBlocks * Block, clock, timeline, out id);
        core = hub.Core;
        session.HangAfter = PluginLiveSession.HangLimit(Block, 44100);
    }

    /// <summary>Finalizes an instance of the <see cref="PluginLiveEffect"/> class: nothing ends a twin the chain drops, so the thread is stopped here (with the last twin).</summary>
    ~PluginLiveEffect() => Detach(join: false);

    /// <summary>Gets the bus of an output name: 0 for <c>audio</c>, 1 for <c>out2</c> to 4 for <c>out5</c>.</summary>
    /// <param name="output">The output.</param>
    /// <returns>The bus, or null when the plugin has no such output.</returns>
    internal static int? BusOf(string output) => output switch
    {
        "audio" => 0,
        "out2" => 1,
        "out3" => 2,
        "out4" => 3,
        "out5" => 4,
        _ => null,
    };

    /// <summary>Gets the output this twin gives.</summary>
    internal string Output => output;

    /// <summary>Gets whether this twin pushes the input of the shared core (the others only read).</summary>
    internal bool IsDriver => hub.IsDriver(id);

    /// <summary>Gets how many frames a reader found no matching frame for (silence).</summary>
    internal int Misses => core.Misses;

    /// <summary>Gets whether the core let go of its source and event (a test seam: not while the pump is still inside the plugin).</summary>
    internal bool HandlesReleased => core.HandlesReleased;

    /// <summary>Gets whether the core of this twin was ended (a twin of another buffer on the same session replaced it).</summary>
    internal bool CoreEnded => core.Stopped;

    private void Detach(bool join)
    {
        if (Interlocked.Exchange(ref detached, 1) == 0) hub.Detach(id, join);
    }

    // one step of the chain: the driver pushes the input and reads its own bus behind it, a reader reads its bus at the take frame (never the plugin)
    private void Step(Span<float> io, ReadOnlySpan<float> key, int frames, long takeFrame)
    {
        if (hub.Drives(id, takeFrame))
        {
            // a key that ended is silence from there, as in the build (what is not given goes in as zeros)
            if (KeyFrames >= 0 && takeFrame >= 0) key = key[..(int)Math.Min(key.Length, Math.Max(0, KeyFrames - takeFrame) * 2)];
            if (bus == 0) core.Move(io, key, frames);
            else core.MoveBus(io, key, frames, bus);
        }
        else
        {
            core.ReadAt(io, frames, bus, takeFrame, Volatile.Read(ref readerLaps));
        }
    }

    // 16-bit steps in ints: through the floats of the plugin and back, rounded to the nearest step
    private void StepInts(Span<int> interleaved, ReadOnlySpan<int> key, int frames, long takeFrame)
    {
        for (int done = 0; done < frames; done += Chunk)
        {
            int n = Math.Min(Chunk, frames - done);
            Span<int> part = interleaved.Slice(done * 2, n * 2);
            for (int i = 0; i < n * 2; i++) scratch[i] = part[i] / 32768f;
            ReadOnlySpan<float> keyPart = default;
            if (key.Length >= (done + n) * 2)
            {
                for (int i = 0; i < n * 2; i++) keyScratch[i] = key[(done * 2) + i] / 32768f;
                keyPart = keyScratch.AsSpan(0, n * 2);
            }

            Step(scratch.AsSpan(0, n * 2), keyPart, n, takeFrame < 0 ? -1 : takeFrame + done);
            for (int i = 0; i < n * 2; i++) part[i] = (int)Math.Clamp(MathF.Round(scratch[i] * 32768f), -32768f, 32767f);
        }
    }

    /// <inheritdoc/>
    public string BlockType => "plugin-effect";

    /// <inheritdoc/>
    public bool Exact => false;

    /// <inheritdoc/>
    public int LatencyFrames => core.LatencyFrames;

    /// <inheritdoc/>
    public long KeyFrames { get; set; } = -1;

    /// <summary>Gets or sets whether the input passes by, delayed like the effect (the bypass of the block).</summary>
    public bool Bypass
    {
        get => core.Bypass;
        set => core.Bypass = value;
    }

    /// <summary>Gets the frames the effect keeps ringing after its input ended (the block's <c>tail</c> or what the plugin says): the chain keeps feeding silence that long.</summary>
    public int TailFrames => Math.Max(tailFrames, core.Session.Tail);

    /// <summary>Gets the session this effect plays through.</summary>
    internal PluginLiveSession Session => core.Session;

    /// <summary>Gets whether the pump was asked to end (a test seam: a twin made only to measure must be ended).</summary>
    internal bool Stopped => core.Stopped;

    /// <summary>Gets how many frames the pump has made so far (a test seam: a test waits for it instead of sleeping).</summary>
    internal long ProducedFrames => core.Produced;

    /// <summary>Gets how many times the output was not there in time (the block was silent).</summary>
    public int Underruns => core.Underruns;

    /// <summary>Gets a value indicating whether the plugin failed: the input comes out delayed and the block plays its take.</summary>
    public bool Failed => core.Failed;

    /// <summary>Gets the one line that says why the plugin stopped ("plugin stopped: ..."), or null while it runs.</summary>
    public string? Message => core.Message;

    /// <summary>Gets how many times the plugin was started again.</summary>
    public int Restarts => core.Restarts;

    /// <summary>Gets how many restarts were planned (a test seam).</summary>
    internal int Planned => core.Planned;

    /// <summary>Gets how many times the pump looked at the clock while the plugin was stopped (a test seam).</summary>
    internal int WaitTurns => core.WaitTurns;

    /// <summary>Gets how many sets of new values wait for the pump (a test seam).</summary>
    internal int WaitingRetunes => core.WaitingRetunes;

    /// <inheritdoc/>
    public bool GivesFloat => floats;

    /// <inheritdoc/>
    public bool TakesFloat(bool inputFloat) => floats;

    /// <inheritdoc/>
    public void Process(Span<int> interleaved, int frames) => StepInts(interleaved, default, frames, -1);

    /// <inheritdoc/>
    public void Process(Span<int> interleaved, ReadOnlySpan<int> key, int frames, long takeFrame) => StepInts(interleaved, key, frames, takeFrame);

    /// <inheritdoc/>
    public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame) => Step(interleaved, default, frames, takeFrame);

    /// <inheritdoc/>
    public void ProcessFloat(Span<float> interleaved, ReadOnlySpan<float> key, int frames, long takeFrame) => Step(interleaved, key, frames, takeFrame);

    // place, loop and seek belong to the driver: a reader follows through the frame stamps of the core and never resets it (it takes over only when no driver is left)
    /// <inheritdoc/>
    public void SetPlace(long takeFrame)
    {
        if (hub.Drives(id, -1)) core.SetPlace(takeFrame);
        else Volatile.Write(ref readerLaps, 0);
    }

    /// <inheritdoc/>
    public void Wrapped(long takeFrame)
    {
        if (hub.Drives(id, -1)) core.Wrapped(takeFrame);
        else Interlocked.Increment(ref readerLaps);
    }

    /// <inheritdoc/>
    public void Reset()
    {
        if (hub.Drives(id, -1)) core.Reset();
        else Volatile.Write(ref readerLaps, 0);
    }

    /// <inheritdoc/>
    public bool SetParam(string key, double value)
    {
        lock (values) values[key] = value;
        return core.Session.SetParam(key, value);
    }

    /// <summary>Takes the values of a twin made from the new text: the changed parameters go to the plugin as they are (what rings goes on), the bypass follows. The chain calls it
    /// where the song is played, so nothing here waits: the pump sends the values.</summary>
    /// <param name="fresh">The twin made from the new values.</param>
    /// <returns>False when it is not the same plugin of the same block with the same buffer: the twin is made again.</returns>
    public bool TryRetune(IStreamingEffect fresh)
    {
        if (fresh is not PluginLiveEffect other || !ReferenceEquals(other.core.Session, core.Session) || other.floats != floats || other.jitterBlocks != jitterBlocks
            || other.output != output)
        {
            return false;
        }

        core.Retuned(values, other.values);
        Bypass = other.Bypass;
        return true;
    }

    /// <summary>Ends the pump with the last twin of the core (the session stays: it is borrowed).</summary>
    public void Dispose()
    {
        Detach(join: true);
        GC.SuppressFinalize(this);
    }
}

/// <summary>
/// The twins that share one running plugin (one session, one buffer size): one <see cref="PluginLiveEffectCore"/> with one pump, so the plugin processes each block once.
/// The first twin is the driver and pushes the input; the others read a bus. Kept in a static set keyed by the session object, and a session belongs to one project
/// (<see cref="PluginLiveSessions"/>), so projects never share a core. The set holds only ids, never the twins, so a twin the chain drops is still finalized.
/// </summary>
internal sealed class PluginLiveEffectHub
{
    private static readonly object Gate = new();
    private static readonly Dictionary<PluginLiveSession, PluginLiveEffectHub> Open = [];
    private static long lastId;

    private readonly PluginLiveSession at;
    private int members;
    private long driver;

    private PluginLiveEffectHub(PluginLiveSession at, PluginLiveEffectCore core)
    {
        this.at = at;
        Core = core;
    }

    /// <summary>Gets the shared core.</summary>
    public PluginLiveEffectCore Core { get; }

    /// <summary>Gets how many cores are open in this process (a test seam).</summary>
    internal static int OpenCount
    {
        get
        {
            lock (Gate) return Open.Count;
        }
    }

    /// <summary>Joins the core of a session and buffer size, or makes it. The first twin of a core becomes its driver.</summary>
    /// <param name="session">The session.</param>
    /// <param name="jitterFrames">The look-ahead of the buffer.</param>
    /// <param name="clock">The clock of the restart pauses (used by the twin that makes the core).</param>
    /// <param name="timeline">The tempo and meter (used by the twin that makes the core).</param>
    /// <param name="id">The id of the twin.</param>
    /// <returns>The hub.</returns>
    public static PluginLiveEffectHub Attach(PluginLiveSession session, int jitterFrames, TimeProvider? clock, PluginTimeline? timeline, out long id)
    {
        lock (Gate)
        {
            id = ++lastId;
            // one core per session: a twin with another buffer (Safe mode changed) ends the core of the older one before it makes its own, so two pumps never run one plugin
            if (!Open.TryGetValue(session, out PluginLiveEffectHub? hub) || hub.Core.Stopped || hub.Core.JitterFrames != jitterFrames)
            {
                hub?.Core.Stop();
                hub = new PluginLiveEffectHub(session, new PluginLiveEffectCore(session, jitterFrames, clock, timeline));
                Open[session] = hub;
            }

            hub.members++;
            if (Volatile.Read(ref hub.driver) == 0) Volatile.Write(ref hub.driver, id);
            return hub;
        }
    }

    /// <summary>Gets whether the twin is the driver.</summary>
    /// <param name="id">The twin.</param>
    /// <returns>True for the driver.</returns>
    public bool IsDriver(long id) => Volatile.Read(ref driver) == id;

    /// <summary>
    /// Asks whether the twin drives. With no driver left the first twin that asks takes over (at its next block); it tells the core where in the take it stands, so the
    /// frames between are not counted as pushed.
    /// </summary>
    /// <param name="id">The twin.</param>
    /// <param name="takeFrame">The take frame of its block, or negative when it does not know.</param>
    /// <returns>True when the twin drives.</returns>
    public bool Drives(long id, long takeFrame)
    {
        long now = Volatile.Read(ref driver);
        if (now == id) return true;
        if (now != 0 || Interlocked.CompareExchange(ref driver, id, 0) != 0) return false;
        if (takeFrame >= 0) Core.Wrapped(takeFrame);
        return true;
    }

    /// <summary>Leaves the core. The last twin ends it; a driver that leaves gives the drive to the next reader that asks.</summary>
    /// <param name="id">The twin.</param>
    /// <param name="join">Whether to wait for the pump to end (false in a finalizer).</param>
    public void Detach(long id, bool join)
    {
        bool last;
        lock (Gate)
        {
            Interlocked.CompareExchange(ref driver, 0, id);
            last = --members <= 0;
            if (last && Open.TryGetValue(at, out PluginLiveEffectHub? have) && ReferenceEquals(have, this)) Open.Remove(at);
        }

        if (!last) return;
        if (join) Core.Dispose();
        else Core.Stop();
    }
}

/// <summary>Makes the plugin effect twins of a project and installs them as the live form of <c>plugin-effect</c> blocks.</summary>
internal static class PluginEffectTwins
{
    /// <summary>Installs the twin as the live effect of plugin blocks in this program.</summary>
    public static void Install()
    {
        StreamingEffects.Extend(new Dictionary<string, string>
        {
            ["plugin-effect"] = "plays through the plugin a little behind the input, out2 to out5 live from the same running plugin; an audition, the take of the block is the truth",
        });
        StreamingEffects.ExtendedTwin = MakeTwin;
        StreamingEffects.ExtendedAuxTwin = MakeAuxTwin;
    }

    private static PluginLiveEffect? MakeAuxTwin(Func<string, string> text, int rate, StreamTiming? timing, bool keyed, EffectHost host, string output)
    {
        return Make(text, rate, timing, host, output);
    }

    private static PluginLiveEffect? MakeTwin(Func<string, string> text, int rate, StreamTiming? timing, bool keyed, EffectHost host)
    {
        return Make(text, rate, timing, host, "audio");   // a connected key is read from the chain at process time and reaches the plugin with every block
    }

    /// <summary>Why a plugin effect block plays its take live, or null when its plugin is here (for the desktop, the web page and the server).</summary>
    /// <param name="block">The block.</param>
    /// <param name="songVersion">The version of the song.</param>
    /// <returns>The reason, or null.</returns>
    public static string? WhyTake(BlockNode block, int songVersion)
    {
        ArgumentNullException.ThrowIfNull(block);
        string id = StandardHost.Value(block, "plugin");
        InstalledPlugin? plugin = PluginCatalog.Find(block, songVersion);
        return PluginEffectLiveRules.Refusal(plugin is { Kind: "effect" }, id.Length == 0 ? "of this block" : id, 0, 0, 1);
    }

    private static PluginLiveEffect? Make(Func<string, string> text, int rate, StreamTiming? timing, EffectHost host, string output)
    {
        if (timing is null || PluginLiveEffect.BusOf(output) is not { } bus) return null;
        InstalledPlugin? plugin = PluginCatalog.Find(host.Block, timing.AmpleVersion, host.ProjectRoot);
        if (plugin is not { Kind: "effect" }) return null;
        bool second = PluginFormats.StartsWithKey(plugin, host.Block);
        try
        {
            HashSet<string> written = [];
            Dictionary<string, double> values = PluginValues.Resolve(plugin, name => text(name), null, written);
            byte[]? state = PluginState.Read(host.ProjectRoot, host.Block);
            int perBar = rate == timing.SongRate ? timing.SamplesPerBar : (int)((long)timing.SamplesPerBar * rate / timing.SongRate);
            double tempo = 60.0 * rate * timing.BeatsPerBar / Math.Max(1, perBar);
            PluginSetup setup = new(rate, PluginLiveEffect.Block, tempo, 0, PluginValues.Sent(plugin, values, written, state is not null), state) { Live = true, Keyed = second };
            // a key that is connected or taken away starts the plugin again: its second input goes on or off only then
            PluginSessionKey key = new(host.ProjectRoot, host.Block.Name, plugin.PrintName, plugin.Version, second ? "in:2,key:2,out:2" : "in:2,out:2");
            PluginLiveSession session = PluginLiveSessions.For(host.ProjectRoot).Acquire(
                key, () => new ProcessBlocks(PluginProcess.StartAsync(plugin, setup, TimeSpan.FromSeconds(20), CancellationToken.None).GetAwaiter().GetResult()));
            if (session.AuxBuses < bus) return null;   // the plugin has no such output: its link plays the take (WhyAuxTake says why)
            bool safe = Ample.Engine.Modules.ModuleService.ProjectSafePluginModeAt(host.ProjectRoot);
            double tailSeconds = double.TryParse(StandardHost.Value(host.Block, "tail"), NumberStyles.Float, CultureInfo.InvariantCulture, out double t) && double.IsFinite(t)
                ? Math.Clamp(t, 0, 60) : 0;
            return new PluginLiveEffect(
                session, TakePrecision.MakesFloat(host.Block, timing.FloatMode), safe ? PluginLiveEffect.SafeJitterBlocks : PluginLiveEffect.JitterBlocks,
                (int)(tailSeconds * rate), values, null,
                new PluginTimeline(tempo, timing.BeatsPerBar, (double)Math.Max(1, perBar) / timing.BeatsPerBar, (long)Math.Max(0, timing.FirstBar - 1) * perBar),
                output)
            {
                Bypass = text("enabled").Trim().Trim('"') == "off",
            };
        }
        catch (AmpleException)
        {
            return null;   // the plugin did not start: the block plays its take
        }
    }
}
