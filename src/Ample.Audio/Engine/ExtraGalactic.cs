namespace Ample.Audio.Engine;

/// <summary>
/// The Galactic reverb: a port of the Airwindows plugin Galactic (MIT licence, Chris Johnson, https://github.com/airwindows/airwindows). A short
/// vibrato pre-delay, a low-pass, then three blocks of four delay lines whose outputs are mixed by a Householder-style matrix; the last block feeds
/// back into the first, crossed from one side to the other. Left and right have their own lines, so a mono source gets a stereo room.
/// Differences from the plugin: no 32 bit dither and no denormal noise (the output is 16 bit and the same on every machine), the random start
/// value of the drift generator is a fixed number, and below 44.1 kHz the delay lengths shrink with the rate so the room keeps its time.
/// </summary>
internal sealed class GalacticCore
{
    // base lengths of the 12 delay lines, in samples at 44.1 kHz: I J K L, A B C D, E F G H (the plugin's own letters)
    private static readonly int[] Lengths = [3407, 1823, 859, 331, 4801, 2909, 1153, 461, 7607, 4217, 2269, 1597];
    private const double MaxSize = 1.87;
    private const int PreDelay = 256;
    private const uint Seed = 0x9E3779B9;

    private readonly double[][][] line = new double[12][][];
    private readonly int[] count = new int[12];
    private readonly int[] delay = new int[12];
    private readonly double[][] feedback = [new double[2], new double[2], new double[2], new double[2]];
    private readonly double[][] lastRef = [new double[7], new double[7]];
    private readonly double[][] pre = [new double[3111], new double[3111]];
    private readonly double[] iirA = new double[2];
    private readonly double[] iirB = new double[2];
    // scratch for one reverb step, so a frame allocates nothing (the streaming twin runs this on the audio thread)
    private readonly double[][] outsA = [new double[4], new double[4]], outsB = [new double[4], new double[4]];
    private readonly double[] x = new double[2], dry = new double[2], stepIn = new double[2];
    private double regen, attenuate, lowpass, drift, wet;
    private readonly int cycleEnd;
    private int cycle, countM = 1;
    private const int Glide = 441;   // the frames in which the drift goes over to another place, and the delays it had there
    private double leavingL, leavingR;
    private int fade;
    private double vibM = 3.0, oldfpd = 429496.7295;
    private uint fpd = Seed;

    /// <summary>The settings are the plugin's own 0 to 1 values: replace, brightness, detune, bigness and dry/wet.</summary>
    /// <param name="sampleRate">The rate of the sound.</param>
    /// <param name="replace">How much of the tail is replaced on every round, 0 to 1.</param>
    /// <param name="brightness">The low-pass setting, 0 to 1.</param>
    /// <param name="detune">The depth of the drift of the pre-delay, 0 to 1.</param>
    /// <param name="bigness">The size of the room, 0 to 1.</param>
    /// <param name="mix">The dry and wet blend, 0 to 1.</param>
    /// <param name="valuesOnly">True for a core made only to hand its values to <see cref="Retune"/>: it has no lines and must not be run.</param>
    public GalacticCore(int sampleRate, double replace, double brightness, double detune, double bigness, double mix, bool valuesOnly = false)
    {
        double overallscale = sampleRate / 44100.0;
        cycleEnd = (int)Math.Floor(overallscale);
        if (cycleEnd < 1) cycleEnd = 1;
        if (cycleEnd > 4) cycleEnd = 4;
        regen = 0.0625 + ((1.0 - replace) * 0.0625);
        attenuate = (1.0 - (regen / 0.125)) * 1.333;
        double b = 1.00001 - (1.0 - brightness);
        lowpass = b * b / Math.Sqrt(overallscale);
        drift = detune * detune * detune * 0.001;
        double size = (bigness * 1.77) + 0.1;
        double inv = 1.0 - mix;
        wet = 1.0 - (inv * inv * inv);
        double timeScale = Math.Min(1.0, overallscale);
        for (int i = 0; i < 12; i++)
        {
            delay[i] = (int)(Lengths[i] * size * timeScale);
            int length = valuesOnly ? 0 : (int)(Lengths[i] * MaxSize) + 8;
            line[i] = [new double[length], new double[length]];
            count[i] = 1;
        }

        if (valuesOnly) pre = [[], []];
    }

    /// <summary>Takes the settings of <paramref name="fresh"/> (made from the new values) and keeps the lines, the filters and the drift as they are.</summary>
    /// <param name="fresh">A core of the same rate.</param>
    /// <returns>False, with nothing changed, when the rate differs.</returns>
    internal bool Retune(GalacticCore fresh)
    {
        if (fresh.cycleEnd != cycleEnd) return false;
        (regen, attenuate, lowpass, drift, wet) = (fresh.regen, fresh.attenuate, fresh.lowpass, fresh.drift, fresh.wet);
        Array.Copy(fresh.delay, delay, delay.Length);
        return true;
    }

