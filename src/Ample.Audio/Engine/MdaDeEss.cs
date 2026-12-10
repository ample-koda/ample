using Ample.Speech;

namespace Ample.Audio.Engine;

/// <summary>
/// The mda De-ess of Paul Kellett (MIT; elk-audio/mda-vst2, plugins/mdaDe-ess.cpp), ported sample for sample: the mid of the two channels is split by a
/// second-order one-pole crossover, the high band gets the HF drive, an envelope with a fixed attack and release follows it, and above the threshold the high
/// band is limited (the ratio is infinite) before the bands are added again. The result is mono: both outputs are the same, as in the original. The original
/// clears tiny filter and envelope state at the end of each host block; this port does it every <see cref="Block"/> frames of the take, so a range plays as
/// the whole take does. The <c>model mda</c> of the deesser block; checked against the compiled original (spec-tests/deesser-mda/cases.json).
/// </summary>
public sealed class MdaDeEss
{
    /// <summary>The host block of the original: its state is cleared of tiny values every this many frames of the take.</summary>
    public const int Block = 64;

    private const float Attack = 0.01f, Release = 0.992f;
    private readonly float threshold, filter, drive;
    private float f1, f2, env;

    /// <summary>Makes the de-esser from the values of the block.</summary>
    /// <param name="thresholdDb">The threshold, -60 to 0 dB (the original's Thresh).</param>
    /// <param name="frequencyHz">The split, 1000 to 12000 Hz on the original's scale (its Freq; the corner is not tied to the sample rate).</param>
    /// <param name="driveDb">The gain of the high band before the envelope, -20 to 20 dB (the original's HF Drive).</param>
    public MdaDeEss(double thresholdDb, double frequencyHz, double driveDb)
    {
        // the knobs of the original (0..1) as setParameter has them, then its own formulas in floats
        float p1 = (float)((Math.Clamp(thresholdDb, -60, 0) + 60) / 60.0);
        float p2 = (float)((Math.Clamp(frequencyHz, 1000, 12000) - 1000) / 11000.0);
        float p3 = (float)((Math.Clamp(driveDb, -20, 20) + 20) / 40.0);
        threshold = Pow10((3f * p1) - 3f);
        filter = 0.05f + (0.94f * p2 * p2);
        drive = Pow10((2f * p3) - 1f);
    }

    /// <summary>Gets the threshold, the corner and the drive as the original works them out (the float bits are checked against it).</summary>
    public (float Threshold, float Filter, float Drive) Coefficients => (threshold, filter, drive);

    // pow(10.0f, x) of the original: glibc's powf, correctly rounded; the correctly rounded double rounded to a float gives the same bits for these values
    private static float Pow10(float x) => (float)DeterministicMath.Exp10(x);

    /// <summary>Clears the state.</summary>
    public void Reset() => f1 = f2 = env = 0f;

    /// <summary>Runs frames of the take; the state is cleared of tiny values where a block of <see cref="Block"/> frames of the take ends.</summary>
    /// <param name="left">The left input (-1 to 1).</param>
    /// <param name="right">The right input (the left again for a mono sound).</param>
    /// <param name="output">The result (one channel: both outputs of the original are this).</param>
    /// <param name="takeFrame">The frame of the take of the first sample.</param>
    public void Process(ReadOnlySpan<float> left, ReadOnlySpan<float> right, Span<float> output, long takeFrame)
    {
        for (int i = 0; i < output.Length; i++) output[i] = Step(left[i], right[i], takeFrame + i);
    }

    /// <summary>One frame: the left and right input at a frame of the take, the mono result.</summary>
    /// <param name="left">The left input.</param>
    /// <param name="right">The right input.</param>
    /// <param name="takeFrame">The frame of the take.</param>
    /// <returns>The result.</returns>
    public float Step(float left, float right, long takeFrame)
    {
        float tmp = 0.5f * (left + right);
        f1 = ((1f - filter) * f1) + (filter * tmp);
        tmp -= f1;
        f2 = ((1f - filter) * f2) + (filter * tmp);
        tmp = drive * (tmp - f2);
        env = tmp > env ? env + (Attack * (tmp - env)) : env * Release;
        float y = env > threshold ? f1 + f2 + (tmp * (threshold / env)) : f1 + f2 + tmp;
        if ((takeFrame + 1) % Block == 0) Flush();
        return y;
    }

    /// <summary>Gets or sets the state (the two filter memories and the envelope) as float bits, for a Pulse checkpoint.</summary>
    public (float F1, float F2, float Env) State
    {
        get => (f1, f2, env);
        set => (f1, f2, env) = value;
    }

    // the end of a host block in the original
    private void Flush()
    {
        if (Math.Abs(f1) < 1.0e-10) f1 = f2 = 0f;
        if (Math.Abs(env) < 1.0e-10) env = 0f;
    }

    /// <summary>The block on whole channels of 16-bit samples (Build): one or two channels in, the same number out.</summary>
    /// <param name="channels">The channels.</param>
    /// <param name="thresholdDb">The threshold in dB.</param>
    /// <param name="frequencyHz">The split in Hz.</param>
    /// <param name="driveDb">The HF drive in dB.</param>
    /// <returns>The channels, each the mono result.</returns>
    public static short[][] Render(short[][] channels, double thresholdDb, double frequencyHz, double driveDb)
    {
        ArgumentNullException.ThrowIfNull(channels);
        int n = channels[0].Length;
        float[] l = new float[n], r = new float[n], y = new float[n];
        short[] second = channels.Length > 1 ? channels[1] : channels[0];
        for (int i = 0; i < n; i++)
        {
            l[i] = channels[0][i] / 32768f;
            r[i] = second[i] / 32768f;
        }

        new MdaDeEss(thresholdDb, frequencyHz, driveDb).Process(l, r, y, 0);
        short[] mono = new short[n];
        for (int i = 0; i < n; i++) mono[i] = ToShort(y[i]);
        return channels.Length > 1 ? [mono, [.. mono]] : [mono];
    }

    /// <summary>A result as a 16-bit sample: times 32768, rounded half away from zero, held to the 16-bit range.</summary>
    /// <param name="y">The float sample.</param>
    /// <returns>The sample.</returns>
    public static short ToShort(float y) => (short)Math.Clamp(Math.Round(y * 32768.0, MidpointRounding.AwayFromZero), short.MinValue, short.MaxValue);
}
