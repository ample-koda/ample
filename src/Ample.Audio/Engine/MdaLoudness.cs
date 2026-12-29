// Port of mdaLoudness.cpp of mda-vst2 (https://github.com/elk-audio/mda-vst2, commit 8ea6ef9), MIT licence:
// Copyright (c) 2008 Paul Kellett, (c) 2019 Elk Audio (see THIRD-PARTY-NOTICES.md for the whole licence text).
using Ample.Speech;

namespace Ample.Audio.Engine;

/// <summary>
/// The mda Loudness of Paul Kellett: an equal-loudness contour. When music is played quieter than it was mixed, the ear loses the lows (and some highs);
/// a negative loudness takes them out as the ear would at a lower level, a positive one puts them back, from a table of 13 rows from -60 to +60 dB with two
/// one-pole stages per side. The arithmetic is the original's, in float; the small filter memories are cleared at the end of a host block of 64 frames
/// counted from frame 0 of the take, as the reference harness feeds the original (tools/mda-reference). Exact against the compiled original:
/// tests/Ample.Audio.Tests/MdaReferenceTests.cs. The original's cut mode feeds the left's second stage into the right's first (0.3 * z1): kept.
/// </summary>
internal sealed class MdaLoudnessCore
{
    private const int Block = 64;

    private static readonly float[,] Table =
    {
        { 402.0f, 0.0025f, 0.00f }, { 334.0f, 0.0121f, 0.00f }, { 256.0f, 0.0353f, 0.00f }, { 192.0f, 0.0900f, 0.00f }, { 150.0f, 0.2116f, 0.00f },
        { 150.0f, 0.5185f, 0.00f }, { 1.0f, 0.0f, 0.00f }, { 33.7f, 5.5f, 1.00f }, { 92.0f, 8.7f, 0.62f }, { 63.7f, 18.4f, 0.44f },
        { 42.9f, 48.2f, 0.30f }, { 37.6f, 116.2f, 0.18f }, { 22.9f, 428.7f, 0.09f }, { 0.0f, 0.0f, 0.00f },
    };

    private readonly float rate;
    private float a0, a1, a2, gain;
    private bool boost;
    private float z0s, z1s, z2s, z3s;   // Z0..Z3: kept between host blocks
    private float z0, z1, z2, z3;       // the running ones inside a block
    private int left;

    /// <summary>Makes the effect at a rate with the original's three knobs (0..1): loudness, output and link.</summary>
    /// <param name="sampleRate">The rate.</param>
    /// <param name="knobs">The three knobs.</param>
    public MdaLoudnessCore(int sampleRate, float[] knobs)
    {
        rate = sampleRate;
        Set(knobs);
    }

    /// <summary>The original's display of the loudness and output knobs in dB: 60 * (2 * value - 1)^2 with the sign of 2 * value - 1.</summary>
    /// <param name="value">The knob, 0..1.</param>
    /// <returns>The level in dB.</returns>
    internal static float Db(float value)
    {
        float tmp = value + value - 1.0f;
        float db = 60.0f * tmp * tmp;
        return tmp < 0.0f ? db * -1.0f : db;
    }

