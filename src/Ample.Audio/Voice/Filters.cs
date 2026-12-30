using Ample.Audio.Engine;

namespace Ample.Audio.Voice;

/// <summary>One filter of a voice (plan instrument-depth M3): its complete option set.</summary>
/// <param name="Type">lowpass, highpass, bandpass, notch, peak, allpass, lowshelf, highshelf, comb+, comb- or formant.</param>
/// <param name="Model">clean (state-variable), ladder (Moog-like) or diode (303-like); each model takes the types it can do (<see cref="Filters.Takes"/>).</param>
/// <param name="Slope">6, 12, 18, 24, 36 or 48 dB per octave, where the type has a slope.</param>
/// <param name="Cutoff">The cutoff in Hz.</param>
/// <param name="Resonance">0..100 %; near 100 % the filter rings by itself (self-oscillation).</param>
/// <param name="Drive">Saturation before the filter, 0..100 %.</param>
/// <param name="GainDb">The gain of a peak or a shelf, in dB.</param>
/// <param name="KeyTracking">How much the cutoff follows the key, 0..100 % (100: an octave per octave from middle C).</param>
/// <param name="Velocity">How much the velocity opens the cutoff, 0..100 % (100: up to four octaves at full velocity).</param>
/// <param name="EnvelopeAmount">How far an envelope moves the cutoff, -100..100 % (100: four octaves up at the envelope's top).</param>
/// <param name="Vowel">formant: the vowel 0..4 (a, e, i, o, u), morphing between them.</param>
/// <param name="EnvelopeLaw">octaves (the envelope moves the cutoff in octaves) or nectar (as the nectar channel filter: knob value c + 2 x 128 x amount x envelope, c 0..256, f = (26^(c/256) - 1) / 25).</param>
public sealed record FilterSpec(
    string Type = "lowpass",
    string Model = "clean",
    int Slope = 12,
    double Cutoff = 1000,
    double Resonance = 0,
    double Drive = 0,
    double GainDb = 0,
    double KeyTracking = 0,
    double Velocity = 0,
    double EnvelopeAmount = 0,
    double Vowel = 0,
    string EnvelopeLaw = "octaves")
{
    /// <summary>Gets the maths of the block the filter belongs to (#2515): the nectar Fast LP away from 44.1 kHz reads its angle with it.</summary>
    public Ample.Audio.Engine.SampleMath Maths { get; init; }

    /// <summary>The types.</summary>
    public static readonly IReadOnlyList<string> Types = ["lowpass", "highpass", "bandpass", "notch", "peak", "allpass", "lowshelf", "highshelf", "comb+", "comb-", "formant"];

    /// <summary>The models.</summary>
    public static readonly IReadOnlyList<string> Models = ["clean", "ladder", "diode"];

    /// <summary>The models of the synth 2.0 filters only (not of the filter block): the nectar low-passes.</summary>
    public static readonly IReadOnlyList<string> SynthModels = ["nectar-svf", "nectar-fast"];

    /// <summary>The slopes in dB per octave.</summary>
    public static readonly IReadOnlyList<int> Slopes = [6, 12, 18, 24, 36, 48];
}

/// <summary>
/// The filters of the voice engine (plan instrument-depth ID03): a topology-preserving state-variable filter (clean), a four-pole ladder with a tanh in the loop
/// (ladder, Moog-like) and a diode ladder whose stages load each other (diode, 303-like), combs and a vowel formant filter. Per sample, so the cutoff can move
/// every sample (key tracking, velocity, envelopes, the modulation matrix). Tangents and tanh come from <see cref="EngineMath"/>. JavaScript twin:
/// <c>createFilter</c> in web/lib/voice-filters.mjs; shared corpus spec-tests/voice-filters/cases.json.
/// </summary>
public sealed class Filters
{
    /// <summary>The most stages of a cascade (48 dB per octave).</summary>
    public const int MaxStages = 4;

    // vowels a, e, i, o, u: three formants (Hz) and their gains, a common male table
    private static readonly double[][] VowelFormants =
    [
        [800, 1150, 2900], [350, 2000, 2800], [270, 2140, 2950], [450, 800, 2830], [325, 700, 2530],
    ];