    /// <summary>Forgets what rang (a seek): the lines, the filters, the pre-delay and the drift go back to their start; the settings stay.</summary>
    internal void Reset()
    {
        for (int i = 0; i < 12; i++)
        {
            Array.Clear(line[i][0]);
            Array.Clear(line[i][1]);
            count[i] = 1;
        }

        foreach (double[] f in feedback) Array.Clear(f);
        foreach (double[] r in lastRef) Array.Clear(r);
        foreach (double[] p in pre) Array.Clear(p);
        Array.Clear(iirA);
        Array.Clear(iirB);
        cycle = 0;
        countM = 1;
        vibM = 3.0;
        oldfpd = 429496.7295;
        fpd = Seed;
        fade = 0;
    }

    /// <summary>
    /// Puts the drift where it is after <paramref name="frame"/> frames of this detune (it depends on nothing else); what rings in the lines goes on.
    /// </summary>
    /// <param name="frame">The frame of the take that comes next.</param>
    /// <param name="rang">True at a new lap: what sounds goes over to the new place of the drift in 10 ms, without a click.</param>
    internal void PlaceAt(long frame, bool rang)
    {
        if (rang)
        {
            (leavingL, leavingR) = Offsets();
            fade = Glide;
        }

        cycle = (int)(frame % cycleEnd);
        (vibM, oldfpd, fpd) = (3.0, 429496.7295, Seed);
        for (long at = 0; at < frame; at++)
        {
            vibM = ExactRun.Add(vibM, oldfpd * drift, frame - at, Math.PI * 2.0, out long run);
            fpd = ExactRun.XorShift(fpd, run);
            at += run;
            if (at == frame) return;
            Drift();
            fpd = ToTape9Core.XorShift(fpd);
        }
    }

    // one frame of the drift; at the end of a turn the noise picks how fast the next one goes
    private void Drift()
    {
        vibM += oldfpd * drift;
        if (vibM > Math.PI * 2.0)
        {
            vibM = 0.0;
            oldfpd = 0.4294967295 + (fpd * 0.0000000000618);
        }
    }

    /// <summary>The number of samples one reverb step of the 12 lines covers (1 up to 44.1 or 48 kHz, 2 at 96 kHz, 4 at 192 kHz).</summary>
    internal int CycleEnd => cycleEnd;

    /// <summary>One frame in (full scale is 1.0), one frame out.</summary>
    public (double Left, double Right) Next(double inLeft, double inRight)
    {
        x[0] = inLeft;
        x[1] = inRight;
        dry[0] = inLeft;
        dry[1] = inRight;
        Drift();

        for (int c = 0; c < 2; c++) pre[c][countM] = x[c] * attenuate;
        countM++;
        if (countM > PreDelay) countM = 0;
        (double offsetL, double offsetR) = Offsets();
        x[0] = Tap(pre[0], offsetL);
        x[1] = Tap(pre[1], offsetR);
        if (fade > 0)
        {
            x[0] += (Tap(pre[0], leavingL) - x[0]) * fade / Glide;
            x[1] += (Tap(pre[1], leavingR) - x[1]) * fade / Glide;
            fade--;
        }

        for (int c = 0; c < 2; c++)
        {
            iirA[c] = (iirA[c] * (1.0 - lowpass)) + (x[c] * lowpass);
            x[c] = iirA[c];
        }

        cycle++;
        if (cycle == cycleEnd)
        {
            (double l, double r) = Step(x[0], x[1]);
            Reference(0, l);
            Reference(1, r);
            cycle = 0;
        }

        for (int c = 0; c < 2; c++)
        {
            iirB[c] = (iirB[c] * (1.0 - lowpass)) + (lastRef[c][cycle] * lowpass);
            x[c] = iirB[c];
        }

        if (wet < 1.0)
        {
            for (int c = 0; c < 2; c++) x[c] = (x[c] * wet) + (dry[c] * (1.0 - wet));
        }

        // the plugin's noise generator runs on every frame; its state feeds the drift
        fpd ^= fpd << 13;
        fpd ^= fpd >> 17;
        fpd ^= fpd << 5;
        return (x[0], x[1]);
    }

    private (double Left, double Right) Offsets() =>
        ((EngineMath.Sin(vibM) + 1.0) * 127, (EngineMath.Sin(vibM + (Math.PI / 2.0)) + 1.0) * 127);

    private double Tap(double[] buffer, double offset)
    {
        int working = countM + (int)offset;
        double fraction = offset - Math.Floor(offset);
        double value = buffer[working - (working > PreDelay ? PreDelay + 1 : 0)] * (1 - fraction);
        value += buffer[working + 1 - (working + 1 > PreDelay ? PreDelay + 1 : 0)] * fraction;
        return value;
    }

    private double At(int stage, int c) => line[stage][c][count[stage]];

    private void Advance(int stage)
    {
        count[stage]++;
        if (count[stage] > delay[stage]) count[stage] = 0;
    }

