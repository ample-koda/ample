using Ample.Audio.Streaming;

namespace Ample.Stairway.Performance;

/// <summary>
/// The channel strip of a deck, like a DJ mixer (DJ-vibe pass): a three-band equaliser with a kill for each band
/// (low below 250 Hz, high above 2.5 kHz, mid in between) and ONE filter knob
/// (left of centre a low-pass, right of centre a high-pass, centre off). Everything is live: a value that is set from the screen or from a
/// transition moves the sound smoothly, per sample, never in a step. With every band at 1 and the knob at the centre the strip passes the sound
/// through untouched (it is bypassed, bit for bit). The audio thread allocates nothing.
/// </summary>
public sealed class DeckMixer : IStreamingEffect
{
    /// <summary>The edge between low and mid, in Hz.</summary>
    public const double LowEdge = 250;

    /// <summary>The edge between mid and high, in Hz.</summary>
    public const double HighEdge = 2500;

    /// <summary>The most a band is turned up (a little above neutral, like the knob of a mixer).</summary>
    public const double MaxBand = 1.5;

    private const int Update = 16;   // the filter coefficients are made again every this many samples
    private const double Smooth = 0.0015;   // the per-sample step of every parameter towards its target (about 14 ms)
    private readonly int rate;
    private readonly int channels;
    private readonly Biquad[] lowPass;   // each band edge is a Linkwitz-Riley filter: two Butterworth biquads, so the bands meet in phase and a kill really removes the band
    private readonly Biquad[] midHigh;
    private readonly Biquad[] midLow;
    private readonly Biquad[] highPass;
    private readonly Biquad[] knob;
    private long lowBits = BitConverter.DoubleToInt64Bits(1);
    private long midBits = BitConverter.DoubleToInt64Bits(1);
    private long highBits = BitConverter.DoubleToInt64Bits(1);
    private long knobBits = BitConverter.DoubleToInt64Bits(0);
    private long echoBits = BitConverter.DoubleToInt64Bits(0);
    private int echoFrames;
    private readonly double[] echoLine;
    private int echoAt;
    private double echoNow;
    private int echoHold;
    private int faults;
    private double lowNow = 1, midNow = 1, highNow = 1, knobNow;
    private int counter;
    private bool knobHigh;
    private double knobCutoff = double.NaN;

    /// <summary>Initializes a new instance of the <see cref="DeckMixer"/> class.</summary>
    /// <param name="sampleRate">The sample rate.</param>
    /// <param name="channelCount">The channels.</param>
    public DeckMixer(int sampleRate, int channelCount)
    {
        rate = Math.Max(8000, sampleRate);
        channels = Math.Max(1, channelCount);
        echoLine = new double[(rate * channels * 2)];
        lowPass = new Biquad[channels];
        midHigh = new Biquad[channels];
        midLow = new Biquad[channels];
        highPass = new Biquad[channels];
        knob = new Biquad[channels];
        for (int c = 0; c < channels; c++)
        {
            lowPass[c] = new Biquad();
            midHigh[c] = new Biquad();
            midLow[c] = new Biquad();
            highPass[c] = new Biquad();
            knob[c] = new Biquad();
            knob[c].Single();
            lowPass[c].Set(false, LowEdge, 0.7071, rate);
            midHigh[c].Set(true, LowEdge, 0.7071, rate);
            midLow[c].Set(false, HighEdge, 0.7071, rate);
            highPass[c].Set(true, HighEdge, 0.7071, rate);
        }
    }

    /// <inheritdoc/>
    public string BlockType => "mixer";

    /// <inheritdoc/>
    public bool Exact => false;

    /// <inheritdoc/>
    public int LatencyFrames => 0;

    /// <summary>Gets or sets the gain of the low band (0 is the kill, 1 neutral, up to <see cref="MaxBand"/>).</summary>
    public double Low
    {
        get => BitConverter.Int64BitsToDouble(Interlocked.Read(ref lowBits));
        set
        {
            if (Refused(value)) return;
            Interlocked.Exchange(ref lowBits, BitConverter.DoubleToInt64Bits(Math.Clamp(value, 0, MaxBand)));
        }
    }