    private static readonly double[][] VowelGains =
    [
        [1, 0.5, 0.025], [1, 0.1, 0.18], [1, 0.25, 0.05], [1, 0.28, 0.08], [1, 0.25, 0.04],
    ];

    private readonly FilterSpec spec;
    private double drive, gainDb, vowel;   // the spec's, or what Set gave (curves step 5)
    private readonly int sampleRate;
    private readonly double[] ic1 = new double[MaxStages], ic2 = new double[MaxStages];   // state-variable stages
    private readonly double[] pole = new double[5];                                     // one-pole and ladder stages
    private readonly double[] comb;
    private int combAt;
    private readonly double[] f1 = new double[3], f2 = new double[3];                  // formant band-passes

    /// <summary>Makes a filter (its state starts at rest).</summary>
    /// <param name="spec">The filter.</param>
    /// <param name="sampleRate">The sample rate.</param>
    public Filters(FilterSpec spec, int sampleRate)
    {
        ArgumentNullException.ThrowIfNull(spec);
        if (!Takes(spec.Model, spec.Type)) throw new ArgumentException($"The {spec.Model} model has no {spec.Type} filter.", nameof(spec));
        this.spec = spec;
        drive = spec.Drive;
        gainDb = spec.GainDb;
        vowel = spec.Vowel;
        this.sampleRate = sampleRate;
        comb = spec.Type is "comb+" or "comb-" ? new double[Math.Max(2, sampleRate / 10) + 2] : [];   // a comb down to 10 Hz
    }

    /// <summary>Whether a model has a type: clean has every type, the ladder low-pass, high-pass and band-pass, the diode low-pass and band-pass.</summary>
    /// <param name="model">The model.</param>
    /// <param name="type">The type.</param>
    /// <returns>True when it has.</returns>
    public static bool Takes(string model, string type) => model switch
    {
        "clean" => FilterSpec.Types.Contains(type),
        "ladder" => type is "lowpass" or "highpass" or "bandpass",
        "diode" => type is "lowpass" or "bandpass",
        "nectar-svf" or "nectar-fast" => type == "lowpass",
        _ => false,
    };

