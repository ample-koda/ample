namespace Ample.Serendipity.Playback;

/// <summary>
/// The headphone cue of Perform (PF15, plan/native-studio-performance-ux.md 4b): the bridge between the master output's audio thread and the audio thread of a
/// second device (the headphones). The master thread adds the sound of every cued deck (<see cref="AddCue"/>, before the deck's fader) and, after the mix,
/// hands the master buffer to <see cref="Commit"/>, which writes both as one frame of four floats (cue left and right, master left and right) into a ring.
/// The headphone thread reads that ring at its own rate (<see cref="Read"/>): it blends cue and master, applies the cue level and follows the drift between
/// the two device clocks with a tiny change of its read speed. Nothing here allocates or locks after construction; the cue never goes into the master.
/// </summary>
public sealed class CueBus
{
    /// <summary>The largest buffer either side may hand over at once, in frames.</summary>
    public const int MaxFrames = 16384;

    /// <summary>The frames the ring holds (about 1.4 s at 48 kHz).</summary>
    public const int Capacity = 65536;

    private const int Wide = 4;
    private const double MaxCorrection = 0.005;

    private readonly float[] cue = new float[MaxFrames * 2];
    private readonly float[] ring = new float[Capacity * Wide];
    private bool cueAdded;
    private long written;
    private int largestCommit;
    private int generation;
    private int listening;
    private int masterRate = 48000;
    private float blend;
    private float level = 1f;

    // the reader's own state (the headphone thread only)
    private int seenGeneration = -1;
    private bool priming = true;
    private double position;
    private double averageFill;
    private double target;
    private float lastCue = 1f;
    private float lastMaster;
    private float lastLevel = 1f;
    private long underruns;
    private long resyncs;

    /// <summary>Gets the rate of the master output the ring is written at.</summary>
    public int MasterRate => Volatile.Read(ref masterRate);

    /// <summary>Gets or sets whether a headphone output reads the ring; while false the master side does no work at all.</summary>
    public bool Listening
    {
        get => Volatile.Read(ref listening) != 0;
        set => Volatile.Write(ref listening, value ? 1 : 0);
    }

    /// <summary>Gets or sets the cue/master blend of the headphones: 0 only the cued decks, 1 only the master (equal power in between).</summary>
    public float Blend
    {
        get => Volatile.Read(ref blend);
        set => Volatile.Write(ref blend, float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 0f);
    }

    /// <summary>Gets or sets the level of the headphones (0 to 1).</summary>
    public float Level
    {
        get => Volatile.Read(ref level);
        set => Volatile.Write(ref level, float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 1f);
    }

    /// <summary>Gets how often the headphones ran dry (they play silence and wait for the ring to fill again).</summary>
    public long Underruns => Interlocked.Read(ref underruns);

    /// <summary>Gets how often the reader was so far behind that it jumped to the newest sound.</summary>
    public long Resyncs => Interlocked.Read(ref resyncs);

    /// <summary>Gets the frames between the reader and the writer, as last seen by the reader (a test and a diagnostic).</summary>
    public double Fill => Volatile.Read(ref averageFill);

    /// <summary>Gets the frames the master wrote into the ring (for the tests).</summary>
    internal long Written => Volatile.Read(ref written);

    /// <summary>Starts the ring again for a master that opened at a rate (the master's own thread is not running yet).</summary>
    /// <param name="rate">The master rate.</param>
    public void Reset(int rate)
    {
        Volatile.Write(ref masterRate, Math.Max(8000, rate));
        Interlocked.Increment(ref generation);
    }

    /// <summary>Adds the sound of a cued deck to this buffer's cue (the master's audio thread, before <see cref="Commit"/>).</summary>
    /// <param name="interleaved">The deck's sound before its fader, in the master's channels.</param>
    /// <param name="frames">How many frames.</param>
    /// <param name="channels">The master's channels.</param>
    public void AddCue(ReadOnlySpan<float> interleaved, int frames, int channels)
    {
        if (!Listening || channels < 1) return;
        int n = Math.Min(Math.Min(frames, MaxFrames), interleaved.Length / channels);
        int right = channels > 1 ? 1 : 0;
        for (int f = 0; f < n; f++)
        {
            int at = f * channels;
            cue[f * 2] += interleaved[at];
            cue[(f * 2) + 1] += interleaved[at + right];
        }

        cueAdded = true;
    }

