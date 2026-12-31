using Ample.Audio.Engine;

namespace Ample.Audio.Streaming;

/// <summary>
/// A live block that reads floats where the build reads a float take (ample 2, <see cref="FloatTake"/>): a volume, and a master of a float mix. The live chain
/// hands it floats when it takes them, and 16-bit samples to <see cref="IStreamingEffect.Process(Span{int}, int, long)"/> otherwise.
/// </summary>
public interface IFloatStreamingEffect : IStreamingEffect
{
    /// <summary>Gets whether the block gives floats (a volume of ample 2), or 16-bit steps written as floats (a master).</summary>
    bool GivesFloat { get; }

    /// <summary>Whether the block reads floats, given what comes in: a volume of ample 2 always, a master only a float mix.</summary>
    /// <param name="inputFloat">Whether what comes in is float (a float take, a float sum or a float block before it).</param>
    /// <returns>True when <see cref="ProcessFloat"/> is to be called.</returns>
    bool TakesFloat(bool inputFloat);

    /// <summary>Processes the next frames in place as floats (interleaved channels; 1.0 is full scale).</summary>
    /// <param name="interleaved">The samples.</param>
    /// <param name="frames">How many frames.</param>
    /// <param name="takeFrame">The frame of the take of the first one, or -1 when it is not known.</param>
    void ProcessFloat(Span<float> interleaved, int frames, long takeFrame);
}

/// <summary>
/// A live effect whose build keeps a float take only after a float input in ample 3 (<see cref="TakePrecision.NeedsFloatInput(string, int)"/>): when <see cref="InputGated"/>,
/// <see cref="IFloatStreamingEffect.TakesFloat"/> is true only for a float input, and a 16-bit input runs the 16-bit path that makes the take of v0.3.0.
/// </summary>
public interface IInputGatedFloat
{
    /// <summary>Gets or sets a value indicating whether the effect reads floats only from a float input.</summary>
    bool InputGated { get; set; }
}

/// <summary>
/// A live instrument whose build writes a float take (ample 2, <see cref="FloatTake.Makes(string, bool, FloatMode)"/>: a synth 2.0 with takes float): it gives the build's float samples
/// to a reader of floats, and to <see cref="IStreamingInstrument.Render"/> the 16-bit steps a 16-bit block reads from that take (<see cref="FloatTake.Round"/>).
/// </summary>
public interface IFloatInstrument : IStreamingInstrument
{
    /// <summary>Gets whether this twin gives floats (its build writes a float take); false: it gives the build's 16-bit samples only.</summary>
    bool GivesFloat { get; }

    /// <summary>Writes the next frames as floats (interleaved for <paramref name="channels"/>, 1.0 is full scale), the samples of the float take; it moves on as
    /// <see cref="IStreamingInstrument.Render"/> does.</summary>
    /// <param name="interleaved">The samples.</param>
    /// <param name="frames">How many frames (not past the end of the take).</param>
    /// <param name="channels">The channels of the buffer.</param>
    void RenderFloat(Span<float> interleaved, int frames, int channels);
}

/// <summary>
/// The master live (ample 2): a 16-bit mix goes through the 16-bit limiter as before; a float mix through the float limiter of the build
/// (<see cref="FloatMaster"/>, the same steps sample by sample from the first frame of the take) and one dithered rounding keyed by the frame of the song.
/// From the start of the take it gives the build's samples; after a seek the warm-up brings the limiter's state close, not to the bit.
/// In ample 3 (<c>keepsFloat</c>) the master gives the limited floats as they are, like <see cref="FloatMaster.RenderFloat"/>: no rounding and no dither.
/// </summary>
public sealed class FloatMasterTwin : IRetunableEffect, IStatefulEffect, IFloatStreamingEffect
{
    private readonly IStreamingEffect inner;
    private readonly int look;
    private readonly int release;
    private readonly int channels;
    private readonly StreamTiming? timing;
    private readonly bool keepsFloat;
    private readonly uint key = FloatTake.DitherKey(0);   // the master is seed-free, as in the build
    private readonly long[] queueIndex;
    private readonly double[] queueNeed;
    private readonly double[] prefixes;
    private readonly float[] delayed;
    private readonly TruePeak.Follower? peaks;   // with true-peak on: the levels, known a few frames late, and the sound held back as long
    private readonly float[] held;
    private int[] key16 = [];
    private long taken;
    private double ceiling;
    private double previous = 1;
    private double cumulative;
    private long head;
    private long tail;
    private long n;

