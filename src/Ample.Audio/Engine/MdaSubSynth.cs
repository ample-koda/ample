// Port of mdaSubSynth.cpp of mda-vst2 (https://github.com/elk-audio/mda-vst2, commit 8ea6ef9), MIT licence:
// Copyright (c) 2008 Paul Kellett, (c) 2019 Elk Audio (see THIRD-PARTY-NOTICES.md for the whole licence text).
using Ample.Speech;

namespace Ample.Audio.Engine;

/// <summary>
/// The mda SubSynth of Paul Kellett: a sub-octave generator for kick and bass. The two sides are summed and low-passed (two one-pole stages); that signal is
/// turned into a square (distort), divided by two (divide), inverted and divided (invert) or used to key a sine oscillator with its own release (oscillator);
/// the result is low-passed again and mixed in under the dry sound. The arithmetic is the original's, in float; the four filter memories are cleared when
/// tiny at the end of a host block of 64 frames counted from frame 0 of the take, as the reference harness feeds the original (tools/mda-reference). A knob
/// change restarts the octave divider (the original's setParameter does). Exact against the compiled original: tests/Ample.Audio.Tests/MdaReferenceTests.cs.
/// </summary>
internal sealed class MdaSubSynthCore
{
    private const int Block = 64;

    private float f1, f2, f3, f4;   // the filter memories
    private float filti, filto, thr, rls, dry, wet, dvd, phs, env, phi, dphi;
    private int typ;
    private int left;

    /// <summary>Makes the effect with the original's six knobs (0..1): type, level, tune, dry mix, thresh and release.</summary>
    /// <param name="knobs">The six knobs.</param>
    public MdaSubSynthCore(float[] knobs)
    {
        Set(knobs);
    }

    /// <summary>Takes new knob values (the original's setParameter): the octave divider restarts, the filter memories, phase and envelope are kept.</summary>
    /// <param name="knobs">Type, level, tune, dry mix, thresh and release, 0..1.</param>
    public void Set(float[] knobs)
    {
        float k0 = knobs[0], k1 = knobs[1], k2 = knobs[2], k3 = knobs[3], k4 = knobs[4], k5 = knobs[5];
        dvd = 1.0f;
        phs = 1.0f;
        typ = (int)(3.5 * k0);
        filti = typ == 3 ? 0.018f : (float)DeterministicMath.Exp10(-3.0 + (2.0 * k2));
        filto = 1.0f - filti;
        wet = k1;
        dry = k3;
        thr = (float)DeterministicMath.Exp10(-3.0 + (3.0 * k4));
        rls = (float)(1.0 - DeterministicMath.Exp10(-2.0 - (3.0 * k5)));
        dphi = (float)(0.456159 * DeterministicMath.Exp10(-2.5 + (1.5 * k2)));
    }

    /// <summary>
    /// The correctly rounded float of sin(x): the same bits as <c>(float)DeterministicMath.Sin(x)</c>, without the double-double series (tens of microseconds a call,
    /// 95 s for 48 s of audio). The result never depends on the library, see the comment in <see cref="SineOfFloatChecked(float, double, out bool)"/>.
    /// </summary>
    internal static float SineOfFloat(float x) => SineOfFloatChecked(x, out _);

    /// <summary>The same as <see cref="SineOfFloat"/>; <paramref name="exact"/> tells whether the exact routine had to be used (for the tests).</summary>
    internal static float SineOfFloatChecked(float x, out bool exact) => SineOfFloatChecked(x, Math.Sin(x), out exact);

    /// <summary>The guard with the value of the library given (the tests feed a value that is a few units off).</summary>
    internal static float SineOfFloatChecked(float x, double libraryValue, out bool exact)
    {
        // An exception to the rule "no library function in code whose bytes must match on every machine", with a proof. Math.Sin of a double is a library call, and
        // the libraries (glibc, the Windows CRT, arm64) may differ in the last bits; we assume a worst-case error of 4 units in the last place of a double, that is
        // 4 * 2^-52 = 8.9e-16 relative (glibc and the CRT promise 1 ulp or better; 4 is a generous margin). The float is then taken from that double, and it is the
        // correctly rounded float of the true sine when the double is farther than that error from the midpoint of two floats. The guard asks for 1e-12 relative,
        // about 4,500 units in the last place of a double: a margin of more than 1,000 times the assumed worst case. Only 3,365 of the floats from 0 to 2 pi come closer
        // to a midpoint than that, and for them (and in every other case where the double is that close) the exact double-double routine decides. So on every platform
        // the answer is the correctly rounded float, as with DeterministicMath alone, and a library that is better or worse than assumed only changes how often the
        // fallback runs, never the bits.
        double s = libraryValue;
        float f = (float)s;
        double tol = (Math.Abs(s) * 1e-12) + 1e-300;
        double up = (f + (double)MathF.BitIncrement(f)) * 0.5;
        double down = (f + (double)MathF.BitDecrement(f)) * 0.5;
        if (up - s > tol && s - down > tol)
        {
            exact = false;
            return f;
        }

        exact = true;
        return (float)DeterministicMath.Sin(x);
    }