    /// <summary>The cutoff of a note: the written cutoff moved by key tracking (from middle C), velocity and an envelope level (0..1), within 10 Hz and 0.45 of the sample rate.</summary>
    /// <param name="spec">The filter.</param>
    /// <param name="note">The note.</param>
    /// <param name="velocity">The velocity, 1..127.</param>
    /// <param name="envelope">The level of the filter envelope, 0..1.</param>
    /// <param name="sampleRate">The sample rate.</param>
    /// <returns>The cutoff in Hz.</returns>
    public static double CutoffFor(FilterSpec spec, double note, int velocity, double envelope, int sampleRate)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return CutoffFor(spec, spec.Cutoff, note, velocity, envelope, sampleRate);
    }

    /// <summary>The same with a cutoff that a curve moves (in place of the written one): no copy of the spec per frame.</summary>
    /// <param name="spec">The filter.</param>
    /// <param name="writtenCutoff">The cutoff in Hz before key tracking, velocity and the envelope.</param>
    /// <param name="note">The note.</param>
    /// <param name="velocity">The velocity, 1..127.</param>
    /// <param name="envelope">The level of the filter envelope, 0..1.</param>
    /// <param name="sampleRate">The sample rate.</param>
    /// <returns>The cutoff in Hz.</returns>
    public static double CutoffFor(FilterSpec spec, double writtenCutoff, double note, int velocity, double envelope, int sampleRate)
    {
        CutoffBefore none = new();
        return CutoffFor(spec, writtenCutoff, note, velocity, envelope, sampleRate, ref none);
    }

    /// <summary>What the last frame of a filter was worked out from: a cutoff, a knob or a key that did not change is not worked out again.</summary>
    internal struct CutoffBefore
    {
        public double Written = double.NaN, WrittenKnob = 0, Knob = double.NaN, KnobHz = 0, Octaves = double.NaN, Factor = 1;

        public CutoffBefore()
        {
        }
    }

    internal static double CutoffFor(FilterSpec spec, double writtenCutoff, double note, int velocity, double envelope, int sampleRate, ref CutoffBefore before)
    {
        ArgumentNullException.ThrowIfNull(spec);
        bool nectar = spec.EnvelopeLaw == "nectar";
        double octaves = ((note - 60) / 12 * Math.Clamp(spec.KeyTracking, 0, 100) / 100)
            + (Math.Clamp(velocity, 0, 127) / 127.0 * 4 * Math.Clamp(spec.Velocity, 0, 100) / 100)
            + (nectar ? 0 : envelope * 4 * Math.Clamp(spec.EnvelopeAmount, -100, 100) / 100);
        if (nectar && before.Written != writtenCutoff) (before.Written, before.WrittenKnob) = (writtenCutoff, HzToNectarKnob(writtenCutoff, sampleRate));
        double knob = nectar ? Math.Clamp(before.WrittenKnob + (2 * 128 * envelope * Math.Clamp(spec.EnvelopeAmount, -100, 100) / 100), 0, 256) : 0;
        if (nectar && before.Knob != knob) (before.Knob, before.KnobHz) = (knob, NectarKnobToHz(knob, sampleRate));
        if (before.Octaves != octaves) (before.Octaves, before.Factor) = (octaves, EngineMath.Exp2(octaves));
        double cutoff = nectar ? before.KnobHz : writtenCutoff;
        return Math.Clamp(cutoff * before.Factor, 10, 0.45 * sampleRate);
    }

    /// <summary>the nectar channel filter knob (0..256) for a cutoff: f = 2 sin(pi fc / rate), c = 256 ln(25 f + 1) / ln 26.</summary>
    /// <param name="hz">The cutoff.</param>
    /// <param name="sampleRate">The sample rate.</param>
    /// <returns>The knob value.</returns>
    public static double HzToNectarKnob(double hz, int sampleRate) => 256 * EngineMath.Log((25 * NectarSvfCoefficient(hz, sampleRate)) + 1) / EngineMath.LogOf26;

    /// <summary>The cutoff for the nectar channel filter knob (0..256): f = (26^(c/256) - 1) / 25, fc = rate / pi x asin(f / 2).</summary>
    /// <param name="c">The knob value.</param>
    /// <param name="sampleRate">The sample rate.</param>
    /// <returns>The cutoff in Hz.</returns>
    public static double NectarKnobToHz(double c, int sampleRate)
    {
        double half = Math.Min(1, (EngineMath.Exp(EngineMath.LogOf26 * c / 256) - 1) / 50), x = half;
        for (int i = 0; i < 40; i++)
        {
            (double s, double co) = EngineMath.SinCos(x);
            if (co <= 1e-12) break;
            double step = (s - half) / co;
            x -= step;
            if (Math.Abs(step) < 1e-15) break;
        }

        return x * sampleRate / Math.PI;
    }

    // the level of a resonant low-pass or high-pass of the clean model is lowered by (k / 2)^p as the resonance rises (owner decision 2026-12-01): 1 at
    // resonance 0, and a loud full sweep at 100 % peaks near -2 dBFS; p per number of stages, because the stages before the last one already take part of the peak
    private static readonly double[] ResonanceLevel = [1, 0.57, 0.5, 0.44, 0.39];

    // the last values of two powers that are constant while the resonance and the gain are (the same call on the same numbers: the same bits, one call per change)
    private double levelK = double.NaN, levelStages = -1, levelValue, gainFor = double.NaN, gainValue;

    // the last values of functions of a value that is constant while a knob is (same call on the same bits gives the same bits): the drive's d and tanh(d),
    // tan of the cutoff angle, the nectar SVF f and the nectar Fast coefficients; a moving cutoff computes them per sample as before
    private double driveFor = double.NaN, driveD, driveTanh, tanArg = double.NaN, tanValue, svfFc = double.NaN, svfF, fastFc = double.NaN, fastRes = double.NaN;
    private (double G, double A1, double A2) fastCoefficients;

    // tan(pi fc / rate) with the last value kept
    private double TanOf(double fc)
    {
        double arg = Math.PI * fc / sampleRate;
        if (arg != tanArg)
        {
            tanArg = arg;
            tanValue = EngineMath.Tan(arg);
        }

        return tanValue;
    }

    private static int Stages(int slope) => slope switch { <= 6 => 0, <= 12 => 1, <= 18 => 1, <= 24 => 2, <= 36 => 3, _ => 4 };

    /// <summary>Gets how many numbers the memories of this filter are (<see cref="SaveState"/>).</summary>
    internal int StateLength => (2 * MaxStages) + pole.Length + f1.Length + f2.Length + 1 + comb.Length;

    // every memory in a fixed order; the values that a knob gives (drive, gain, vowel) and the kept results of functions are not in it
    private double[][] Memories => [ic1, ic2, pole, f1, f2, comb];

    /// <summary>Writes the memories: a filter of the same spec that gets them back makes the same samples from here on.</summary>
    /// <param name="to">Where they go, <see cref="StateLength"/> numbers.</param>
    internal void SaveState(Span<double> to)
    {
        to[0] = combAt;
        int at = 1;
        foreach (double[] memory in Memories)
        {
            memory.CopyTo(to[at..]);
            at += memory.Length;
        }
    }

    /// <summary>Puts the memories back; all zero is a filter at rest.</summary>
    /// <param name="from">What <see cref="SaveState"/> wrote.</param>
    internal void RestoreState(ReadOnlySpan<double> from)
    {
        combAt = (int)from[0];
        int at = 1;
        foreach (double[] memory in Memories)
        {
            from.Slice(at, memory.Length).CopyTo(memory);
            at += memory.Length;
        }
    }

    /// <summary>Filters one sample with the cutoff of this sample.</summary>
    /// <param name="x">The input.</param>
    /// <param name="cutoff">The cutoff in Hz (from <see cref="CutoffFor(FilterSpec, double, int, double, int)"/>, or moved by the modulation matrix).</param>
    /// <returns>The output.</returns>
    public double Process(double x, double cutoff) => Process(x, cutoff, spec.Resonance);

    /// <summary>Sets the drive, the gain and the vowel from here on (curves step 5): a curve of the filter block reads them per block of samples. JavaScript twin: set of createFilter.</summary>
    /// <param name="newDrive">The drive, 0..100 %.</param>
    /// <param name="newGainDb">The gain of a peak or a shelf, in dB.</param>
    /// <param name="newVowel">The vowel of a formant filter, 0..4.</param>
    public void Set(double newDrive, double newGainDb, double newVowel)
    {
        drive = newDrive;
        gainDb = newGainDb;
        vowel = newVowel;
    }

    /// <summary>Filters one sample with the cutoff and the resonance of this sample (an automated resonance).</summary>
    /// <param name="x">The input.</param>
    /// <param name="cutoff">The cutoff in Hz.</param>
    /// <param name="resonance">The resonance, 0..100 %.</param>
    /// <returns>The output.</returns>
    public double Process(double x, double cutoff, double resonance)
    {
        double fc = Math.Clamp(cutoff, 10, 0.45 * sampleRate);
        double res = Math.Clamp(resonance, 0, 100) / 100;
        if (drive > 0)
        {
            if (drive != driveFor)
            {
                driveFor = drive;
                driveD = 1 + (Math.Clamp(drive, 0, 100) / 10);
                driveTanh = EngineMath.Tanh(driveD);
            }

            x = EngineMath.Tanh(x * driveD) / driveTanh;
        }

        return spec.Type switch
        {
            "comb+" or "comb-" => Comb(x, fc, res),
            "formant" => Formant(x, res),
            _ => spec.Model switch
            {
                "ladder" => Ladder(x, fc, res),
                "diode" => Diode(x, fc, res),
                "nectar-svf" => NectarSvf(x, fc, res),
                "nectar-fast" => NectarFast(x, fc, res),
                _ => Clean(x, fc, res),
            },
        };
    }

    /// <summary>The coefficient f of the nectar SVF LP for a cutoff: f = 2 sin(pi fc / rate). the nectar knob c (0..256) gives f = (26^(c/256) - 1) / 25.</summary>
    /// <param name="fc">The cutoff in Hz.</param>
    /// <param name="sampleRate">The sample rate.</param>
    /// <returns>f.</returns>
    public static double NectarSvfCoefficient(double fc, int sampleRate) => 2 * EngineMath.Sin(Math.PI * fc / sampleRate);

    // the measured momentum of the nectar Fast LP by resonance (0..256): ln(1 - m) is interpolated linearly between the points
    private static readonly (double R, double M)[] NectarMomentum = [(0, 0), (64, 0.633088), (128, 0.866043), (168, 0.929061), (200, 0.957625), (256, 0.983304)];

    /// <summary>The momentum m of the nectar Fast LP for a resonance 0..1 (of 256): the measured table, ln(1 - m) linear between its points.</summary>
    /// <param name="res">The resonance, 0..1.</param>
    /// <returns>m.</returns>
    public static double NectarFastMomentum(double res)
    {
        double r = Math.Clamp(res, 0, 1) * 256;
        if (r <= 0) return 0;
        int i = 0;
        while (i < NectarMomentum.Length - 2 && NectarMomentum[i + 1].R < r) i++;
        (double r0, double m0) = NectarMomentum[i];
        (double r1, double m1) = NectarMomentum[i + 1];
        double t = (r - r0) / (r1 - r0);
        double l = EngineMath.Log(1 - m0) + ((EngineMath.Log(1 - m1) - EngineMath.Log(1 - m0)) * t);
        return 1 - EngineMath.Exp(l);
    }

    /// <summary>The coefficient g of the nectar Fast LP for a cutoff: g = 1 - e^(-2 pi fc / rate).</summary>
    /// <param name="fc">The cutoff in Hz.</param>
    /// <param name="sampleRate">The sample rate.</param>
    /// <returns>g.</returns>
    public static double NectarFastCoefficient(double fc, int sampleRate) => 1 - EngineMath.Exp(-2 * Math.PI * fc / sampleRate);

    // the nectar SVF LP (Chamberlin): low += f band; band += f (x - low - q band); q = 1 - 0.8 res (knob: 1 - r / 320, r 0..256). f is at most 1, the
    // top of the nectar knob: the recurrence is unstable once f^2 + 2 q f >= 4 (f 1.24 at q 1, a cutoff above 9.35 kHz at 44.1 kHz), and above 1 a cutoff that
    // moves every sample can still make it grow
    private double NectarSvf(double x, double fc, double res)
    {
        if (fc != svfFc)
        {
            svfFc = fc;
            svfF = Math.Min(1, NectarSvfCoefficient(fc, sampleRate));
        }

        double f = svfF, q = 1 - (0.8 * res);
        ic1[0] += f * ic2[0];
        ic2[0] += f * (x - ic1[0] - (q * ic2[0]));
        return ic1[0];
    }

    /// <summary>The rate the nectar Fast LP was measured at: its momentum table and its response are those of this rate.</summary>
    public const int NectarFastReferenceRate = 44100;

    /// <summary>
    /// The coefficients (g, a1, a2) of the nectar Fast LP, y = g x + a1 y1 + a2 y2. At the reference rate (44100 Hz) they are g, 1 - g + m and -m as measured. At another rate
    /// the two poles of the reference filter are moved to the same place in time (each pole raised to the power reference rate / rate) and g keeps the gain at DC 1, so the
    /// response (the peak and its height) is the one of the reference rate, e.g. in the 22050 Hz preview.
    /// </summary>
    /// <param name="fc">The cutoff in Hz.</param>
    /// <param name="res">The resonance, 0..1.</param>
    /// <param name="sampleRate">The sample rate.</param>
    /// <param name="math">The maths of the block (#2515): the block's own (SampleMath.Of); there is no default (#2707).</param>
    /// <returns>g, a1 and a2.</returns>
    public static (double G, double A1, double A2) NectarFastCoefficients(double fc, double res, int sampleRate, Ample.Audio.Engine.SampleMath math)
    {
        double g0 = NectarFastCoefficient(fc, NectarFastReferenceRate), m = NectarFastMomentum(res);
        double a1 = 1 - g0 + m;
        if (sampleRate == NectarFastReferenceRate) return (g0, a1, -m);
        double k = (double)NectarFastReferenceRate / sampleRate, disc = (a1 * a1) - (4 * m), sum, product;
        if (disc < 0)
        {
            // a complex pair of radius sqrt(m): r^k (cos k theta +- i sin k theta)
            double rk = EngineMath.Exp(0.5 * k * EngineMath.Log(m)), theta = math.Atan2(System.Math.Sqrt(-disc) / 2, a1 / 2);
            sum = 2 * rk * EngineMath.Cos(k * theta);
            product = rk * rk;
        }
        else
        {
            double root = Math.Sqrt(disc), p1 = (a1 + root) / 2, p2 = (a1 - root) / 2;
            double q1 = p1 > 0 ? EngineMath.Exp(k * EngineMath.Log(p1)) : 0, q2 = p2 > 0 ? EngineMath.Exp(k * EngineMath.Log(p2)) : 0;
            sum = q1 + q2;
            product = q1 * q2;
        }

        return (1 - sum + product, sum, -product);
    }

    // the nectar Fast LP: y = g x + (1 - g + m) y1 - m y2, m from the measured table (NectarFastMomentum; m = 0 is the plain one-pole); the response is the one of 44100 Hz at every rate
    private double NectarFast(double x, double fc, double res)
    {
        if (fc != fastFc || res != fastRes)
        {
            fastFc = fc;
            fastRes = res;
            fastCoefficients = NectarFastCoefficients(fc, res, sampleRate, spec.Maths);
        }

        (double g, double a1, double a2) = fastCoefficients;
        double y = (g * x) + (a1 * pole[0]) + (a2 * pole[1]);
        pole[1] = pole[0];
        pole[0] = y;
        return y;
    }

    // a one-pole (topology preserving): low-pass output, the state in pole[i]
    private double OnePole(int i, double x, double g)
    {
        double v = (x - pole[i]) * g / (1 + g);
        double y = v + pole[i];
        pole[i] = Engine.Vanishing.Settled(y + v);
        return y;
    }

    private double Clean(double x, double fc, double res)
    {
        double g = TanOf(fc);
        string type = spec.Type;
        bool sloped = type is "lowpass" or "highpass" or "bandpass";   // a peak, notch, all-pass or shelf is one stage, whatever the slope
        int stages = sloped ? Stages(spec.Slope) : 1;
        bool extraPole = sloped && spec.Slope is 6 or 18;
        if (type == "bandpass" && stages == 0)
        {
            stages = 1;   // a band-pass is at least 12 dB per octave (6 on each side)
            extraPole = false;
        }

        if (stages == 0)
        {
            double lp = OnePole(0, x, g);
            return type == "highpass" ? x - lp : type == "allpass" ? (2 * lp) - x : lp;
        }

        double y = x;
        for (int s = 0; s < stages; s++)
        {
            // resonance on the last stage only, as in a cascade of a synth
            double k = s == stages - 1 ? 2 - (1.98 * res) : 1.41421356237;
            double a1 = 1 / (1 + (g * (g + k))), a2 = g * a1, a3 = g * a2;
            double v3 = y - ic2[s];
            double v1 = (a1 * ic1[s]) + (a2 * v3);
            double v2 = ic2[s] + (a2 * ic1[s]) + (a3 * v3);
            ic1[s] = Engine.Vanishing.Settled((2 * v1) - ic1[s]);
            ic2[s] = Engine.Vanishing.Settled((2 * v2) - ic2[s]);
            double low = v2, band = v1, high = y - (k * v1) - v2;
            if (gainDb != gainFor) { gainFor = gainDb; gainValue = EngineMath.Exp10(gainDb / 40); }
            double gain = gainValue;   // the square root of the gain
            y = type switch
            {
                "highpass" => high,
                "bandpass" => band * k,
                "notch" => low + high,
                "peak" => y + (k * band * ((gain * gain) - 1)),
                "allpass" => low + high - (k * band),
                "lowshelf" => y + (low * ((gain * gain) - 1)),
                "highshelf" => y + (high * ((gain * gain) - 1)),
                _ => low,
            };
            if (s == stages - 1 && type is "lowpass" or "highpass")
            {
                if (k != levelK || stages != levelStages) { levelK = k; levelStages = stages; levelValue = EngineMath.Pow(k / 2, ResonanceLevel[stages]); }
                y *= levelValue;
            }
        }

        if (extraPole)
        {
            double lp = OnePole(0, y, g);
            y = type == "highpass" ? y - lp : type is "lowpass" ? lp : y;
        }

        return y;
    }

    // a four-pole ladder with the feedback taken one sample late and a tanh at its input; the slope picks the tap (6 to 24), steeper slopes run a second ladder
    private double Ladder(double x, double fc, double res)
    {
        double g = TanOf(fc);
        double k = 4 * res;
        double input = EngineMath.Tanh(x - (k * pole[4]));
        double s1 = OnePole(0, input, g), s2 = OnePole(1, s1, g), s3 = OnePole(2, s2, g), s4 = OnePole(3, s3, g);
        pole[4] = s4;
        double low = spec.Slope switch { <= 6 => s1, <= 12 => s2, <= 18 => s3, _ => s4 };
        return spec.Type switch
        {
            "highpass" => input - low,
            "bandpass" => (s2 - s4) * 2,
            _ => low * (1 + (k / 8)),   // half of the level lost to the feedback is given back: at full resonance and drive a sweep stays below -1 dBFS
        };
    }

    // a diode ladder: every stage sees the difference to the next one (they load each other), the first stage runs at double speed: the squelch of a 303
    private double Diode(double x, double fc, double res)
    {
        double g = TanOf(Math.Min(fc, 0.3 * sampleRate));   // the stages loading each other are unstable above about 0.31 of the rate
        double k = 17 * res;
        double input = EngineMath.Tanh(x - (k * pole[4]));
        double s1 = OnePole(0, input - (0.5 * pole[1]), 2 * g);
        double s2 = OnePole(1, s1 - (0.5 * pole[2]), g);
        double s3 = OnePole(2, s2 - (0.5 * pole[3]), g);
        double s4 = OnePole(3, s3, g);
        pole[4] = s4 * 0.25;
        // the loaded stages pass 1/2.75 at DC, given back; the level is not raised with the resonance (the passband thins as in the circuit), so a full
        // sweep at full resonance and drive peaks near -3 dBFS instead of clipping (the review of #1674 measured +7 dB with a makeup of 2.75 * (1 + k/8))
        return spec.Type == "bandpass" ? (s2 - s4) * 2 : s4 * 2.75;
    }

    private double Comb(double x, double fc, double res)
    {
        double delay = Math.Clamp(sampleRate / fc, 1, comb.Length - 2);
        double read = combAt - delay;
        while (read < 0) read += comb.Length;
        int i = (int)read;
        double frac = read - i, delayed = comb[i % comb.Length] + ((comb[(i + 1) % comb.Length] - comb[i % comb.Length]) * frac);
        double feedback = 0.98 * res * (spec.Type == "comb-" ? -1 : 1);
        double y = x + (feedback * delayed);
        comb[combAt] = y;
        combAt = (combAt + 1) % comb.Length;
        return y * (1 - Math.Abs(feedback) / 2);
    }

    private double Formant(double x, double res)
    {
        double v = Math.Clamp(vowel, 0, 4);
        int a = Math.Min((int)Math.Floor(v), 3);
        double t = v - a, sum = 0;
        for (int i = 0; i < 3; i++)
        {
            double hz = VowelFormants[a][i] + ((VowelFormants[a + 1][i] - VowelFormants[a][i]) * t);
            double gain = VowelGains[a][i] + ((VowelGains[a + 1][i] - VowelGains[a][i]) * t);
            double g = EngineMath.Tan(Math.PI * Math.Min(hz, 0.45 * sampleRate) / sampleRate), k = 0.1 + (0.4 * (1 - res));
            double a1 = 1 / (1 + (g * (g + k))), a2 = g * a1, a3 = g * a2;
            double v3 = x - f2[i], v1 = (a1 * f1[i]) + (a2 * v3), v2 = f2[i] + (a2 * f1[i]) + (a3 * v3);
            f1[i] = Engine.Vanishing.Settled((2 * v1) - f1[i]);
            f2[i] = Engine.Vanishing.Settled((2 * v2) - f2[i]);
            sum += v1 * k * gain;
        }

        return sum;
    }
}

