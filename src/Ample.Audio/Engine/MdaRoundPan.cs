// mda RoundPan, ported to C# for AMPLE from mdaRoundPan.cpp / mdaRoundPan.h of mda-vst2 (https://github.com/elk-audio/mda-vst2, plugins/, commit 8ea6ef97),
// MIT licence, Copyright (c) 2008 Paul Kellett, (c) 2021 Elk Audio (the licence is in LICENSES/mda-vst2.txt).
using System.Globalization;
using Ample.Speech;

namespace Ample.Audio.Engine;

/// <summary>
/// The mda RoundPan of Paul Kellett, the <c>pan</c> block's <c>model mda-roundpan</c>: the two channels are summed and placed on a circle round the listener,
/// left = -sin(x * ph - 0.7854), right = sin(x * ph + 0.7854) with x = 0.5 times the sum, and the angle ph turns by dphi each frame. The arithmetic is the original's,
/// in float, with the sines correctly rounded (<see cref="DeterministicMath"/>). The original wraps the angle once per host call; the port counts host blocks of
/// <see cref="Block"/> frames from frame 0 of the take, which is how the reference harness (tools/mda-reference) feeds the original.
/// Exact against the compiled original: spec-tests/mda/roundpan-reference.json, read by tests/Ample.Audio.Tests/MdaReferenceTests.cs.
/// </summary>
internal sealed class MdaRoundPanCore
{
    /// <summary>The host block of the reference: the angle is wrapped at its end.</summary>
    internal const int Block = 64;

    /// <summary>The number of values <see cref="Save"/> writes.</summary>
    internal const int StateLength = 4;

    private const float FourPi = 12.566371f;
    private const float X = 0.5f;
    private const float Y = 0.7854f;

    private float phi, dphi, ph;
    private long left;

    /// <summary>Makes the panner at a sample rate with the two knobs of the original (0..1): the start angle and the turn.</summary>
    /// <param name="sampleRate">The sample rate in Hz.</param>
    /// <param name="angle">The angle knob, 0.5 straight ahead (see <see cref="KnobsOf"/>).</param>
    /// <param name="turn">The turn knob, 0.5 stands still, 0.8 turns 286 degrees a second at 44.1 kHz.</param>
    public MdaRoundPanCore(int sampleRate, float angle, float turn)
    {
        phi = (float)(6.2831853 * (angle - 0.5));
        dphi = Speed(turn, sampleRate);
    }

    /// <summary>The angle step per frame for a turn knob (the original's setParameter(1)).</summary>
    internal static float Speed(float turn, int sampleRate)
    {
        if (turn > 0.55) return (float)(20.0 * (turn - 0.55) / sampleRate);
        if (turn < 0.45) return (float)(-20.0 * (0.45 - turn) / sampleRate);
        return 0.0f;
    }

    /// <summary>Plays one frame: the two inputs (a 16-bit sample / 32768) in, the two outputs as floats.</summary>
    public void Step(float inL, float inR, out float outL, out float outR)
    {
        if (left == 0)
        {
            ph = phi;
            left = Block;
        }

        float a = X * (inL + inR);
        float xp = X * ph;
        outL = a * -SinOf(xp - Y);
        outR = a * SinOf(xp + Y);
        ph = ph + dphi;
        left--;
        if (left == 0) End();
    }

    /// <summary>The margin of <see cref="NeedsExact"/>, as a fraction of one float step of the result (2^-20): far above the error of the C library sine.</summary>
    private const double MarginInUlps = 1.0 / (1 << 20);

    /// <summary>
    /// The sine of a float argument rounded to float: the float nearest to the correctly rounded sine (<see cref="DeterministicMath.Sin"/>, which is slow: double-double
    /// arithmetic). The C library sine is within about 2^-52 of its own size, so when it is not within <see cref="NeedsExact"/>'s margin of a rounding midpoint, its
    /// rounding is the rounding of the true value and the fast value is used; otherwise the exact one. The result is the same for every input.
    /// </summary>
    /// <param name="x">The argument, a float.</param>
    /// <returns>The sine, a float.</returns>
    internal static float SinOf(float x)
    {
        double s = Math.Sin(x);
        float f = (float)s;
        return NeedsExact(s, f) ? (float)DeterministicMath.Sin(x) : f;
    }

    /// <summary>
    /// True when the double sine <paramref name="s"/> lies within the margin of a midpoint between the float <paramref name="f"/> (its rounding) and a neighbour: the
    /// margin is <see cref="MarginInUlps"/> of one float step of <paramref name="f"/>, so it is relative to the result (near 0 it is tiny, near 1 it is about 2^-44).
    /// </summary>
    /// <param name="s">The double sine.</param>
    /// <param name="f">The float rounding of <paramref name="s"/>.</param>
    /// <returns>Whether the exact function has to decide the rounding.</returns>
    internal static bool NeedsExact(double s, float f)
    {
        double a = f, up = MathF.BitIncrement(f), down = MathF.BitDecrement(f);   // all exact in double
        double margin = Math.Max(up - a, a - down) * MarginInUlps;
        return Math.Abs(s - (a + up) / 2) <= margin || Math.Abs(s - (a + down) / 2) <= margin;
    }