    /// <summary>Gets or sets the gain of the mid band.</summary>
    public double Mid
    {
        get => BitConverter.Int64BitsToDouble(Interlocked.Read(ref midBits));
        set
        {
            if (Refused(value)) return;
            Interlocked.Exchange(ref midBits, BitConverter.DoubleToInt64Bits(Math.Clamp(value, 0, MaxBand)));
        }
    }

    /// <summary>Gets or sets the gain of the high band.</summary>
    public double High
    {
        get => BitConverter.Int64BitsToDouble(Interlocked.Read(ref highBits));
        set
        {
            if (Refused(value)) return;
            Interlocked.Exchange(ref highBits, BitConverter.DoubleToInt64Bits(Math.Clamp(value, 0, MaxBand)));
        }
    }

    /// <summary>Gets or sets the filter knob, -1 (a low-pass at its darkest) to 1 (a high-pass at its thinnest), 0 off.</summary>
    public double Filter
    {
        get => BitConverter.Int64BitsToDouble(Interlocked.Read(ref knobBits));
        set
        {
            if (Refused(value)) return;
            Interlocked.Exchange(ref knobBits, BitConverter.DoubleToInt64Bits(Math.Clamp(value, -1, 1)));
        }
    }

    /// <summary>Gets or sets the echo send, 0 to 1: what the deck plays goes into an echo (about 0.75 s at most) that rings on after the send is closed.</summary>
    public double Echo
    {
        get => BitConverter.Int64BitsToDouble(Interlocked.Read(ref echoBits));
        set
        {
            if (Refused(value)) return;
            Interlocked.Exchange(ref echoBits, BitConverter.DoubleToInt64Bits(Math.Clamp(value, 0, 1)));
        }
    }

    /// <summary>Gets or sets the length of the echo in frames (up to a second).</summary>
    public int EchoFrames
    {
        get => Volatile.Read(ref echoFrames);
        set => Volatile.Write(ref echoFrames, Math.Clamp(value, 0, rate));
    }

    /// <summary>Gets how many times a sample came out of the strip that was not a finite number (the strip then reset its filters and passed the dry sound).</summary>
    public int Faults => Volatile.Read(ref faults);

    /// <summary>Makes the smoothed low gain a NaN, as a fault would (a test).</summary>
    internal void PoisonForTest() => lowNow = double.NaN;

    // a value that is not a finite number is refused (the old one stays) and counted: Math.Clamp lets a NaN through, and smoothing it would poison the strip for good
    private bool Refused(double value)
    {
        if (double.IsFinite(value)) return false;
        Interlocked.Increment(ref faults);
        return true;
    }

    /// <summary>The cut-off of the filter knob for a place of the knob (a low-pass from 20 kHz down to 120 Hz on the left, a high-pass from 20 Hz up to 5 kHz on the right).</summary>
    /// <param name="knobValue">The knob, -1 to 1.</param>
    /// <returns>The cut-off in Hz, and whether it is a high-pass; 0 when the knob is off.</returns>
    public static (double Hz, bool HighPass) CutoffOf(double knobValue)
    {
        double k = Math.Clamp(knobValue, -1, 1);
        if (Math.Abs(k) < 0.02) return (0, false);
        return k < 0 ? (20000 * Math.Pow(120.0 / 20000, -k), false) : (20 * Math.Pow(5000.0 / 20, k), true);
    }

