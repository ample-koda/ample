// Port of mdaLeslie.cpp of mda-vst2 (https://github.com/elk-audio/mda-vst2, commit 8ea6ef9), MIT licence:
// Copyright (c) 2008 Paul Kellett, (c) 2021 Elk Audio (see THIRD-PARTY-NOTICES.md for the whole licence text).
using Ample.Speech;

namespace Ample.Audio.Engine;

/// <summary>
/// The mda Leslie of Paul Kellett: a rotating speaker. The two channels are summed, a two-pole crossover splits the bass drum from the treble horn, and
/// each rotor moves its level and its side with its own LFO, which runs towards the speed of stop, slow or fast with its own momentum; the horn also goes
/// through a moving delay of up to 200 samples (the pitch wobble). The arithmetic is the original's, in float, frame by frame; it works in host blocks of
/// 64 frames counted from frame 0 of the take, as the reference harness feeds the original (tools/mda-reference), because the original steps its rotors
/// per block and keeps the phases only at the end of one. sin, cos and pow are the correctly rounded double ones rounded to float (the float functions of
/// a C library differ per machine). Exact against the compiled original: tests/Ample.Audio.Tests/MdaReferenceTests.cs.
/// </summary>
internal sealed class MdaLeslieCore
{
    private const int Block = 64;
    private const int Line = 201;   // the frames of the horn's line
    private const float TwoPi = 6.2831853f;
    private const float K0 = 0.03125f;
    private const float K1 = 32f;

    /// <summary>The number of state values <see cref="Save"/> writes.</summary>
    internal const int StateLength = 256 + 28;

    private readonly float rate;
    private readonly float[] hbuf = new float[256];
    private float filo, hset, lset, hmom, lmom, gain, lwid, llev, hwid, hdep, hlev;
    private float fbuf1, fbuf2;
    private float chp, dchp, clp, dclp, shp, dshp, slp, dslp;
    private float lspd, hspd, lphi, hphi = 1.6f;
    private int hpos;

    // after a new lap: how far the waves were from their new place, and the frames in which that goes away
    private const int Glide = 441;
    private float gchp, gclp, gshp, gslp;
    private int glide;

    // the last place that was worked out, in whole host blocks, so a lap of a loop costs nothing: the speeds and the phases (low, high) of the rotors
    private (float, float, float, float) placed, placedSpeeds;
    private long placedBlocks = long.MaxValue;

    // the place inside the host block: frames left, the running phases, the step counter and the target speeds of the block
    private int left;
    private float lp, hp, ht, lt;
    private int k;

    /// <summary>Makes the effect at a rate with the nine knobs in the original's parameter order (0..1).</summary>
    public MdaLeslieCore(int sampleRate, float[] knobs)
    {
        rate = sampleRate;
        Set(knobs);
    }

    /// <summary>Takes new knob values (the original's setParameter and update()); the state is kept.</summary>
    public void Set(float[] knobs)
    {
        // the program's param[]: setParameter i writes slot Slots[i]
        Span<float> p = stackalloc float[9];
        for (int i = 0; i < 9; i++) p[MdaLeslieRenderer.Slots[i]] = knobs[i];
        float ifs = 1.0f / rate;
        float spd = TwoPi * ifs * 2.0f * p[7];
        filo = 1.0f - (float)DeterministicMath.Exp10((p[2] * (2.27f - (0.54f * p[2]))) - 1.92f);
        float hs, ls, hm, lm;
        if (p[0] < 0.50f)
        {
            if (p[0] < 0.1f)
            {
                (ls, hs, lm, hm) = (0.00f, 0.00f, 0.12f, 0.10f);   // stop
            }
            else
            {
                (ls, hs, lm, hm) = (0.49f, 0.66f, 0.27f, 0.18f);   // slow
            }
        }
        else
        {
            (ls, hs, lm, hm) = (5.31f, 6.40f, 0.14f, 0.09f);   // fast
        }

        hmom = (float)DeterministicMath.Exp10(-ifs / hm);
        lmom = (float)DeterministicMath.Exp10(-ifs / lm);
        hset = hs * spd;
        lset = ls * spd;
        gain = 0.4f * (float)DeterministicMath.Exp10((2.0f * p[1]) - 1.0f);
        lwid = p[6] * p[6];
        llev = gain * 0.9f * p[8] * p[8];
        hwid = p[3] * p[3];
        hdep = p[4] * p[4] * rate / 760.0f;
        hlev = gain * 0.9f * p[5] * p[5];
    }