/// <summary>
/// The filters of one voice (plan instrument-depth M3, count and routing): 1 to 3 filters, serial (one after the other), parallel (each gets the sound, their average
/// goes on) or split (oscillator group A into filter 1, group B into filter 2, a third filter after their sum), with a dry/wet mix. JavaScript twin:
/// <c>createFilterBank</c> in web/lib/voice-filters.mjs.
/// </summary>
public sealed class FilterBank
{
    /// <summary>The routings.</summary>
    public static readonly IReadOnlyList<string> Routings = ["serial", "parallel", "split"];

    private readonly Filters[] filters;
    private readonly string routing;
    private double mix;

    /// <summary>Makes the filters of a voice.</summary>
    /// <param name="specs">1 to 3 filters.</param>
    /// <param name="routing">serial, parallel or split.</param>
    /// <param name="mix">The wet part, 0..100 %.</param>
    /// <param name="sampleRate">The sample rate.</param>
    public FilterBank(IReadOnlyList<FilterSpec> specs, string routing, double mix, int sampleRate)
    {
        ArgumentNullException.ThrowIfNull(specs);
        if (specs.Count is < 1 or > 3) throw new ArgumentException("A voice has 1 to 3 filters.", nameof(specs));
        if (!Routings.Contains(routing)) throw new ArgumentException($"Unknown filter routing {routing}.", nameof(routing));
        filters = [.. specs.Select(s => new Filters(s, sampleRate))];
        this.routing = routing;
        this.mix = Math.Clamp(mix, 0, 100) / 100;
    }