    /// <summary>Plays frames (a 16-bit sample / 32768 in, floats out).</summary>
    /// <param name="inL">The left input.</param>
    /// <param name="inR">The right input.</param>
    /// <param name="outL">The left output.</param>
    /// <param name="outR">The right output.</param>
    /// <param name="last">Whether these are the last frames of the take (its last host block may be short).</param>
    public void Process(ReadOnlySpan<float> inL, ReadOnlySpan<float> inR, Span<float> outL, Span<float> outR, bool last = false)
    {
        int n = inL.Length;
        for (int i = 0; i < n; i++)
        {
            if (left == 0) left = Block;
            float a = inL[i], b = inR[i];
            f1 = (filto * f1) + (filti * (a + b));
            f2 = (filto * f2) + (filti * f1);

            float sub = f2;
            if (sub > thr) sub = 1.0f;
            else if (sub < -thr) sub = -1.0f;
            else sub = 0.0f;

            if ((sub * dvd) < 0)   // octave divider
            {
                dvd = -dvd;
                if (dvd < 0.0f) phs = -phs;
            }

            if (typ == 1) sub = phs * sub;   // divide
            if (typ == 2) sub = (float)(phs * f2 * 2.0);   // invert
            if (typ == 3)   // oscillator
            {
                if (f2 > thr) env = 1.0f;
                else env *= rls;
                sub = (float)(env * SineOfFloat(phi));
                phi = (phi + dphi) % 6.283185f;
            }

            f3 = (filto * f3) + (filti * sub);
            f4 = (filto * f4) + (filti * f3);
            outL[i] = (a * dry) + (f4 * wet);
            outR[i] = (b * dry) + (f4 * wet);

            left--;
            if (left == 0 || (last && i == n - 1))
            {
                End();
                left = 0;
            }
        }
    }

    /// <summary>A fresh effect made at a frame of the take: its host blocks end where the build's do.</summary>
    /// <param name="takeFrame">The frame of the take it starts at.</param>
    public void StartAt(long takeFrame)
    {
        int into = (int)(takeFrame % Block);
        if (into != 0) left = Block - into;
    }

    // the end of a host block: a memory that is tiny (a denormal) is cleared
    private void End()
    {
        if (Math.Abs(f1) < 1.0e-10) f1 = 0.0f;
        if (Math.Abs(f2) < 1.0e-10) f2 = 0.0f;
        if (Math.Abs(f3) < 1.0e-10) f3 = 0.0f;
        if (Math.Abs(f4) < 1.0e-10) f4 = 0.0f;
    }

    /// <summary>The number of values <see cref="Save"/> writes.</summary>
    internal const int StateLength = 9;

    /// <summary>Writes what changes while it plays: the filter memories, the divider, the oscillator phase and envelope, and the place in the host block.</summary>
    /// <param name="state">At least <see cref="StateLength"/> values.</param>
    public void Save(Span<long> state)
    {
        ReadOnlySpan<float> v = [f1, f2, f3, f4, dvd, phs, phi, env];
        for (int i = 0; i < 8; i++) state[i] = BitConverter.SingleToInt32Bits(v[i]);
        state[8] = left;
    }

    /// <summary>Puts back what <see cref="Save"/> wrote.</summary>
    /// <param name="state">The saved values.</param>
    public void Load(ReadOnlySpan<long> state)
    {
        Span<float> v = stackalloc float[8];
        for (int i = 0; i < 8; i++) v[i] = BitConverter.Int32BitsToSingle((int)state[i]);
        (f1, f2, f3, f4, dvd, phs, phi, env) = (v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7]);
        left = (int)state[8];
    }
}

/// <summary>The <c>mda-subsynth</c> block: <see cref="MdaSubSynthCore"/> over the whole take, always stereo out.</summary>
internal sealed class MdaSubSynthRenderer : ExtraEffect
{
    /// <summary>The block type.</summary>
    internal const string Type = "mda-subsynth";

    /// <summary>
    /// The texts of the original's program ("Sub Bass Synthesizer"): type 0 (distort), level 0.3, tune 0.6, dry mix 1.0, thresh 0.6, release 0.65.
    /// Tune and release are given at 44.1 kHz, as the original shows them.
    /// </summary>
    internal static readonly string[] DefaultText = ["distort", "30 %", "80 Hz", "100 %", "-24 dB", "140 ms"];

    /// <summary>The names of the types, in the order of the original's type knob.</summary>
    internal static readonly string[] Types = ["distort", "divide", "invert", "oscillator"];

    private const double Ln10 = 2.302585092994046;

    public override string BlockType => Type;

    public override string Version => "1";

    public override string Determinism => "exact";

    private static string Cut(string text, string unit) => text.EndsWith(unit, StringComparison.Ordinal) ? text[..^unit.Length].Trim() : text;

    private static float Percent(string text) => (float)(Math.Clamp(MdaPianoRenderer.Number(text, 0), 0, 100) / 100);