    /// <summary>The argument generator of the shared check (xorshift32, the same steps in C# and in the browser twin test): the arguments of SinOf, in -13..13.</summary>
    /// <param name="count">How many arguments.</param>
    /// <returns>The arguments.</returns>
    internal static float[] SharedArguments(int count)
    {
        float[] x = new float[count];
        uint state = 2463534242u;
        for (int i = 0; i < count; i++)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            double u = state / 4294967296.0;
            x[i] = (float)(u * 26 - 13);
        }

        return x;
    }

    /// <summary>Moves a fresh panner to a frame of the take: the angle turns on to it, block by block, with no output.</summary>
    /// <param name="takeFrame">The frame of the take to be at next.</param>
    public void StartAt(long takeFrame)
    {
        for (long f = 0; f < takeFrame; f++)
        {
            if (left == 0)
            {
                ph = phi;
                left = Block;
            }

            ph = ph + dphi;
            left--;
            if (left == 0) End();
        }
    }

    /// <summary>Plays a whole take of 16-bit samples from frame 0, as the build's offline renderer does.</summary>
    /// <param name="knobsAngle">The angle knob (0..1).</param>
    /// <param name="knobsTurn">The turn knob (0..1).</param>
    /// <param name="sampleRate">The sample rate in Hz.</param>
    /// <param name="left">The left channel, 16-bit.</param>
    /// <param name="right">The right channel, 16-bit.</param>
    /// <returns>The two channels, 16-bit.</returns>
    public static (short[] Left, short[] Right) Render(float knobsAngle, float knobsTurn, int sampleRate, short[] left, short[] right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        if (right.Length != left.Length) throw new ArgumentException("the channels differ in length", nameof(right));
        MdaRoundPanCore core = new(sampleRate, knobsAngle, knobsTurn);
        short[] outL = new short[left.Length], outR = new short[left.Length];
        for (int i = 0; i < left.Length; i++)
        {
            core.Step(left[i] / 32768f, right[i] / 32768f, out float l, out float r);
            outL[i] = (short)ToSample(l);
            outR[i] = (short)ToSample(r);
        }

        return (outL, outR);
    }

    /// <summary>A float sample as the build writes it: times 32768, rounded half away from zero, clipped to 16 bits.</summary>
    /// <param name="x">The sample.</param>
    /// <returns>The 16-bit value.</returns>
    public static int ToSample(float x) => Math.Clamp((int)MathF.Round(x * 32768f, MidpointRounding.AwayFromZero), -32768, 32767);

    /// <summary>The two 0..1 knobs of the block from its written texts (the template defaults when left out): angle in degrees (-180..180), turn in % (0..100).</summary>
    /// <param name="angle">The text of angle, or null or empty for the default.</param>
    /// <param name="turn">The text of turn, or null or empty for the default.</param>
    /// <returns>The angle and the turn knob.</returns>
    public static (float Angle, float Turn) KnobsOf(string? angle, string? turn)
    {
        float a = 0.5f, t = 0.8f;
        if (Number(angle) is { } deg) a = (float)(0.5 + Math.Clamp(deg, -180, 180) / 360.0);
        if (Number(turn) is { } pct) t = (float)(Math.Clamp(pct, 0, 100) / 100.0);
        return (a, t);
    }

    /// <summary>A written number with its unit (deg or %) cut off; null when it is not a number.</summary>
    private static double? Number(string? text)
    {
        string t = (text ?? string.Empty).Trim().Trim('"').Trim();
        if (t.EndsWith("deg", StringComparison.Ordinal)) t = t[..^3].Trim();
        else if (t.EndsWith('%')) t = t[..^1].Trim();
        return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : null;
    }

    private void End()
    {
        float p = ph;
        if (p < 0.0f) p = p + FourPi;
        else if (p > FourPi) p = p - FourPi;
        phi = p;
    }

    /// <summary>Writes what changes while it plays: the kept angle, the running one, the step and the place in the host block (as longs for the state walk).</summary>
    /// <param name="state">The state, <see cref="StateLength"/> values.</param>
    public void Save(Span<long> state)
    {
        state[0] = BitConverter.SingleToInt32Bits(phi);
        state[1] = BitConverter.SingleToInt32Bits(ph);
        state[2] = left;
        state[3] = BitConverter.SingleToInt32Bits(dphi);
    }

    /// <summary>Puts back what <see cref="Save"/> wrote.</summary>
    /// <param name="state">The state, <see cref="StateLength"/> values.</param>
    public void Load(ReadOnlySpan<long> state)
    {
        phi = BitConverter.Int32BitsToSingle((int)state[0]);
        ph = BitConverter.Int32BitsToSingle((int)state[1]);
        left = state[2];
        dphi = BitConverter.Int32BitsToSingle((int)state[3]);
    }
}
