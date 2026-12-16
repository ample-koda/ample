using Ample.Speech;

namespace Ample.Audio.Engine;

/// <summary>
/// The mda RePsycho! of Paul Kellett (MIT; elk-audio/mda-vst2, plugins/mdaRePsycho!.cpp), ported sample for sample: when the sum of the two channels
/// rises above the threshold and the hold has passed, it records the sound from that point and plays it back slower (lower), with a fade-in of 80
/// samples and a gain that decays or grows per sample; low quality plays the sum of the channels without interpolation, high quality each channel with
/// linear interpolation. It counts samples, not time, as the original does (a chunk is at most 22050 samples). The original clears its crossfade start
/// value at the start of each host block; this port does it every <see cref="Block"/> frames of the take, so a range plays as the whole take does.
/// The <c>method repsycho</c> of the pitch block; checked against the compiled original (spec-tests/pitch-repsycho/cases.json).
/// </summary>
public sealed class MdaRePsycho
{
    /// <summary>The host block of the original: the value a chunk fades in from is cleared at the start of every this many frames of the take.</summary>
    public const int Block = 64;

    /// <summary>The longest chunk in samples (the buffer of the original).</summary>
    public const int Size = 22050;

    private readonly float threshold, envelope, tune, wet, dry;
    private readonly int hold;
    private readonly bool high;

    // +1: with tune 0 the original reads one float past its buffer (times 0); here that float is always 0
    private readonly float[] buffer = new float[Size + 1], buffer2 = new float[Size + 1];
    private float x, x2, xx, xx2, gain;
    private int time = Size + 1;

    /// <summary>Makes the effect from the values of the block.</summary>
    /// <param name="semitones">The tune, -24 to 0 semitones (the original's Tune in whole semitones plus Fine).</param>
    /// <param name="decayPercent">The decay, -50 to 50 % (the original's Decay: below 0 the chunk fades, above 0 it grows).</param>
    /// <param name="thresholdDb">The trigger threshold, -30 to 0 dB (on the sum of the two channels, as the original).</param>
    /// <param name="holdMs">The shortest chunk, 10 to 260 ms at 44.1 kHz (the original counts 441 to 11466 samples).</param>
    /// <param name="mixPercent">The mix, 0 to 100 % (equal power, as the original).</param>
    /// <param name="highQuality">High quality: each channel with interpolation; low: the sum of the channels in both outputs.</param>
    public MdaRePsycho(double semitones, double decayPercent, double thresholdDb, double holdMs, double mixPercent, bool highQuality)
    {
        (float p1, float p2, float p3, float p4, float p5, float p6) = Knobs(semitones, decayPercent, thresholdDb, holdMs, mixPercent);
        high = highQuality;
        hold = 441 + (int)(0.5 * Size * p5);
        threshold = (float)DeterministicMath.Exp10((1.5 * p1) - 1.5);
        double e = p2 - 0.5, e5 = e * e * e * e * e;
        envelope = p2 > 0.5f ? (float)(1.0 + (0.003 * e5)) : (float)(1.0 + (0.025 * e5));
        float t = (float)(((int)(p3 * 24.0) - 24.0 + (p6 - 1.0)) / 24.0);
        tune = (float)DeterministicMath.Exp10(0.60206 * t);
        wet = (float)(0.5 * Math.Sqrt(p4));
        dry = (float)Math.Sqrt(1.0 - p4);
        if (high) wet = (float)(wet * 2.0);
    }

    /// <summary>The values of the block that the effect reads; none of them may be a curve.</summary>
    public static readonly string[] ValueNames = ["semitones", "decay", "threshold", "hold", "mix", "quality"];

    /// <summary>Makes the effect from the text of a pitch block with method repsycho (the template's defaults where the block writes nothing).</summary>
    /// <param name="text">The value of a parameter by name.</param>
    /// <returns>The effect.</returns>
    public static MdaRePsycho Of(Func<string, string> text)
    {
        ArgumentNullException.ThrowIfNull(text);
        static double Value(string written, int fallback) => Ample.Language.Decibels.Hundredths(written, fallback) / 100.0;
        return new MdaRePsycho(
            Value(text("semitones"), 0), Value(text("decay"), 0), Value(text("threshold"), -1200), Value(text("hold"), 10000), Value(text("mix"), 10000),
            text("quality") != "low");
    }