    /// <summary>Takes new knob values (the original's resume()); the filter memories are kept.</summary>
    /// <param name="knobs">Loudness, output and link, 0..1.</param>
    public void Set(float[] knobs)
    {
        float igain = Db(knobs[0]), ogain = Db(knobs[1]), link = knobs[2];
        float f = (0.1f * igain) + 6.0f;   // the row of the table and the part of the way to the next
        int i = (int)f;
        f -= i;
        float tmp = Table[i, 0];
        float c0 = tmp + (f * (Table[i + 1, 0] - tmp));
        tmp = Table[i, 1];
        a1 = tmp + (f * (Table[i + 1, 1] - tmp));
        tmp = Table[i, 2];
        a2 = tmp + (f * (Table[i + 1, 2] - tmp));
        a0 = 1.0f - (float)DeterministicMath.Exp(-6.283153f * c0 / rate);
        boost = igain > 0;
        tmp = ogain;
        if (link > 0.5f)
        {
            tmp -= igain;   // linked gain
            if (tmp > 0.0f) tmp = 0.0f;   // limit the gain
        }

        gain = (float)DeterministicMath.Exp10(0.05f * tmp);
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
            if (left == 0)
            {
                (z0, z1, z2, z3) = (z0s, z1s, z2s, z3s);
                left = Block;
            }

            float a = inL[i], b = inR[i];
            if (!boost)
            {
                z0 += a0 * (a - z0 + (0.3f * z1));
                a -= z0;
                z1 += a0 * (a - z1);
                a -= z1;
                a -= z0 * a1;
                z2 += a0 * (b - z2 + (0.3f * z1));
                b -= z2;
                z3 += a0 * (b - z3);
                b -= z3;
                b -= z2 * a1;
                outL[i] = a * gain;
                outR[i] = b * gain;
            }
            else
            {
                z0 += a0 * (a - z0);
                z1 += a0 * (z0 - z1);
                a += a1 * (z1 - (a2 * z0));
                z2 += a0 * (b - z2);
                z3 += a0 * (z2 - z3);
                b += a1 * (z3 - (a2 * z2));
                outL[i] = gain * a;
                outR[i] = gain * b;
            }

            left--;
            if (left == 0 || (last && i == n - 1))
            {
                End();
                left = 0;
            }
        }
    }

    /// <summary>A fresh effect made at a frame of the take: its host blocks end where the build's do (the memories come from the warm-up).</summary>
    /// <param name="takeFrame">The frame of the take it starts at.</param>
    public void StartAt(long takeFrame)
    {
        int into = (int)(takeFrame % Block);
        if (into == 0) return;
        (z0, z1, z2, z3) = (z0s, z1s, z2s, z3s);
        left = Block - into;
    }

    // the end of a host block: a memory that is tiny (a denormal) or runaway is cleared, with its partner
    private void End()
    {
        if (Math.Abs(z1) < 1.0e-10 || Math.Abs(z1) > 100.0f) (z0s, z1s) = (0.0f, 0.0f);
        else (z0s, z1s) = (z0, z1);
        if (Math.Abs(z3) < 1.0e-10 || Math.Abs(z3) > 100.0f) (z2s, z3s) = (0.0f, 0.0f);
        else (z2s, z3s) = (z2, z3);
    }

    /// <summary>The number of values <see cref="Save"/> writes.</summary>
    internal const int StateLength = 9;

    /// <summary>Writes what changes while it plays: the kept and the running filter memories and the place in the host block.</summary>
    /// <param name="state">At least <see cref="StateLength"/> values.</param>
    public void Save(Span<long> state)
    {
        ReadOnlySpan<float> z = [z0s, z1s, z2s, z3s, z0, z1, z2, z3];
        for (int i = 0; i < 8; i++) state[i] = BitConverter.SingleToInt32Bits(z[i]);
        state[8] = left;
    }

    /// <summary>Puts back what <see cref="Save"/> wrote.</summary>
    /// <param name="state">The saved values.</param>
    public void Load(ReadOnlySpan<long> state)
    {
        Span<float> v = stackalloc float[8];
        for (int i = 0; i < 8; i++) v[i] = BitConverter.Int32BitsToSingle((int)state[i]);
        (z0s, z1s, z2s, z3s, z0, z1, z2, z3) = (v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7]);
        left = (int)state[8];
    }
}

/// <summary>The <c>mda-loudness</c> block: <see cref="MdaLoudnessCore"/> over the whole take, always stereo out.</summary>
internal sealed class MdaLoudnessRenderer : ExtraEffect
{
    /// <summary>The block type.</summary>
    internal const string Type = "mda-loudness";

    /// <summary>The program of the original: loudness 0.7 (+9.6 dB), output 0.5 (0 dB), link 0.35 (off).</summary>
    internal static readonly float[] Defaults = [0.70f, 0.50f, 0.35f];

