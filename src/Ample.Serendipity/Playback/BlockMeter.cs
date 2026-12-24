namespace Ample.Serendipity.Playback;

/// <summary>
/// The level of a block in a live chain (Z6): the peak of its input and of its output, written by the thread that runs the chain, read by a panel. A branch is
/// rendered ahead in a ring (<see cref="FuseBranch"/>, a second deep by default), so the block runs before it is heard: the meter keeps the levels of that time and
/// gives the one of the frame that is heard now (<see cref="FuseChainVoice.AheadOfHeard"/>).
/// </summary>
public sealed class BlockMeter
{
    /// <summary>The frames of the recent output kept for the live spectrum (a power of two).</summary>
    public const int SpectrumFrames = 2048;

    private const int SlotFrames = 512;   // one level kept per as many frames (about 12 ms)

    private const int Rings = 8;   // the rings above each other there is room for: a mixer in a mixer adds one (7 in Transcendence)

    private const int SteadyTries = 4;

    private readonly Slot[] slots;   // the levels of the frames rendered ahead, by frame; made once: the audio thread writes into it without allocating
    private float peakIn;
    private float peakOut;
    private int gainQ15 = -1;
    private long ticks;
    private long frames;
    private long setFrom;   // the frames of the last run: from here to setTo (the writer)
    private long setTo;
    private float[] recent = new float[SpectrumFrames];
    private long captured;   // the frames of the output seen since the chain began