    // out[i] minus the sum of the other three, summed in index order as the plugin does
    private static double Mixed(double[] o, int i)
    {
        int a = i == 0 ? 1 : 0, b = i <= 1 ? 2 : 1, d = i <= 2 ? 3 : 2;
        return o[i] - (o[a] + o[b] + o[d]);
    }

    private (double Left, double Right) Step(double inLeft, double inRight)
    {
        double[] input = stepIn;
        input[0] = inLeft;
        input[1] = inRight;
        double[][] outs = outsA, next = outsB;
        // first block: the input plus the crossed feedback goes in, four outputs come out
        for (int k = 0; k < 4; k++)
        {
            for (int c = 0; c < 2; c++) line[k][c][count[k]] = input[c] + (feedback[k][1 - c] * regen);
            Advance(k);
            for (int c = 0; c < 2; c++) outs[c][k] = At(k, c);
        }

        for (int block = 1; block < 3; block++)
        {
            for (int k = 0; k < 4; k++)
            {
                int stage = (block * 4) + k;
                for (int c = 0; c < 2; c++) line[stage][c][count[stage]] = Mixed(outs[c], k);
                Advance(stage);
                for (int c = 0; c < 2; c++) next[c][k] = At(stage, c);
            }

            (outs, next) = (next, outs);
        }

        for (int k = 0; k < 4; k++)
        {
            for (int c = 0; c < 2; c++) feedback[k][c] = Mixed(outs[c], k);
        }

        return ((outs[0][0] + outs[0][1] + outs[0][2] + outs[0][3]) / 8.0, (outs[1][0] + outs[1][1] + outs[1][2] + outs[1][3]) / 8.0);
    }

    // the reverb ran once per cycleEnd samples: the samples between are filled in by a straight line from the last value
    private void Reference(int c, double v)
    {
        double[] r = lastRef[c];
        switch (cycleEnd)
        {
            case 4:
                r[0] = r[4];
                r[2] = (r[0] + v) / 2;
                r[1] = (r[0] + r[2]) / 2;
                r[3] = (r[2] + v) / 2;
                r[4] = v;
                break;
            case 3:
                r[0] = r[3];
                r[2] = (r[0] + r[0] + v) / 3;
                r[1] = (r[0] + v + v) / 3;
                r[3] = v;
                break;
            case 2:
                r[0] = r[2];
                r[1] = (r[0] + v) / 2;
                r[2] = v;
                break;
            default:
                r[0] = v;
                break;
        }
    }
}

/// <summary>The galactic block: a huge dark reverb (Airwindows Galactic, MIT). Stereo out, also from a mono source.</summary>
internal sealed class GalacticRenderer : ExtraEffect
{
    public override string BlockType => "galactic";

    public override string Version => "1";

    /// <summary>A percent parameter as the plugin's 0 to 1 value.</summary>
    private static double Unit(RenderRequest r, string name, double fallback) => Math.Clamp(NumberOf(Text(r, name), fallback), 0, 100) / 100;

    protected override bool HasFloatPath => true;

    /// <inheritdoc />
    protected override IReadOnlyList<RenderOutput> ProcessFloat(RenderRequest r, CancellationToken cancellationToken)
    {
        // the core runs on 1.0 = full scale already: the float take goes in and out without the 16-bit grid
        (float[] left, float[] right, int rate, _) = FloatInput(r);
        GalacticCore core = new(rate, Unit(r, "replace", 50), Unit(r, "brightness", 50), Unit(r, "detune", 50), Unit(r, "bigness", 100), Unit(r, "mix", 100));
        float[] l = new float[left.Length], rr = new float[left.Length];
        for (int i = 0; i < left.Length; i++)
        {
            if ((i & 0xFFFF) == 0) cancellationToken.ThrowIfCancellationRequested();
            (double outL, double outR) = core.Next(left[i], right[i]);
            l[i] = (float)outL;
            rr[i] = (float)outR;
        }

        return Out(EncodeFloat(l, rr, rate, true));
    }

    protected override IReadOnlyList<RenderOutput> Process(RenderRequest r, CancellationToken cancellationToken)
    {
        (short[] left, short[] right, int rate, _) = Input(r);
        GalacticCore core = new(rate, Unit(r, "replace", 50), Unit(r, "brightness", 50), Unit(r, "detune", 50), Unit(r, "bigness", 100), Unit(r, "mix", 100));
        int n = left.Length;
        short[] l = new short[n];
        short[] rr = new short[n];
        for (int i = 0; i < n; i++)
        {
            if ((i & 0xFFFF) == 0) cancellationToken.ThrowIfCancellationRequested();
            (double outL, double outR) = core.Next(left[i] / 32768.0, right[i] / 32768.0);
            l[i] = FixedAudio.Clip((long)Math.Round(outL * 32768.0));
            rr[i] = FixedAudio.Clip((long)Math.Round(outR * 32768.0));
        }

        return Out(Encode(l, rr, rate, true));
    }
}