    public override string BlockType => Type;

    public override string Version => "1";

    public override string Determinism => "exact";

    /// <summary>The 0..1 knob of a level in dB (-60..60): the inverse of the original's display (<see cref="MdaLoudnessCore.Db"/>).</summary>
    /// <param name="db">The level.</param>
    /// <returns>The knob.</returns>
    internal static float KnobOf(double db)
    {
        double d = double.IsFinite(db) ? Math.Clamp(db, -60, 60) : 0;
        return (float)(0.5 + (Math.Sign(d) * Math.Sqrt(Math.Abs(d) / 60) / 2));
    }

    /// <summary>The three knobs of the block's options: loudness and output in dB, link on or off.</summary>
    /// <param name="written">The text of an option, or null or empty when it is not written.</param>
    /// <returns>Three values.</returns>
    internal static float[] KnobsOf(Func<string, string?> written)
    {
        float[] k = (float[])Defaults.Clone();
        string? Text(string name) => written(name)?.Trim().Trim('"') is { Length: > 0 } t ? t : null;
        if (Text("loudness") is string l) k[0] = KnobOf(MdaPianoRenderer.Number(l, 9.6));
        if (Text("output") is string o) k[1] = KnobOf(MdaPianoRenderer.Number(o, 0));
        if (Text("link") == "on") k[2] = 1.0f;
        return k;
    }

    /// <summary>A float of the plugin as the build writes it: times 32768, rounded half away from zero, clipped to 16 bits.</summary>
    /// <param name="x">The float.</param>
    /// <returns>The sample.</returns>
    internal static short ToSample(float x) => FixedAudio.Clip((long)Math.Round(x * 32768.0, MidpointRounding.AwayFromZero));

    protected override IReadOnlyList<RenderOutput> Process(RenderRequest r, CancellationToken cancellationToken)
    {
        (short[] inL, short[] inR, int rate, _) = Input(r);
        (float[] cl, float[] cr) = Run(r, [.. inL.Select(v => v / 32768f)], [.. inR.Select(v => v / 32768f)], rate, cancellationToken);
        short[] outL = [.. cl.Select(v => ToSample(v))], outR = [.. cr.Select(v => ToSample(v))];
        return Out(Encode(outL, outR, rate, true));
    }

    /// <inheritdoc/>
    protected override bool HasFloatPath => true;

    /// <summary>
    /// The float path (ample 3): the core already works in floats at full scale 1.0 (its memory guards are at that scale too, so the input is not scaled);
    /// the output is written as it is, without <see cref="ToSample"/>: no rounding and no clip.
    /// </summary>
    protected override IReadOnlyList<RenderOutput> ProcessFloat(RenderRequest r, CancellationToken cancellationToken)
    {
        (float[] fl, float[] fr, int rate, _) = FloatInput(r);
        (float[] cl, float[] cr) = Run(r, fl, fr, rate, cancellationToken);
        return Out(EncodeFloat(cl, cr, rate, true));
    }

    /// <summary>The core over the whole take in host blocks of 4096 frames (the core's own blocks of 64 are inside it), floats in and out.</summary>
    private static (float[] Left, float[] Right) Run(RenderRequest r, float[] inL, float[] inR, int rate, CancellationToken cancellationToken)
    {
        MdaLoudnessCore core = new(rate, KnobsOf(name => r.Block.Parameters.FirstOrDefault(p => p.Name == name)?.Value));
        int n = inL.Length;
        float[] outL = new float[n], outR = new float[n];
        const int Chunk = 4096;
        for (int at = 0; at < n; at += Chunk)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int m = Math.Min(Chunk, n - at);
            core.Process(inL.AsSpan(at, m), inR.AsSpan(at, m), outL.AsSpan(at, m), outR.AsSpan(at, m), at + m == n);
        }

        return (outL, outR);
    }
}