    /// <summary>Initializes a new instance of the <see cref="BlockMeter"/> class, with room for eight start buffers above the block.</summary>
    public BlockMeter()
    {
        long most = 48000L * (((long)Rings * FuseBranch.BackgroundMs) + 500) / 1000;   // rings above each other add up
        slots = new Slot[(int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)(most / SlotFrames))];
        for (int i = 0; i < slots.Length; i++) slots[i].Id = -1;
    }

    /// <summary>Gets the peak (0..1) going in.</summary>
    public float PeakIn => Heard(out int i) switch { Found.Latest => Volatile.Read(ref peakIn), Found.Slot => Volatile.Read(ref slots[i].In), _ => 0f };

    /// <summary>Gets the peak (0..1) coming out.</summary>
    public float PeakOut => Heard(out int i) switch { Found.Latest => Volatile.Read(ref peakOut), Found.Slot => Volatile.Read(ref slots[i].Out), _ => 0f };

    /// <summary>Gets the time the block's twin took per frame, in seconds, since the chain began (W10: which blocks cost the most).</summary>
    public double SecondsPerFrame => Interlocked.Read(ref frames) is var f and > 0 ? Interlocked.Read(ref ticks) / (double)System.Diagnostics.Stopwatch.Frequency / f : 0;

    /// <summary>Gets the frames the block ran since the chain began: a reader that sees it stand still knows the chain no longer runs (F5.1: no stale level on a card).</summary>
    public long Frames => Interlocked.Read(ref frames);

    /// <summary>Gets the rate of the frames kept for the spectrum (0 before the first buffer).</summary>
    public int Rate { get; private set; }

    /// <summary>Gets the true reduction of the block, in dB (a compressor or duck twin), or null when the twin does not say.</summary>
    public double? ReductionDb
    {
        get
        {
            int g = Heard(out int i) switch { Found.Latest => Volatile.Read(ref gainQ15), Found.Slot => Volatile.Read(ref slots[i].Gain), _ => -1 };
            return g >= 0 ? -20 * Math.Log10(Math.Max(1, g) / 32768.0) : null;
        }
    }

    /// <summary>Gets or sets the chain the block runs in, which knows how far it is rendered ahead; null: what runs is heard at once.</summary>
    internal FuseChainVoice? Chain { get; set; }

    // which level a reader gets: the last one (nothing is rendered ahead), one that was kept, or silence (nothing of the block is heard yet)
    private enum Found
    {
        Latest,
        Slot,
        Silence,
    }

    /// <summary>Copies the output around the frame that is heard, oldest first (off the audio thread; a frame being written may be mixed in, which a meter does not mind).</summary>
    /// <returns>The frames.</returns>
    public float[] Recent()
    {
        float[] copy = new float[SpectrumFrames];
        long ahead = Chain?.AheadOfHeard() ?? 0;
        float[] kept = Volatile.Read(ref recent);
        if (ahead > 0 && kept.Length < slots.Length * SlotFrames)
        {
            // only a block whose spectrum is looked at keeps its output of the frames ahead: silence until those are heard
            kept = new float[Math.Max(SpectrumFrames, slots.Length * SlotFrames)];
            Volatile.Write(ref recent, kept);
        }

        long now = Volatile.Read(ref captured), end = Math.Max(now - ahead, now - kept.Length + SpectrumFrames);
        for (int i = 0; i < SpectrumFrames; i++)
        {
            long at = end - SpectrumFrames + i;
            if (at >= 0) copy[i] = kept[(int)(at & (kept.Length - 1))];
        }

        return copy;
    }

    // one writer (the thread that pulls the chain), Spent first, then Set and Capture; a reader may see them a run apart, which does not matter for a meter or a cost
    internal void Spent(long took, int count)
    {
        Volatile.Write(ref ticks, ticks + took);
        Volatile.Write(ref frames, frames + count);
    }

    // the levels of the run that Spent counted
    internal void Set(float inPeak, float outPeak)
    {
        Volatile.Write(ref peakIn, inPeak);
        Volatile.Write(ref peakOut, outPeak);
        (setFrom, setTo) = (setTo, frames);
        for (long id = setFrom / SlotFrames; id * SlotFrames < setTo; id++)
        {
            ref Slot slot = ref slots[(int)(id & (slots.Length - 1))];
            bool more = slot.Id == id;   // a run that goes on in the slot of the one before it: the highest of the two
            Volatile.Write(ref slot.In, more ? Math.Max(slot.In, inPeak) : inPeak);
            Volatile.Write(ref slot.Out, more ? Math.Max(slot.Out, outPeak) : outPeak);
            if (!more) Volatile.Write(ref slot.Gain, -1);
            Volatile.Write(ref slot.Id, id);
        }
    }

    // after the twin ran: the output as mono into the ring, and the twin's own reduction
    internal void Capture(ReadOnlySpan<int> interleaved, int frames, int channels, int rate, int lowestGainQ15)
    {
        Rate = rate;
        Volatile.Write(ref gainQ15, lowestGainQ15);
        for (long id = setFrom / SlotFrames; id * SlotFrames < setTo; id++)
        {
            ref Slot slot = ref slots[(int)(id & (slots.Length - 1))];
            Volatile.Write(ref slot.Gain, slot.Gain >= 0 && lowestGainQ15 >= 0 ? Math.Min(slot.Gain, lowestGainQ15) : lowestGainQ15);
        }

        float[] into = Volatile.Read(ref recent);
        long at = captured;
        for (int f = 0; f < frames; f++)
        {
            int sum = 0;
            for (int c = 0; c < channels; c++) sum += interleaved[(f * channels) + c];
            into[(int)((at + f) & (into.Length - 1))] = sum / (channels * 32768f);
        }

        Volatile.Write(ref captured, at + frames);
    }

    // the level of the frame that is heard now: the frames the block ran, less the ones rendered ahead of what is heard. A chunk (512 frames) that a worker is
    // moving into a ring at this moment is in no ring, so a level can come early by one chunk per ring, and by the slot it lies in: 11 ms each
    private Found Heard(out int index)
    {
        index = 0;
        long ahead = 0, ran = Volatile.Read(ref frames);
        for (int tries = 0; tries < SteadyTries; tries++)
        {
            ahead = Chain?.AheadOfHeard() ?? 0;
            long now = Volatile.Read(ref frames);
            if (now == ran) break;
            ran = now;   // the block ran while its rings were counted: counted again, so the two belong together
        }

        if (ahead <= 0) return Found.Latest;
        long frame = ran - ahead - 1;
        if (frame < 0) return Found.Silence;
        long oldest = ((ran - 1) / SlotFrames) - slots.Length + 2;   // more is ahead than is kept: the oldest level there is
        long id = Math.Max(frame / SlotFrames, oldest);
        index = (int)(id & (slots.Length - 1));
        return Volatile.Read(ref slots[index].Id) >= id ? Found.Slot : Found.Latest;   // a later one there: the block ran on meanwhile
    }

    private struct Slot
    {
        public long Id;
        public float In;
        public float Out;
        public int Gain;
    }
}