    /// <summary>Plays frames: the input as floats (a 16-bit sample / 32768), the result into <paramref name="outL"/> and <paramref name="outR"/>.</summary>
    /// <param name="inL">The left input.</param>
    /// <param name="inR">The right input.</param>
    /// <param name="outL">The left output.</param>
    /// <param name="outR">The right output.</param>
    /// <param name="last">Whether these frames end the take: its last host block may be shorter.</param>
    public void Process(ReadOnlySpan<float> inL, ReadOnlySpan<float> inR, Span<float> outL, Span<float> outR, bool last = false)
    {
        int n = inL.Length;
        for (int i = 0; i < n; i++)
        {
            if (left == 0) Begin();
            (outL[i], outR[i]) = Frame(inL[i], inR[i]);
            left--;
            if (left == 0 || (last && i == n - 1))
            {
                End();
                left = 0;
            }
        }
    }

    // the start of a host block: the target speeds and the LFO values from the kept phases
    private void Begin()
    {
        ht = hset * (1.0f - hmom);
        lt = lset * (1.0f - lmom);
        (double hs, double hc) = DeterministicMath.SinAndCos(hphi);   // one series for both (the rotors' sin and cos are what costs here)
        (double ls, double lc) = DeterministicMath.SinAndCos(lphi);
        chp = (float)hc;
        chp *= chp * chp;
        clp = (float)lc;
        shp = (float)hs;
        slp = (float)ls;
        lp = lphi;
        hp = hphi;
        k = 0;
        left = Block;
    }

    /// <summary>
    /// Puts the rotors and the crossing of the horn's line where they are after <paramref name="frame"/> frames of these speeds (they depend on nothing
    /// else, and the host blocks of 64 frames count from the start of the take); the sound in the line and the crossover goes on.
    /// </summary>
    /// <param name="frame">The frame of the take that comes next.</param>
    /// <param name="rang">True at a new lap: what sounds goes over to the new place of the rotors in 10 ms, without a click.</param>
    public void PlaceAt(long frame, bool rang)
    {
        (float c, float d, float s, float t) = (chp, clp, shp, slp);
        Place(frame);
        glide = rang ? Glide : 0;
        if (!rang) return;
        if (left == 0) Begin();   // the waves the next frame starts with
        (gchp, gclp, gshp, gslp) = (c - chp, d - clp, s - shp, t - slp);
    }

    private void Place(long frame)
    {
        long blocks = frame / Block;
        (float, float, float, float) speeds = (hset, lset, hmom, lmom);
        if (blocks < placedBlocks || speeds != placedSpeeds) (placed, placedBlocks, placedSpeeds) = ((0f, 0f, 0f, 1.6f), 0, speeds);
        ht = hset * (1.0f - hmom);
        lt = lset * (1.0f - lmom);
        (lspd, hspd, lphi, hphi) = placed;
        for (; placedBlocks < blocks; placedBlocks++)
        {
            // a whole block: the rotors move twice, at its frames 0 and 33, and 30 of the frames of the second time are played
            lp = lphi;
            hp = hphi;
            for (int turn = 0; turn < 2; turn++)
            {
                lspd = (lmom * lspd) + lt;
                hspd = (hmom * hspd) + ht;
                lp += K1 * lspd;
                hp += K1 * hspd;
            }

            lphi = (lp + (30f * lspd)) % TwoPi;
            hphi = (hp + (30f * hspd)) % TwoPi;
        }

        placed = (lspd, hspd, lphi, hphi);
        left = 0;
        for (int rest = (int)(frame % Block); rest > 0; rest--)
        {
            if (left == 0) Begin();
            Rotors();
            chp += dchp;
            clp += dclp;
            shp += dshp;
            slp += dslp;
            left--;
        }

        // the line turns with its place, so the delay is read between the same samples as in the build
        int to = (int)((Line - (frame % Line)) % Line), by = (to - hpos + Line) % Line;
        hpos = to;
        if (by == 0) return;
        Span<float> old = stackalloc float[Line];
        hbuf.AsSpan(0, Line).CopyTo(old);
        for (int i = 0; i < Line; i++) hbuf[(i + by) % Line] = old[i];
    }