    /// <summary>Gets the threshold, envelope, tune, wet (before high quality doubles it) and dry as the original works them out, and the hold in samples.</summary>
    public (float Threshold, float Envelope, float Tune, float Wet, float Dry, int Hold) Coefficients => (threshold, envelope, tune, high ? wet / 2f : wet, dry, hold);

    /// <summary>The knobs of the original (0 to 1) for AMPLE's values; the corpus harness maps them the same way.</summary>
    /// <param name="semitones">The tune.</param>
    /// <param name="decayPercent">The decay.</param>
    /// <param name="thresholdDb">The threshold.</param>
    /// <param name="holdMs">The hold.</param>
    /// <param name="mixPercent">The mix.</param>
    /// <returns>Thresh, Decay, Tune, Mix, Hold and Fine.</returns>
    public static (float P1, float P2, float P3, float P4, float P5, float P6) Knobs(double semitones, double decayPercent, double thresholdDb, double holdMs, double mixPercent)
    {
        double s = Math.Clamp(semitones, -24, 0), whole = Math.Ceiling(s);
        float p3 = whole >= 0 ? 1f : (float)((whole + 24.0 + 0.5) / 24.0);
        float p6 = (float)(1.0 + (s - whole));
        float p2 = (float)((Math.Clamp(decayPercent, -50, 50) / 100.0) + 0.5);
        float p1 = (float)((Math.Clamp(thresholdDb, -30, 0) + 30.0) / 30.0);
        float p5 = (float)Math.Clamp(((holdMs * 44.1) - 441.0) / 11025.0, 0, 1);
        float p4 = (float)(Math.Clamp(mixPercent, 0, 100) / 100.0);
        return (p1, p2, p3, p4, p5, p6);
    }

    /// <summary>Clears the state.</summary>
    public void Reset()
    {
        Array.Clear(buffer);
        Array.Clear(buffer2);
        x = x2 = xx = xx2 = gain = 0f;
        time = Size + 1;
    }

    /// <summary>One frame at a frame of the take: the left and right input (-1 to 1), the left and right result.</summary>
    /// <param name="a">The left input.</param>
    /// <param name="b">The right input (the left again for a mono sound).</param>
    /// <param name="takeFrame">The frame of the take.</param>
    /// <returns>The two outputs.</returns>
    public (float Left, float Right) Step(float a, float b, long takeFrame)
    {
        if (takeFrame % Block == 0) x = x2 = 0f;   // the locals of processReplacing start at 0 in every host block
        if (a + b > threshold && time > hold)
        {
            gain = 1f;
            time = 0;
        }

        int ti = time;
        if (ti < Size)
        {
            if (high)
            {
                buffer[ti] = a;
                buffer2[ti] = b;
                if (ti < 80)
                {
                    if (ti == 0) (xx, xx2) = (x, x2);
                    x = buffer[(int)(ti * tune)];
                    x2 = buffer2[(int)(ti * tune)];
                    x = (float)((xx * (1.0 - (0.0125 * ti))) + (x * 0.0125 * ti));
                    x2 = (float)((xx2 * (1.0 - (0.0125 * ti))) + (x2 * 0.0125 * ti));
                }
                else
                {
                    float it1 = ti * tune;
                    int of1 = (int)it1, of2 = of1 + 1;
                    it1 -= of1;
                    float it2 = (float)(1.0 - it1);
                    x = (it2 * buffer[of1]) + (it1 * buffer[of2]);
                    x2 = (it2 * buffer2[of1]) + (it1 * buffer2[of2]);
                }
            }
            else
            {
                buffer[ti] = a + b;
                if (ti < 80)
                {
                    if (ti == 0) xx = x;
                    x = buffer[(int)(ti * tune)];
                    x = (float)((xx * (1.0 - (0.0125 * ti))) + (x * 0.0125 * ti));
                }
                else
                {
                    x = buffer[(int)(ti * tune)];
                }
            }

            time = ti + 1;
            gain *= envelope;
        }
        else
        {
            gain = 0f;
        }

        float c = (a * dry) + (x * gain * wet);
        float d = (b * dry) + ((high ? x2 : x) * gain * wet);
        return (c, d);
    }

