namespace Ample.Serendipity.Playback;

/// <summary>
/// The one resampler of a Fuse tree (W62): the chain runs at the song's rate, so every twin, instrument and source gives Build's samples, and this stage turns
/// the result into the device's rate just before the output. A polyphase windowed sinc: a Kaiser-windowed low pass of <see cref="Taps"/> input frames, kept as
/// a table of <see cref="Phases"/> fractional positions with a straight line between two of them. Its look-ahead is <see cref="LatencyFrames"/> frames of the
/// song's rate (half the kernel), and it counts with the look-ahead of the tree. Everything is allocated in the constructor: the audio thread only copies
/// and adds (plan/pulse/fuse-dsp-types.md, "Another device rate").
/// </summary>
/// <remarks>
/// Its samples go only to the device, never into a take, so the table may use <see cref="Math.Sin(double)"/>: no bytes of it are compared across machines.
/// </remarks>
public sealed class SongRateResampler
{
    /// <summary>The frames of the song's rate on each side of a point that the kernel reads (its look-ahead).</summary>
    public const int HalfTaps = 64;

    /// <summary>The length of the kernel in input frames.</summary>
    public const int Taps = 2 * HalfTaps;

    /// <summary>The fractional positions the kernel is tabled at (a straight line between two of them).</summary>
    public const int Phases = 512;

    /// <summary>The beta of the Kaiser window (about -90 dB in the stop band).</summary>
    public const double KaiserBeta = 9.0;
    /// <summary>The cutoff as a share of the lower Nyquist frequency (20.9 kHz for 44.1 kHz).</summary>
    public const double Passband = 0.95;

    private readonly int inRate;
    private readonly int outRate;
    private readonly int channels;
    private readonly float[] table;   // (Phases + 1) rows of Taps
    private readonly float[] history;   // input frames, interleaved
    private readonly int capacity;   // frames the history holds
    private int count;   // frames in the history
    private int index;   // the history frame of the current point (its integer part)
    private long fraction;   // its fractional part, in 1 / outRate of an input frame

    /// <summary>Initializes a new instance of the <see cref="SongRateResampler"/> class.</summary>
    /// <param name="inRate">The song's rate (what the chain gives).</param>
    /// <param name="outRate">The device's rate.</param>
    /// <param name="channels">The channels.</param>
    /// <param name="maxOutFrames">The largest buffer the device asks for at once.</param>
    public SongRateResampler(int inRate, int outRate, int channels, int maxOutFrames = 16384)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(inRate, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(outRate, 1);
        this.inRate = inRate;
        this.outRate = outRate;
        this.channels = Math.Max(1, channels);
        table = Table(Math.Min(1.0, outRate / (double)inRate) * Passband * 0.5);
        capacity = Taps + (int)(((long)Math.Max(1, maxOutFrames) * inRate / outRate) + 2);
        history = new float[capacity * this.channels];
        Reset();
    }

    /// <summary>Gets the look-ahead in frames of the song's rate: an output frame needs the input up to this far after its place.</summary>
    public int LatencyFrames => HalfTaps;

    /// <summary>Gets the song's rate.</summary>
    public int InRate => inRate;

    /// <summary>Gets the device's rate.</summary>
    public int OutRate => outRate;

    /// <summary>Gets the most input frames one <see cref="Append"/> can take.</summary>
    public int Room => capacity - count;

    /// <summary>Forgets the input: the next frame given is the first one, with silence before it (a seek, before the voice plays).</summary>
    public void Reset()
    {
        Array.Clear(history);
        count = HalfTaps - 1;   // the silence before the first frame: its point is the first frame given
        index = HalfTaps - 1;
        fraction = 0;
    }

    /// <summary>How many more input frames are needed to make a number of output frames (the audio thread).</summary>
    /// <param name="outFrames">The output frames.</param>
    /// <returns>The input frames to give; 0 when enough are there.</returns>
    public int Wanted(int outFrames)
    {
        if (outFrames <= 0) return 0;
        // the point of the last output frame, and the kernel's reach after it
        long last = fraction + ((long)(outFrames - 1) * inRate);
        long lastIndex = index + (last / outRate);
        long need = lastIndex + HalfTaps + 1 - count;
        return (int)Math.Clamp(need, 0, Room);
    }