    /// <summary>Writes this buffer's cue and the mixed master into the ring and clears the cue (the master's audio thread, after the mix).</summary>
    /// <param name="master">The master buffer as it goes to the device.</param>
    /// <param name="frames">How many frames.</param>
    /// <param name="channels">The master's channels.</param>
    public void Commit(ReadOnlySpan<float> master, int frames, int channels)
    {
        if (!Listening || channels < 1)
        {
            if (cueAdded) Array.Clear(cue);
            cueAdded = false;
            return;
        }

        int n = Math.Min(Math.Min(frames, MaxFrames), master.Length / channels);
        int right = channels > 1 ? 1 : 0;
        long w = written;
        for (int f = 0; f < n; f++)
        {
            int at = (int)((w + f) % Capacity) * Wide, m = f * channels;
            ring[at] = cue[f * 2];
            ring[at + 1] = cue[(f * 2) + 1];
            ring[at + 2] = master[m];
            ring[at + 3] = master[m + right];
        }

        if (cueAdded) cue.AsSpan(0, n * 2).Clear();
        cueAdded = false;
        if (n > Volatile.Read(ref largestCommit)) Volatile.Write(ref largestCommit, n);
        Volatile.Write(ref written, w + n);   // published after the samples, so the reader never reads a frame before it is there
    }

    /// <summary>Fills the headphone buffer (the headphone device's audio thread): the blend of cue and master at the cue level, at the headphones' rate.</summary>
    /// <param name="output">The device buffer (frames times <paramref name="channels"/>), overwritten.</param>
    /// <param name="frames">How many frames.</param>
    /// <param name="channels">The headphones' channels.</param>
    /// <param name="rate">The headphones' rate.</param>
    public void Read(Span<float> output, int frames, int channels, int rate)
    {
        Span<float> buffer = output[..(frames * channels)];
        buffer.Clear();
        if (frames <= 0 || channels < 1 || rate <= 0) return;
        double step = (double)MasterRate / rate;
        long w = Volatile.Read(ref written);
        if (Volatile.Read(ref generation) != seenGeneration)
        {
            seenGeneration = Volatile.Read(ref generation);
            priming = true;
        }

        double need = (frames * step) + 2;
        if (priming)
        {
            target = Math.Max(MasterRate * 0.02, (2.0 * Volatile.Read(ref largestCommit)) + need);
            if (w < target) return;
            position = w - target;
            averageFill = target;
            priming = false;
        }

        double fill = w - position;
        if (fill > Capacity - MaxFrames)
        {
            Interlocked.Increment(ref resyncs);   // the reader fell far behind (the device stalled): jump to the newest sound
            position = w - target;
            fill = target;
        }

        averageFill += (fill - averageFill) * 0.02;
        double correction = Math.Clamp((averageFill - target) / target * 0.01, -MaxCorrection, MaxCorrection);
        step *= 1 + correction;
        if (position + (frames * step) + 1 >= w)
        {
            Interlocked.Increment(ref underruns);   // the master did not keep up: silence now, and fill up to the target again
            priming = true;
            return;
        }

        (float cueGain, float masterGain) = Gains(Blend);
        float lvl = Level;
        float c0 = lastCue, m0 = lastMaster, l0 = lastLevel;
        int right = channels > 1 ? 1 : 0;
        for (int f = 0; f < frames; f++)
        {
            float t = (f + 1) / (float)frames;
            float cg = c0 + ((cueGain - c0) * t), mg = m0 + ((masterGain - m0) * t), lg = l0 + ((lvl - l0) * t);
            long i = (long)position;
            float frac = (float)(position - i);
            int a = (int)(i % Capacity) * Wide, b = (int)((i + 1) % Capacity) * Wide;
            float left = Mix(a, b, 0, frac, cg, mg), rightValue = Mix(a, b, 1, frac, cg, mg);
            int at = f * channels;
            if (channels == 1)
            {
                buffer[at] = AudioMix.Safety((left + rightValue) * 0.5f * lg);
            }
            else
            {
                buffer[at] = AudioMix.Safety(left * lg);
                buffer[at + right] = AudioMix.Safety(rightValue * lg);
            }

            position += step;
        }

        lastCue = cueGain;
        lastMaster = masterGain;
        lastLevel = lvl;
        Volatile.Write(ref averageFill, averageFill);
    }

    /// <summary>The gains of the cue and the master at a blend (0 only cue, 1 only master), equal power, exactly 1 and 0 at the ends.</summary>
    /// <param name="blend">The blend.</param>
    /// <returns>The two gains.</returns>
    public static (float Cue, float Master) Gains(float blend)
    {
        float p = float.IsFinite(blend) ? Math.Clamp(blend, 0f, 1f) : 0f;
        if (p == 0f) return (1f, 0f);
        if (p == 1f) return (0f, 1f);
        return (MathF.Cos(p * MathF.PI / 2), MathF.Sin(p * MathF.PI / 2));
    }

    private float Mix(int a, int b, int side, float frac, float cueGain, float masterGain)
    {
        float c = ring[a + side] + ((ring[b + side] - ring[a + side]) * frac);
        float m = ring[a + 2 + side] + ((ring[b + 2 + side] - ring[a + 2 + side]) * frac);
        return (c * cueGain) + (m * masterGain);
    }
}