    // the end of a host block (also of a shorter last one): the phases are kept, small crossover memories become 0
    private void End()
    {
        float kk = K1 - k;
        lphi = (lp + (kk * lspd)) % TwoPi;
        hphi = (hp + (kk * hspd)) % TwoPi;
        if (!(Math.Abs(fbuf1) > 1.0e-10)) fbuf1 = 0.0f;
        if (!(Math.Abs(fbuf2) > 1.0e-10)) fbuf2 = 0.0f;
    }

    // the rotors: every 32 frames they move towards their speed and a straight piece of each LFO wave is set up
    private void Rotors()
    {
        if (k != 0)
        {
            k--;
            return;
        }

        lspd = (lmom * lspd) + lt;   // tend to the required speed
        hspd = (hmom * hspd) + ht;
        lp += K1 * lspd;
        hp += K1 * hspd;
        (double hs, double hc) = DeterministicMath.SinAndCos(hp + (K1 * hspd));
        (double ls, double lc) = DeterministicMath.SinAndCos(lp + (K1 * lspd));
        float d = (float)hc;
        dchp = K0 * ((d * d * d) - chp);   // sin^3 level mod
        dclp = K0 * ((float)lc - clp);
        dshp = K0 * ((float)hs - shp);
        dslp = K0 * ((float)ls - slp);
        k = (int)K1;
    }

    private (float L, float R) Frame(float x1, float x2)
    {
        float a = x1 + x2;   // mono input
        Rotors();
        (float chp, float clp, float shp, float slp) = (this.chp, this.clp, this.shp, this.slp);
        if (glide > 0)
        {
            float part = (float)glide-- / Glide;
            chp += gchp * part;
            clp += gclp * part;
            shp += gshp * part;
            slp += gslp * part;
        }

        fbuf1 = (filo * (fbuf1 - a)) + a;   // crossover
        fbuf2 = (filo * (fbuf2 - fbuf1)) + fbuf1;
        float h = (gain - (hlev * chp)) * (a - fbuf2);   // volume
        float l = (gain - (llev * clp)) * fbuf2;
        if (hpos > 0) hpos--;
        else hpos = 200;   // delay input position
        float hint = hpos + (hdep * (1.0f + chp));   // delay output position
        int hdd = (int)hint;
        hint -= hdd;   // linear interpolation
        int hdd2 = hdd + 1;
        if (hdd > 199)
        {
            if (hdd > 200) hdd -= 201;
            hdd2 -= 201;
        }

        hbuf[hpos] = h;   // delay input
        a = hbuf[hdd];
        h += a + (hint * (hbuf[hdd2] - a));   // delay output
        float c = l + h;
        float dd = l + h;
        h *= hwid * shp;
        l *= lwid * slp;
        dd += l - h;
        c += h - l;
        this.chp += dchp;
        this.clp += dclp;
        this.shp += dshp;
        this.slp += dslp;
        return (c, dd);
    }

    /// <summary>Writes every value that changes while it plays (the delay, the crossover, the LFOs, the speeds and phases, the place in the block).</summary>
    /// <param name="state">At least <see cref="StateLength"/> values.</param>
    public void Save(Span<long> state)
    {
        for (int i = 0; i < 256; i++) state[i] = BitConverter.SingleToInt32Bits(hbuf[i]);
        float[] values = [fbuf1, fbuf2, chp, dchp, clp, dclp, shp, dshp, slp, dslp, lspd, hspd, lphi, hphi, lp, hp, ht, lt];
        for (int i = 0; i < values.Length; i++) state[256 + i] = BitConverter.SingleToInt32Bits(values[i]);
        state[274] = hpos;
        state[275] = left;
        state[276] = k;
        state[277] = glide;
        state[278] = BitConverter.SingleToInt32Bits(gchp);
        state[279] = BitConverter.SingleToInt32Bits(gclp);
        state[280] = BitConverter.SingleToInt32Bits(gshp);
        state[281] = BitConverter.SingleToInt32Bits(gslp);
    }