    /// <summary>The 0..1 knob of the tune in Hz at a rate: the inverse of the original's display, 0.0726 * rate * 10^(-2.5 + 1.5 * knob).</summary>
    /// <param name="hz">The frequency.</param>
    /// <param name="rate">The rate.</param>
    /// <returns>The knob.</returns>
    internal static float KnobOfHz(double hz, int rate)
    {
        if (!(hz > 0)) return 0f;
        double k = ((MdaPianoRenderer.Ln(hz / (0.0726 * rate)) / Ln10) + 2.5) / 1.5;
        return (float)Math.Clamp(k, 0, 1);
    }

    /// <summary>The 0..1 knob of the release in ms at a rate: the inverse of the original's display, -301.03 / (rate * log10(release)).</summary>
    /// <param name="ms">The time.</param>
    /// <param name="rate">The rate.</param>
    /// <returns>The knob.</returns>
    internal static float KnobOfMs(double ms, int rate)
    {
        if (!(ms > 0)) return 0f;
        double one = 1.0 - DeterministicMath.Exp10(-301.03 / (rate * ms));   // 10^(-2 - 3 * knob)
        if (!(one > 0)) return 1f;
        double k = ((-MdaPianoRenderer.Ln(one) / Ln10) - 2.0) / 3.0;
        return (float)Math.Clamp(k, 0, 1);
    }

    /// <summary>The six knobs of the block's options: type, level and dry mix in %, tune in Hz, threshold in dB and release in ms (the last two at the take's rate).</summary>
    /// <param name="written">The text of an option, or null or empty when it is not written.</param>
    /// <param name="rate">The rate of the take.</param>
    /// <returns>Six values.</returns>
    internal static float[] KnobsOf(Func<string, string?> written, int rate)
    {
        string Text(string name, int i) => written(name)?.Trim().Trim('"') is { Length: > 0 } t ? t : DefaultText[i];
        int type = Array.IndexOf(Types, Text("type", 0));
        return
        [
            ((type < 0 ? 0 : type) + 0.5f) / 3.5f,
            Percent(Text("level", 1)),
            KnobOfHz(MdaPianoRenderer.Number(Cut(Text("tune", 2), "Hz"), 80), rate),
            Percent(Text("dry", 3)),
            (float)((Math.Clamp(MdaPianoRenderer.Number(Text("threshold", 4), -24), -60, 0) + 60) / 60),
            KnobOfMs(MdaPianoRenderer.Number(Cut(Text("release", 5), "ms"), 140), rate),
        ];
    }

    /// <summary>A float of the plugin as the build writes it: times 32768, rounded half away from zero, clipped to 16 bits.</summary>
    /// <param name="x">The float.</param>
    /// <returns>The sample.</returns>
    internal static short ToSample(float x) => FixedAudio.Clip((long)Math.Round(x * 32768.0, MidpointRounding.AwayFromZero));

    protected override bool HasFloatPath => true;

    /// <inheritdoc />
    protected override IReadOnlyList<RenderOutput> ProcessFloat(RenderRequest r, CancellationToken cancellationToken)
    {
        // the core is float at 1.0 full scale: the take goes in and comes out as it is, without ToSample
        (float[] inL, float[] inR, int rate, _) = FloatInput(r);
        MdaSubSynthCore core = new(KnobsOf(name => r.Block.Parameters.FirstOrDefault(p => p.Name == name)?.Value, rate));
        int n = inL.Length;
        float[] outL = new float[n], outR = new float[n];
        const int Chunk = 4096;
        for (int at = 0; at < n; at += Chunk)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int m = Math.Min(Chunk, n - at);
            core.Process(inL.AsSpan(at, m), inR.AsSpan(at, m), outL.AsSpan(at, m), outR.AsSpan(at, m), at + m == n);
        }

        return Out(EncodeFloat(outL, outR, rate, true));
    }

    protected override IReadOnlyList<RenderOutput> Process(RenderRequest r, CancellationToken cancellationToken)
    {
        (short[] inL, short[] inR, int rate, _) = Input(r);
        MdaSubSynthCore core = new(KnobsOf(name => r.Block.Parameters.FirstOrDefault(p => p.Name == name)?.Value, rate));
        int n = inL.Length;
        short[] outL = new short[n], outR = new short[n];
        const int Chunk = 4096;
        float[] a = new float[Chunk], b = new float[Chunk], c = new float[Chunk], d = new float[Chunk];
        for (int at = 0; at < n; at += Chunk)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int m = Math.Min(Chunk, n - at);
            for (int i = 0; i < m; i++) (a[i], b[i]) = (inL[at + i] / 32768f, inR[at + i] / 32768f);
            core.Process(a.AsSpan(0, m), b.AsSpan(0, m), c.AsSpan(0, m), d.AsSpan(0, m), at + m == n);
            for (int i = 0; i < m; i++) (outL[at + i], outR[at + i]) = (ToSample(c[i]), ToSample(d[i]));
        }

        return Out(Encode(outL, outR, rate, true));
    }
}
