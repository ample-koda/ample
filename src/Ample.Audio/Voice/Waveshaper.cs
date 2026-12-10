namespace Ample.Audio.Voice;

/// <summary>The shaper of a voice (plan instrument-depth M8): what it is, before or after the filters.</summary>
/// <param name="Type">soft, hard, fold, tube, asym, bits, rate or quantise.</param>
/// <param name="DriveDb">The gain before the curve, in dB.</param>
/// <param name="Bias">An offset before the curve, -100..100 %; the offset the curve gives for silence is taken away again.</param>
/// <param name="Mix">The shaped part, 0..100 %.</param>
/// <param name="After">True after the filters, false before them.</param>
/// <param name="Bits">The bits of the bit reduction, 1..16.</param>
/// <param name="Downsample">Every this many samples the input is held (the sample-rate reduction), 1..64.</param>
/// <param name="Steps">The levels of quantise, 2..256.</param>
/// <param name="Quality">draft (the curve as it is) or normal (first-order antiderivative anti-aliasing for the curve types).</param>
public sealed record ShaperSpec(string Type, double DriveDb, double Bias, double Mix, bool After, int Bits, int Downsample, int Steps, string Quality)
{
    /// <summary>Gets a value indicating whether the shaper changes the sound at all.</summary>
    public bool Active => Mix > 0;

    /// <summary>Gets a value indicating whether the type is a curve (anti-aliased) and not a reduction.</summary>
    public bool IsCurve => Type is "soft" or "hard" or "fold" or "tube" or "asym";
}

/// <summary>
/// Runs one channel through a <see cref="ShaperSpec"/>, one sample at a time. Whole-number-free arithmetic only: additions, multiplications, divisions, floor and the
/// engine's own power of ten, so every machine and the browser twin give the same samples. The curves are cubic pieces, so their antiderivatives are exact (no logarithm).
/// </summary>
public sealed class Waveshaper
{
    private readonly ShaperSpec spec;
    private double gain, bias, rest, lastDrive, lastBias;
    private double previousIn, previousIntegral, held;
    private int count;
    private bool started;

    /// <summary>Initializes a new instance of the <see cref="Waveshaper"/> class.</summary>
    /// <param name="spec">The shaper.</param>
    public Waveshaper(ShaperSpec spec)
    {
        this.spec = spec ?? throw new ArgumentNullException(nameof(spec));
        gain = Ample.Audio.Engine.EngineMath.Exp10(spec.DriveDb / 20);
        bias = spec.Bias / 100;
        rest = spec.IsCurve ? Curve(spec.Type, bias) : 0;
        lastDrive = spec.DriveDb;
        lastBias = spec.Bias;
    }

    /// <summary>Gets a value indicating whether the shaper changes the sound at all.</summary>
    public bool Active => spec.Active;

    /// <summary>The cubic soft clip: 1.5 u - 0.5 u^3 up to 1, then 1.</summary>
    /// <param name="x">The input.</param>
    /// <returns>The output, -1..1.</returns>
    public static double Soft(double x)
    {
        double u = Math.Clamp(x, -1, 1);
        return (1.5 * u) - (0.5 * u * u * u);
    }

    /// <summary>The antiderivative of <see cref="Soft"/>.</summary>
    /// <param name="x">The input.</param>
    /// <returns>The integral from 0.</returns>
    public static double SoftIntegral(double x)
    {
        double a = Math.Abs(x);
        return a <= 1 ? (0.75 * a * a) - (0.125 * a * a * a * a) : a - 0.375;
    }

    /// <summary>The curve of a type.</summary>
    /// <param name="type">soft, hard, fold, tube or asym.</param>
    /// <param name="x">The input.</param>
    /// <returns>The output.</returns>
    public static double Curve(string type, double x)
    {
        switch (type)
        {
            case "hard":
                return Math.Clamp(x, -1, 1);
            case "fold":
                double w = x - (4 * Math.Floor((x + 1) / 4));
                return w <= 1 ? w : 2 - w;
            case "tube":
                return x >= 0 ? Soft(x) : 0.8 * Soft(x / 0.8);
            case "asym":
                return x >= 0 ? Math.Clamp(x, 0, 1) : Soft(x);
            default:
                return Soft(x);
        }
    }

    /// <summary>The antiderivative of a curve.</summary>
    /// <param name="type">soft, hard, fold, tube or asym.</param>
    /// <param name="x">The input.</param>
    /// <returns>The integral.</returns>
    public static double Integral(string type, double x)
    {
        switch (type)
        {
            case "hard":
                return Math.Abs(x) <= 1 ? x * x / 2 : Math.Abs(x) - 0.5;
            case "fold":
                double w = x - (4 * Math.Floor((x + 1) / 4));
                return w <= 1 ? w * w / 2 : (2 * w) - (w * w / 2) - 1;
            case "tube":
                return x >= 0 ? SoftIntegral(x) : 0.64 * SoftIntegral(x / 0.8);
            case "asym":
                return x >= 0 ? (Math.Abs(x) <= 1 ? x * x / 2 : x - 0.5) : SoftIntegral(x);
            default:
                return SoftIntegral(x);
        }
    }

    /// <summary>Shapes one sample.</summary>
    /// <param name="x">The input, -1..1 for a full-scale signal.</param>
    /// <returns>The output.</returns>
    public double Process(double x) => spec.Mix <= 0 ? x : Process(x, spec.DriveDb, spec.Bias, spec.Mix);

    /// <summary>Shapes one sample with drive, bias and mix moved by the modulation matrix (the type, bits, steps and quality stay as written).</summary>
    /// <param name="x">The input, -1..1 for a full-scale signal.</param>
    /// <param name="driveDb">The drive in dB.</param>
    /// <param name="biasPercent">The bias, -100..100 %.</param>
    /// <param name="mix">The shaped part, 0..100 %; at 0 the input comes out as it is, and the curve still runs so its state follows.</param>
    /// <returns>The output.</returns>
    public double Process(double x, double driveDb, double biasPercent, double mix)
    {
        if (driveDb != lastDrive)
        {
            gain = Ample.Audio.Engine.EngineMath.Exp10(driveDb / 20);
            lastDrive = driveDb;
        }

        if (biasPercent != lastBias)
        {
            bias = biasPercent / 100;
            rest = spec.IsCurve ? Curve(spec.Type, bias) : 0;
            lastBias = biasPercent;
        }

        double u = (x * gain) + bias, y;
        if (spec.IsCurve)
        {
            if (spec.Quality == "draft")
            {
                y = Curve(spec.Type, u);
            }
            else
            {
                double integral = Integral(spec.Type, u);
                double d = u - previousIn;
                y = !started ? Curve(spec.Type, u) : Math.Abs(d) > 1e-9 ? (integral - previousIntegral) / d : Curve(spec.Type, 0.5 * (u + previousIn));
                previousIn = u;
                previousIntegral = integral;
                started = true;
            }

            y -= rest;
        }
        else if (spec.Type == "rate")
        {
            if (count == 0) held = u - bias;
            count = (count + 1) % Math.Max(1, spec.Downsample);
            y = Math.Clamp(held, -1, 1);
        }
        else
        {
            double levels = spec.Type == "bits" ? (double)(1 << (Math.Clamp(spec.Bits, 1, 16) - 1)) : spec.Steps / 2.0;
            y = Math.Floor((Math.Clamp(u - bias, -1, 1) * levels) + 0.5) / levels;
        }

        double wet = Math.Clamp(mix / 100, 0, 1);
        return (x * (1 - wet)) + (y * wet);
    }
}