    /// <summary>Takes the state of another (a knob was turned): the recorded chunk, its place, the gain and the crossfade values go on.</summary>
    /// <param name="old">The effect before the turn.</param>
    public void ContinueFrom(MdaRePsycho old)
    {
        ArgumentNullException.ThrowIfNull(old);
        Array.Copy(old.buffer, buffer, buffer.Length);
        Array.Copy(old.buffer2, buffer2, buffer2.Length);
        (x, x2, xx, xx2, gain, time) = (old.x, old.x2, old.xx, old.xx2, old.gain, old.time);
    }

    /// <summary>Saves the state (the two buffers, the crossfade values, the gain and the place in the chunk) into longs, float bits each.</summary>
    /// <returns>The state.</returns>
    public long[] SaveState()
    {
        long[] s = new long[(2 * (Size + 1)) + 6];
        for (int i = 0; i <= Size; i++)
        {
            s[i] = BitConverter.SingleToInt32Bits(buffer[i]);
            s[Size + 1 + i] = BitConverter.SingleToInt32Bits(buffer2[i]);
        }

        int at = 2 * (Size + 1);
        (s[at], s[at + 1], s[at + 2], s[at + 3], s[at + 4], s[at + 5]) =
            (Bits(x), Bits(x2), Bits(xx), Bits(xx2), Bits(gain), time);
        return s;
    }

    /// <summary>Puts a saved state back.</summary>
    /// <param name="s">The state from <see cref="SaveState"/>.</param>
    public void RestoreState(long[] s)
    {
        ArgumentNullException.ThrowIfNull(s);
        if (s.Length != (2 * (Size + 1)) + 6) throw new ArgumentException("not a state of the mda RePsycho!", nameof(s));
        for (int i = 0; i <= Size; i++)
        {
            buffer[i] = Float(s[i]);
            buffer2[i] = Float(s[Size + 1 + i]);
        }

        int at = 2 * (Size + 1);
        (x, x2, xx, xx2, gain, time) = (Float(s[at]), Float(s[at + 1]), Float(s[at + 2]), Float(s[at + 3]), Float(s[at + 4]), (int)s[at + 5]);
    }

    /// <summary>The block on whole channels of 16-bit samples (Build): one or two channels in, the same number out.</summary>
    /// <param name="channels">The channels.</param>
    /// <param name="effect">The effect, fresh.</param>
    /// <returns>The channels.</returns>
    public static short[][] Render(short[][] channels, MdaRePsycho effect)
    {
        ArgumentNullException.ThrowIfNull(channels);
        ArgumentNullException.ThrowIfNull(effect);
        int n = channels[0].Length;
        short[] second = channels.Length > 1 ? channels[1] : channels[0];
        short[] left = new short[n], right = new short[n];
        for (int i = 0; i < n; i++)
        {
            (float c, float d) = effect.Step(channels[0][i] / 32768f, second[i] / 32768f, i);
            left[i] = MdaRePsycho.ToShort(c);
            right[i] = MdaRePsycho.ToShort(d);
        }

        return channels.Length > 1 ? [left, right] : [left];
    }

    /// <summary>The block on float channels (ample 3): the same steps, the samples stay float (no rounding, no clamp).</summary>
    /// <param name="channels">The channels (1.0 is full scale).</param>
    /// <param name="effect">The effect, fresh.</param>
    /// <returns>The channels.</returns>
    public static float[][] RenderFloat(float[][] channels, MdaRePsycho effect)
    {
        ArgumentNullException.ThrowIfNull(channels);
        ArgumentNullException.ThrowIfNull(effect);
        int n = channels[0].Length;
        float[] second = channels.Length > 1 ? channels[1] : channels[0];
        float[] left = new float[n], right = new float[n];
        for (int i = 0; i < n; i++) (left[i], right[i]) = effect.Step(channels[0][i], second[i], i);
        return channels.Length > 1 ? [left, right] : [left];
    }

    /// <summary>A float sample of the original as a 16-bit sample: times 32768, rounded half away from zero, clamped (the same rule as the mda De-ess).</summary>
    /// <param name="y">The sample.</param>
    /// <returns>The 16-bit sample.</returns>
    public static short ToShort(float y) => (short)Math.Clamp(Math.Round(y * 32768.0, MidpointRounding.AwayFromZero), short.MinValue, short.MaxValue);

    private static long Bits(float v) => BitConverter.SingleToInt32Bits(v);

    private static float Float(long v) => BitConverter.Int32BitsToSingle((int)v);
}