    /// <inheritdoc/>
    public void Process(Span<int> interleaved, int frames)
    {
        double lowTarget = Low, midTarget = Mid, highTarget = High, knobTarget = Filter, echoTarget = Echo;
        int delay = EchoFrames;
        int length = echoLine.Length / channels;
        for (int f = 0; f < frames; f++)
        {
            lowNow += (lowTarget - lowNow) * Smooth;
            midNow += (midTarget - midNow) * Smooth;
            highNow += (highTarget - highNow) * Smooth;
            knobNow += (knobTarget - knobNow) * Smooth;
            echoNow += (echoTarget - echoNow) * Smooth * 4;
            if (counter++ % Update == 0) Retune();
            if (echoNow > 0.001) echoHold = delay * 8;   // after the send closes the echo is kept going for eight repeats (each is 0.55 of the one before)
            else if (echoHold > 0) echoHold--;
            bool echoing = delay > 0 && (echoNow > 0.001 || echoHold > 0);
            bool neutral = !echoing && Math.Abs(lowNow - 1) < 1e-4 && Math.Abs(midNow - 1) < 1e-4 && Math.Abs(highNow - 1) < 1e-4 && knobCutoff == 0;
            int read = (((echoAt - delay) % length) + length) % length;
            for (int c = 0; c < channels; c++)
            {
                int i = (f * channels) + c;
                double x = interleaved[i];
                double low = lowPass[c].Next(x);
                double mid = midLow[c].Next(midHigh[c].Next(x));
                double high = highPass[c].Next(x);
                if (neutral)
                {
                    knob[c].Next(x);   // keep the states warm
                    continue;
                }

                double y = (low * lowNow) + (mid * midNow) + (high * highNow);
                if (knobCutoff > 0) y = knob[c].Next(y);
                if (echoing)
                {
                    double wet = echoLine[(read * channels) + c];
                    echoLine[(echoAt * channels) + c] = (y * echoNow) + (wet * 0.55);   // the echo: what comes back goes round again, a little quieter
                    y += wet * 0.8;
                }

                if (!double.IsFinite(y))
                {
                    // a filter state that went wrong would make this deck silent for good (a NaN becomes 0 as a sample): start the filters again and let the dry sound through
                    Interlocked.Increment(ref faults);
                    Reset();
                    y = x;
                }

                interleaved[i] = (int)Math.Clamp(y, int.MinValue, int.MaxValue);
            }

            echoAt = (echoAt + 1) % length;
        }
    }

    /// <inheritdoc/>
    public void Reset()
    {
        for (int c = 0; c < channels; c++)
        {
            lowPass[c].Clear();
            midHigh[c].Clear();
            midLow[c].Clear();
            highPass[c].Clear();
            knob[c].Clear();
        }

        Array.Clear(echoLine);
        echoHold = 0;
        lowNow = Low;   // the smoothed values start again from where the targets are
        midNow = Mid;
        highNow = High;
        knobNow = Filter;
        echoNow = 0;
    }

    private void Retune()
    {
        (double hz, bool high) = CutoffOf(knobNow);
        if (hz == 0)
        {
            knobCutoff = 0;
            return;
        }

        if (hz == knobCutoff && high == knobHigh) return;
        knobCutoff = hz;
        knobHigh = high;
        for (int c = 0; c < channels; c++) knob[c].Set(high, hz, 0.9, rate);
    }

    private sealed class Biquad
    {
        private double b0 = 1, b1, b2, a1, a2, z1, z2, w1, w2;
        private bool twice = true;   // two stages in a row (24 dB per octave, a Linkwitz-Riley edge) unless it is the filter knob (12 dB)

        public void Single() => twice = false;

        public void Set(bool highPass, double hz, double q, int sampleRate)
        {
            double w = 2 * Math.PI * Math.Min(hz, sampleRate * 0.45) / sampleRate;
            double cos = Math.Cos(w), alpha = Math.Sin(w) / (2 * q), a0 = 1 + alpha;
            double c = highPass ? (1 + cos) / 2 : (1 - cos) / 2;
            b0 = c / a0;
            b1 = (highPass ? -(1 + cos) : 1 - cos) / a0;
            b2 = c / a0;
            a1 = -2 * cos / a0;
            a2 = (1 - alpha) / a0;
        }

        public double Next(double x)
        {
            double y = (b0 * x) + z1;
            z1 = (b1 * x) - (a1 * y) + z2;
            z2 = (b2 * x) - (a2 * y);
            if (!twice) return y;
            double v = (b0 * y) + w1;
            w1 = (b1 * y) - (a1 * v) + w2;
            w2 = (b2 * y) - (a2 * v);
            return v;
        }

        public void Clear() => z1 = z2 = w1 = w2 = 0;
    }
}