    /// <summary>Filters one sample.</summary>
    /// <param name="a">The sound of oscillator group A (with serial and parallel routing: the whole sound).</param>
    /// <param name="b">The sound of oscillator group B (split only; otherwise added to <paramref name="a"/>).</param>
    /// <param name="cutoffs">The cutoff of each filter for this sample.</param>
    /// <returns>The output.</returns>
    public double Process(double a, double b, ReadOnlySpan<double> cutoffs) => Process(a, b, cutoffs, []);

    /// <summary>Sets the wet part from here on (the modulation matrix); JavaScript twin: setMix.</summary>
    /// <param name="percent">The wet part, 0..100 %.</param>
    public void SetMix(double percent) => mix = Math.Clamp(percent, 0, 100) / 100;

    /// <summary>Sets the drive, the gain and the vowel of one filter from here on (twin: set).</summary>
    /// <param name="index">The filter, 0-based.</param>
    /// <param name="drive">The drive, 0..100 %.</param>
    /// <param name="gainDb">The gain of a peak or a shelf, in dB.</param>
    /// <param name="vowel">The vowel of a formant filter, 0..4.</param>
    public void Set(int index, double drive, double gainDb, double vowel) => filters[index].Set(drive, gainDb, vowel);

    /// <summary>Filters one sample with the resonance of each filter for this sample.</summary>
    /// <param name="a">The sound of oscillator group A.</param>
    /// <param name="b">The sound of oscillator group B (split only).</param>
    /// <param name="cutoffs">The cutoff of each filter.</param>
    /// <param name="resonances">The resonance of each filter, 0..100 %, or empty for the written ones.</param>
    /// <returns>The output.</returns>
    public double Process(double a, double b, ReadOnlySpan<double> cutoffs, ReadOnlySpan<double> resonances)
    {
        double dry = a + b, wet;
        switch (routing)
        {
            case "parallel":
                wet = 0;
                for (int i = 0; i < filters.Length; i++) wet += Run(i, dry, cutoffs[i], resonances);
                wet /= filters.Length;
                break;
            case "split" when filters.Length > 1:
                wet = Run(0, a, cutoffs[0], resonances) + Run(1, b, cutoffs[1], resonances);
                if (filters.Length > 2) wet = Run(2, wet, cutoffs[2], resonances);
                break;
            default:
                wet = dry;
                for (int i = 0; i < filters.Length; i++) wet = Run(i, wet, cutoffs[i], resonances);
                break;
        }

        return dry + ((wet - dry) * mix);
    }

    private double Run(int i, double x, double cutoff, ReadOnlySpan<double> resonances) =>
        resonances.Length > i ? filters[i].Process(x, cutoff, resonances[i]) : filters[i].Process(x, cutoff);
}