    /// <summary>Puts back what <see cref="Save"/> wrote.</summary>
    /// <param name="state">The saved values.</param>
    public void Load(ReadOnlySpan<long> state)
    {
        for (int i = 0; i < 256; i++) hbuf[i] = BitConverter.Int32BitsToSingle((int)state[i]);
        Span<float> v = stackalloc float[18];
        for (int i = 0; i < 18; i++) v[i] = BitConverter.Int32BitsToSingle((int)state[256 + i]);
        (fbuf1, fbuf2, chp, dchp, clp, dclp, shp, dshp, slp, dslp) = (v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7], v[8], v[9]);
        (lspd, hspd, lphi, hphi, lp, hp, ht, lt) = (v[10], v[11], v[12], v[13], v[14], v[15], v[16], v[17]);
        hpos = (int)state[274];
        left = (int)state[275];
        k = (int)state[276];
        glide = (int)state[277];
        (gchp, gclp) = (BitConverter.Int32BitsToSingle((int)state[278]), BitConverter.Int32BitsToSingle((int)state[279]));
        (gshp, gslp) = (BitConverter.Int32BitsToSingle((int)state[280]), BitConverter.Int32BitsToSingle((int)state[281]));
    }
}

/// <summary>The <c>mda-leslie</c> block: <see cref="MdaLeslieCore"/> over the whole take, always stereo out.</summary>
internal sealed class MdaLeslieRenderer : ExtraEffect
{
    /// <summary>The block type.</summary>
    internal const string Type = "mda-leslie";

    /// <summary>The knob names in the original's parameter order (setParameter 0..8).</summary>
    internal static readonly string[] KnobNames = ["speed", "lo-width", "lo-throb", "hi-width", "hi-depth", "hi-throb", "crossover", "output", "rotor-speed"];

    /// <summary>Where setParameter i writes in the original's program (its param[] order differs from the parameter order).</summary>
    internal static readonly int[] Slots = [0, 6, 8, 3, 4, 5, 2, 1, 7];

    /// <summary>The program "Leslie Simulator" in parameter order.</summary>
    internal static readonly float[] Defaults = [0.66f, 0.50f, 0.60f, 0.70f, 0.60f, 0.70f, 0.48f, 0.50f, 0.50f];

    public override string BlockType => Type;

    public override string Version => "1";

    public override string Determinism => "exact";

    /// <summary>
    /// The 0..1 values of the block's options: speed stop, slow or fast (the original's three ranges, at the values of its programs), the percents as they are,
    /// output in dB (-20..20, the original's display), rotor-speed 0..200 %.
    /// </summary>
    /// <param name="written">The text of an option, or null or empty when it is not written.</param>
    /// <returns>Nine values.</returns>
    internal static float[] KnobsOf(Func<string, string?> written)
    {
        float[] k = (float[])Defaults.Clone();
        string? Text(string name) => written(name)?.Trim().Trim('"') is { Length: > 0 } t ? t : null;
        k[0] = Text("speed") switch
        {
            "stop" => 0f,
            "slow" => 0.33f,
            "fast" => 0.66f,
            _ => k[0],
        };
        for (int i = 1; i <= 6; i++)
        {
            if (Text(KnobNames[i]) is string t) k[i] = (float)(Math.Clamp(MdaPianoRenderer.Number(t, k[i] * 100), 0, 100) / 100);
        }

        if (Text("output") is string o) k[7] = (float)((Math.Clamp(MdaPianoRenderer.Number(o, 0), -20, 20) + 20) / 40);
        if (Text("rotor-speed") is string r) k[8] = (float)(Math.Clamp(MdaPianoRenderer.Number(r, 100), 0, 200) / 200);
        return k;
    }

    /// <summary>A float of the plugin as the build writes it: times 32768, rounded half away from zero, clipped to 16 bits.</summary>
    internal static short ToSample(float x) => FixedAudio.Clip((long)Math.Round(x * 32768.0, MidpointRounding.AwayFromZero));

    protected override bool HasFloatPath => true;

    /// <inheritdoc />
    protected override IReadOnlyList<RenderOutput> ProcessFloat(RenderRequest r, CancellationToken cancellationToken)
    {
        // the core is float at 1.0 full scale: the take goes in and comes out as it is, without ToSample
        (float[] inL, float[] inR, int rate, _) = FloatInput(r);
        MdaLeslieCore core = new(rate, KnobsOf(name => r.Block.Parameters.FirstOrDefault(p => p.Name == name)?.Value));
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
        MdaLeslieCore core = new(rate, KnobsOf(name => r.Block.Parameters.FirstOrDefault(p => p.Name == name)?.Value));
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