    /// <summary>Adds input frames of the song's rate, as the engine's integers (the audio thread).</summary>
    /// <param name="interleaved">The frames.</param>
    /// <param name="frames">How many.</param>
    public void Append(ReadOnlySpan<int> interleaved, int frames)
    {
        int n = Math.Min(frames, Room);
        int c = channels;
        Span<float> into = history.AsSpan(count * c, n * c);
        for (int i = 0; i < into.Length; i++) into[i] = interleaved[i] / 32768f;
        count += n;
    }

    /// <summary>Adds input frames of the song's rate as floats (a float song; the audio thread).</summary>
    /// <param name="interleaved">The frames.</param>
    /// <param name="frames">How many.</param>
    public void Append(ReadOnlySpan<float> interleaved, int frames)
    {
        int n = Math.Min(frames, Room);
        interleaved[..(n * channels)].CopyTo(history.AsSpan(count * channels, n * channels));
        count += n;
    }

    /// <summary>Adds the output frames the input given so far allows into a buffer (the audio thread).</summary>
    /// <param name="into">The device's buffer, interleaved, to add into.</param>
    /// <param name="outFrames">How many frames are wanted.</param>
    /// <returns>The frames made; the rest of the buffer is left as it was.</returns>
    public int Render(Span<float> into, int outFrames)
    {
        int c = channels, made = 0;
        while (made < outFrames && index + HalfTaps < count)
        {
            // the row of the table under the fractional part, and the share of the next row
            long scaled = fraction * Phases;
            int row = (int)(scaled / outRate);
            float share = (float)(scaled - ((long)row * outRate)) / outRate;
            int a = row * Taps, b = a + Taps, start = (index - HalfTaps + 1) * c;
            for (int ch = 0; ch < c; ch++)
            {
                float y0 = 0, y1 = 0;
                int at = start + ch;
                for (int k = 0; k < Taps; k++, at += c)
                {
                    float x = history[at];
                    y0 += x * table[a + k];
                    y1 += x * table[b + k];
                }

                into[(made * c) + ch] += y0 + ((y1 - y0) * share);
            }

            made++;
            fraction += inRate;
            index += (int)(fraction / outRate);
            fraction %= outRate;
        }

        Compact();
        return made;
    }

    // drops the frames the kernel no longer reaches, so the history keeps room (a copy inside the array, no allocation)
    private void Compact()
    {
        int keep = index - HalfTaps + 1;
        if (keep <= 0) return;
        int c = channels;
        history.AsSpan(keep * c, (count - keep) * c).CopyTo(history);
        count -= keep;
        index -= keep;
    }

    // the kernel at every tabled phase: tap k of row p is h(k - (HalfTaps - 1) - p / Phases), a windowed sinc with the cutoff in cycles per input frame
    private static float[] Table(double cutoff)
    {
        float[] t = new float[(Phases + 1) * Taps];
        double norm = BesselI0(KaiserBeta);
        for (int p = 0; p <= Phases; p++)
        {
            for (int k = 0; k < Taps; k++)
            {
                double x = k - (HalfTaps - 1) - (p / (double)Phases);
                double r = x / HalfTaps;
                double window = Math.Abs(r) >= 1 ? 0 : BesselI0(KaiserBeta * Math.Sqrt(1 - (r * r))) / norm;
                double sinc = Math.Abs(x) < 1e-12 ? 2 * cutoff : Math.Sin(2 * Math.PI * cutoff * x) / (Math.PI * x);
                t[(p * Taps) + k] = (float)(sinc * window);
            }
        }

        return t;
    }

    private static double BesselI0(double x)
    {
        double sum = 1, term = 1, half = x / 2;
        for (int k = 1; k < 64; k++)
        {
            term *= half / k;
            double add = term * term;
            sum += add;
            if (add < sum * 1e-17) break;
        }

        return sum;
    }
}