    /// <summary>Initializes a new instance of the <see cref="FloatMasterTwin"/> class.</summary>
    /// <param name="inner">The 16-bit master, for a mix that is not float.</param>
    /// <param name="ceilingCentiDb">The ceiling in hundredths of a decibel.</param>
    /// <param name="rate">The song's rate.</param>
    /// <param name="channels">The channels of the chain.</param>
    /// <param name="timing">The song's timing (the frame of the song of a take frame).</param>
    /// <param name="keepsFloat">Whether the master take stays float (ample 3): the floats leave unrounded.</param>
    /// <param name="truePeak">Whether the ceiling holds the peaks between the samples too; <paramref name="inner"/> then takes the level as its key.</param>
    public FloatMasterTwin(IStreamingEffect inner, int ceilingCentiDb, int rate, int channels, StreamTiming? timing, bool keepsFloat = false, bool truePeak = false)
    {
        this.keepsFloat = keepsFloat;
        this.inner = inner ?? throw new ArgumentNullException(nameof(inner));
        ceiling = FloatMaster.Ceiling(ceilingCentiDb);
        look = FloatMaster.LookFrames(rate);
        release = FloatMaster.ReleaseFrames(rate);
        this.channels = Math.Clamp(channels, 1, 2);
        this.timing = timing;
        queueIndex = new long[look + 2];
        queueNeed = new double[look + 2];
        prefixes = new double[look + 1];
        delayed = new float[this.channels * (look + 1)];
        peaks = truePeak ? new TruePeak.Follower(this.channels, FloatMaster.TruePeakFactor, TruePeak.LongTaps) : null;
        held = new float[this.channels * Late];
    }

    /// <inheritdoc/>
    public string BlockType => "master";

    /// <inheritdoc/>
    public bool Exact => true;

    /// <inheritdoc/>
    public int LatencyFrames => look + Late;

    private int Late => peaks?.Late ?? 0;

    /// <inheritdoc/>
    public bool GivesFloat => keepsFloat;

    /// <inheritdoc/>
    public bool TakesFloat(bool inputFloat) => keepsFloat || inputFloat;

    /// <inheritdoc/>
    public void Process(Span<int> interleaved, int frames) => Process(interleaved, frames, -1);

    /// <inheritdoc/>
    public void Process(Span<int> interleaved, int frames, long takeFrame)
    {
        if (peaks is null || inner is not IKeyedStreamingEffect keyed)
        {
            inner.Process(interleaved, frames, takeFrame);
            return;
        }

        if (key16.Length < frames * channels) key16 = new int[frames * channels];
        for (int f = 0; f < frames; f++)
        {
            for (int ch = 0; ch < channels; ch++) peaks.Take(ch, interleaved[(f * channels) + ch]);
            int level = (int)Math.Min(int.MaxValue, Math.Ceiling(Math.Max(0, peaks.Next())));
            for (int ch = 0; ch < channels; ch++)
            {
                interleaved[(f * channels) + ch] = (int)Hold(ch, interleaved[(f * channels) + ch]);
                key16[(f * channels) + ch] = level;
            }

            taken++;
        }

        keyed.Process(interleaved, key16.AsSpan(0, frames * channels), frames, takeFrame < 0 ? takeFrame : takeFrame - Late);
    }

    // holds a sample back until its level is known: gives the one of Late frames ago (16-bit samples fit a float exactly)
    private float Hold(int channel, float sample)
    {
        ref float slot = ref held[((int)(taken % Late) * channels) + channel];
        (float before, slot) = (slot, sample);
        return before;
    }

    /// <inheritdoc/>
    public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
    {
        int cap = look + 2, ring = look + 1, c = channels;
        for (int f = 0; f < frames; f++)
        {
            double level = 0;
            for (int ch = 0; ch < c; ch++) level = Math.Max(level, Math.Abs((double)interleaved[(f * c) + ch]));
            if (peaks is not null)
            {
                for (int ch = 0; ch < c; ch++) peaks.Take(ch, interleaved[(f * c) + ch]);
                level = peaks.Next();
                for (int ch = 0; ch < c; ch++) interleaved[(f * c) + ch] = Hold(ch, interleaved[(f * c) + ch]);
                taken++;
                if (level < 0) continue;   // the first frames: no level yet, and what comes out is still silence
            }

            long i = n++;
            double wanted = level > ceiling ? ceiling / level : 1;
            previous = wanted < previous ? wanted : Math.Min(wanted, previous + ((1 - previous) / release));
            // the minimum of the need over the last look + 1 frames (a monotonic queue), then the running sum of those minimums from the first frame
            while (tail > head && queueNeed[(tail - 1) % cap] >= previous) tail--;
            queueIndex[tail % cap] = i;
            queueNeed[tail % cap] = previous;
            tail++;
            while (queueIndex[head % cap] < i - look) head++;
            cumulative += queueNeed[head % cap];
            prefixes[(i + 1) % ring] = cumulative;
            long k = i - look;   // the frame that comes out: look frames behind
            int inSlot = (int)(i % ring), outSlot = (int)((k + ring) % ring);
            float left = 0, right = 0;
            if (k >= 0)
            {
                double gain = (cumulative - prefixes[(k + 1) % ring]) / look;
                left = (float)(delayed[outSlot * c] * gain);
                right = c > 1 ? (float)(delayed[(outSlot * c) + 1] * gain) : left;
            }

            for (int ch = 0; ch < c; ch++) delayed[(inSlot * c) + ch] = interleaved[(f * c) + ch];
            if (k < 0)
            {
                for (int ch = 0; ch < c; ch++) interleaved[(f * c) + ch] = 0;
                continue;
            }

            if (keepsFloat)
            {
                interleaved[f * c] = left;
                if (c > 1) interleaved[(f * c) + 1] = right;
                continue;
            }

            long frame = takeFrame >= 0 ? takeFrame + f - look - Late : k;
            long song = timing is { } t ? t.SongSample(frame) : frame;
            short l = FloatTake.DitherSample(left, key, 0, song);
            interleaved[f * c] = l / 32768f;
            if (c > 1) interleaved[(f * c) + 1] = (right == left ? l : FloatTake.DitherSample(right, key, 1, song)) / 32768f;   // FloatTake.DitherPair
        }
    }

    /// <inheritdoc/>
    public void Reset()
    {
        inner.Reset();
        previous = 1;
        cumulative = 0;
        head = tail = n = 0;
        Array.Clear(prefixes);
        Array.Clear(delayed);
        peaks?.Reset();
        Array.Clear(held);
        taken = 0;
    }

    /// <inheritdoc/>
    public bool TryRetune(IStreamingEffect fresh)
    {
        if (fresh is not FloatMasterTwin o || o.look != look || o.Late != Late || o.channels != channels || inner is not IRetunableEffect r || !r.TryRetune(o.inner)) return false;
        ceiling = o.ceiling;
        return true;
    }

    /// <inheritdoc/>
    public long[] SaveState()
    {
        long[] own = inner is IStatefulEffect s ? s.SaveState() : [];
        List<long> state = [own.Length, .. own, BitConverter.DoubleToInt64Bits(previous), BitConverter.DoubleToInt64Bits(cumulative), head, tail, n];
        state.AddRange(queueIndex);
        foreach (double v in queueNeed) state.Add(BitConverter.DoubleToInt64Bits(v));
        foreach (double v in prefixes) state.Add(BitConverter.DoubleToInt64Bits(v));
        foreach (float v in delayed) state.Add(BitConverter.SingleToInt32Bits(v));
        if (peaks is not null)
        {
            peaks.Save(state);
            state.Add(taken);
            foreach (float v in held) state.Add(BitConverter.SingleToInt32Bits(v));
        }

        return [.. state];
    }

    /// <inheritdoc/>
    public void RestoreState(long[] state)
    {
        ArgumentNullException.ThrowIfNull(state);
        int at = 0, own = (int)state[at++];
        if (inner is IStatefulEffect s) s.RestoreState(state[at..(at + own)]);
        at += own;
        previous = BitConverter.Int64BitsToDouble(state[at++]);
        cumulative = BitConverter.Int64BitsToDouble(state[at++]);
        head = state[at++];
        tail = state[at++];
        n = state[at++];
        for (int i = 0; i < queueIndex.Length; i++) queueIndex[i] = state[at++];
        for (int i = 0; i < queueNeed.Length; i++) queueNeed[i] = BitConverter.Int64BitsToDouble(state[at++]);
        for (int i = 0; i < prefixes.Length; i++) prefixes[i] = BitConverter.Int64BitsToDouble(state[at++]);
        for (int i = 0; i < delayed.Length; i++) delayed[i] = BitConverter.Int32BitsToSingle((int)state[at++]);
        if (peaks is null) return;
        peaks.Restore(state, ref at);
        taken = state[at++];
        for (int i = 0; i < held.Length; i++) held[i] = BitConverter.Int32BitsToSingle((int)state[at++]);
    }
}
