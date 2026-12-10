namespace Ample.Audio.Engine;

/// <summary>
/// The saturation models of the <c>distortion</c> block (<c>saturation { model density3 }</c> and the others): Density3, PurestDrive, Mackity and Tube2, C# translations of
/// the Airwindows plugins of the same names (MIT licence, Chris Johnson, https://github.com/airwindows/airwindows, <c>plugins/WinVST/&lt;Name&gt;/&lt;Name&gt;Proc.cpp</c>,
/// the <c>processDoubleReplacing</c> of each). Same order of operations and the same <c>double</c> type as the originals; the knobs are the originals' own 0 to 1 values
/// with the originals' defaults. A frame is full scale at 1.0 (the build divides its 16 bit samples by 32768 and multiplies the result back).
/// Differences from the plugins: no dither (the 64 bit versions have none; the 32 bit dither is not ported), no denormal noise (the plugins replace a sample below 1.18e-23 by
/// a random number; the output here is 16 bit and the same on every machine), the random start values of the noise generators are gone with it. The sine of PurestDrive
/// and the tangent of Mackity's filter come from <see cref="EngineMath"/> (the same bits on every machine, a few units in the last place from the C library the plugin
/// was compiled against); the powers of Density3 and Mackity are the correctly rounded value, as the C library gives.
/// </summary>
internal sealed class AirwindowsSaturation
{
    /// <summary>The models, in the order of the template.</summary>
    internal static readonly string[] Models = ["density3", "purestdrive", "mackity", "tube2", "peaksonly", "desk4"];

    /// <summary>The names of the knobs of a model, in the order of the plugin's own parameters A, B, C and D.</summary>
    internal static IReadOnlyList<string> KnobNames(string model) => model switch
    {
        "density3" => ["density", "highpass", "output", "dry-wet"],
        "purestdrive" => ["drive"],
        "mackity" => ["in-trim", "out-pad"],
        "tube2" => ["input", "tube"],
        "desk4" => ["overdrive", "hi-choke", "power-sag", "frequency", "output-trim", "dry-wet"],
        _ => [],
    };

    /// <summary>The default knobs of a model (the values of the plugin's constructor).</summary>
    internal static IReadOnlyList<double> Defaults(string model) => model switch
    {
        "density3" => [0.0, 0.0, 1.0, 1.0],
        "purestdrive" => [0.0],
        "mackity" => [0.1, 1.0],
        "tube2" => [0.5, 0.5],
        "desk4" => [0.27, 0.18, 0.26, 0.54, 0.84, 1.0],
        _ => [],
    };

    private const double PiOver2 = 1.5707963267948966;   // M_PI_2

    private readonly string model;
    private readonly double[] knob;   // read at every call of Begin: a knob that turns is a new value in this array
    private readonly double overallscale;

    // Density3
    private double density, iirAmount, output, wet;
    private readonly double[] iir = new double[2];

    // PurestDrive
    private double intensity;
    private readonly double[] previous = new double[2];

    // Mackity: the two filters' coefficients (index 2 to 6) and memories (7 to 14, left then right) as the plugin keeps them in biquadA and biquadB
    private readonly double[] biquadA = new double[15], biquadB = new double[15];
    private readonly double[] iirA = new double[2], iirB = new double[2];
    private double iirAmountA, iirAmountB, inTrim, outPad;

    // PeaksOnly (no knobs): four allpass delay lines per channel in one array (line a, b, c, d, each left then right, 1503 doubles each), their write places and lengths
    private const int PeakLine = 1503;
    private static readonly int[] PeakPrimes = [149, 179, 191, 223];
    private readonly double[] peakBuffer = new double[8 * PeakLine];
    private readonly int[] peakAt = [1, 1, 1, 1];
    private readonly int[] peakLength = new int[4];

    // Desk4: two 10000-place rings of the rectified input (left then right), their shared write place, and the memories per channel
    private const int DeskRing = 10000;
    private readonly double[] deskRing = new double[2 * DeskRing];
    private int gcount;
    private int offsetA;
    private double deskGain, gaintrim, slewgain, prevslew, intensityD, balanceA, balanceB, outputgain, deskWet;
    private readonly double[] deskControl = new double[2], deskLast = new double[2], deskLastOut = new double[2], deskLastSlew = new double[2];

    // Tube2
    private double inputPad, asymPad, gainscaling, outputscaling;
    private int powerfactor;
    private readonly double[] prev = new double[6];   // previousSampleA to F

    /// <summary>Makes a model.</summary>
    /// <param name="model">density3, purestdrive, mackity, tube2 or peaksonly or desk4.</param>
    /// <param name="sampleRate">The rate of the samples.</param>
    /// <param name="knobs">The knobs (0 to 1), read again at every <see cref="Begin"/>.</param>
    public AirwindowsSaturation(string model, int sampleRate, double[] knobs)
    {
        ArgumentNullException.ThrowIfNull(knobs);
        if (Array.IndexOf(Models, model) < 0) throw new ArgumentException("not a saturation model: " + model, nameof(model));
        this.model = model;
        knob = knobs;
        double scale = 1.0;
        scale /= 44100.0;
        scale *= sampleRate;
        overallscale = scale;
        if (model == "mackity") MackityCoefficients(sampleRate);
        Begin();
    }

    // the plugins keep their knobs as float (a VST parameter), so a knob is rounded to float first, as the plugin holds it
    private double K(int index) => (float)(index < knob.Length ? knob[index] : Defaults(model)[index]);

    /// <summary>The work the plugins do once per block before their sample loop: the knobs become the values the loop uses.</summary>
    public void Begin()
    {
        switch (model)
        {
            case "density3":
                density = K(0) * 5.0;
                iirAmount = ExactPow(K(1), 3) / overallscale;
                if (iirAmount == 0.0) Array.Clear(iir);
                output = K(2);
                wet = K(3);
                break;

            case "purestdrive":
                intensity = K(0);
                break;

            case "mackity":
                inTrim = K(0) * 10.0;
                outPad = K(1);
                inTrim *= inTrim;
                iirAmountA = 0.001860867 / overallscale;
                iirAmountB = 0.000287496 / overallscale;
                break;

            case "desk4":
                {
                    deskGain = (ExactPow(K(0), 2) * 10) + 0.0001;
                    gaintrim = (ExactPow(K(0), 2) * 2) + 1.0;
                    slewgain = (ExactPow(K(1), 3) * 40) + 0.0001;
                    prevslew = 0.105;
                    intensityD = (ExactPow(K(2), 6) * 15) + 0.0001;
                    double depthA = (ExactPow(K(3), 4) * 940) + 0.00001;
                    offsetA = (int)(depthA * overallscale);
                    if (offsetA < 1) offsetA = 1;
                    if (offsetA > 4880) offsetA = 4880;
                    balanceB = 0.0001;
                    slewgain *= overallscale;
                    prevslew *= overallscale;
                    balanceB /= overallscale;
                    outputgain = K(4);
                    deskWet = K(5);
                    balanceA = 1.0 - balanceB;
                    break;
                }

            case "peaksonly":
                {
                    // these are 'good' primes, spacing out the allpasses (the plugin's (int)149.0 * overallscale is a double that is cut to an int)
                    for (int i = 0; i < 4; i++) peakLength[i] = Math.Min((int)(PeakPrimes[i] * overallscale), PeakLine - 1);
                    break;
                }

            default:
                {
                    inputPad = K(0);
                    double iterations = 1.0 - K(1);
                    powerfactor = (int)((9.0 * iterations) + 1);
                    asymPad = powerfactor;
                    gainscaling = 1.0 / (powerfactor + 1);
                    outputscaling = 1.0 + (1.0 / powerfactor);
                    break;
                }
        }
    }

    /// <summary>Forgets what the filters and memories hold (a seek).</summary>
    public void Reset()
    {
        Array.Clear(iir);
        Array.Clear(previous);
        Array.Clear(iirA);
        Array.Clear(iirB);
        Array.Clear(prev);
        Array.Clear(peakBuffer);
        Array.Clear(deskRing);
        Array.Clear(deskControl);
        Array.Clear(deskLast);
        Array.Clear(deskLastOut);
        Array.Clear(deskLastSlew);
        gcount = 0;
        for (int i = 0; i < 4; i++) peakAt[i] = 1;
        for (int i = 7; i < 15; i++) biquadA[i] = biquadB[i] = 0.0;
    }

    /// <summary>One frame in (full scale is 1.0), one frame out.</summary>
    /// <param name="left">The left sample, replaced by the result.</param>
    /// <param name="right">The right sample, replaced by the result.</param>
    public void Next(ref double left, ref double right)
    {
        switch (model)
        {
            case "density3":
                left = Density(left, 0);
                right = Density(right, 1);
                break;

            case "purestdrive":
                left = Purest(left, 0);
                right = Purest(right, 1);
                break;

            case "mackity":
                Mackity(ref left, ref right);
                break;

            case "peaksonly":
                Peaks(ref left, ref right);
                break;

            case "desk4":
                Desk(ref left, ref right);
                break;

            default:
                Tube(ref left, ref right);
                break;
        }
    }

    // ---------------------------------------------------------------- Density3

    private double Density(double inputSample, int c)
    {
        double drySample = inputSample;
        iir[c] = (iir[c] * (1.0 - iirAmount)) + (inputSample * iirAmount);
        inputSample -= iir[c];
        double altered = inputSample;
        if (density > 1.0)
        {
            altered = Math.Max(Math.Min(inputSample * density * PiOver2, PiOver2), -PiOver2);
            double x = altered * altered;
            double temp = altered * x;
            altered -= temp / 6.0;
            temp *= x;
            altered += temp / 120.0;
            temp *= x;
            altered -= temp / 5040.0;
            temp *= x;
            altered += temp / 362880.0;
            temp *= x;
            altered -= temp / 39916800.0;
        }

        if (density < 1.0)
        {
            altered = Math.Max(Math.Min(inputSample, 1.0), -1.0);
            double polarity = altered;
            double x = inputSample * altered;
            double temp = x;
            altered = temp / 2.0;
            temp *= x;
            altered -= temp / 24.0;
            temp *= x;
            altered += temp / 720.0;
            temp *= x;
            altered -= temp / 40320.0;
            temp *= x;
            altered += temp / 3628800.0;
            altered *= polarity < 0.0 ? -1.0 : 1.0;
        }

        if (density > 2.0) inputSample = altered;
        else inputSample = (inputSample * (1.0 - Math.Abs(density - 1.0))) + (altered * Math.Abs(density - 1.0));
        return (drySample * (1.0 - wet)) + (inputSample * output * wet);
    }

    // ---------------------------------------------------------------- PurestDrive

    private double Purest(double inputSample, int c)
    {
        double drySample = inputSample;
        inputSample = EngineMath.Sin(inputSample);
        double apply = Math.Abs(previous[c] + inputSample) / 2.0 * intensity;
        inputSample = (drySample * (1.0 - apply)) + (inputSample * apply);
        previous[c] = EngineMath.Sin(drySample);
        return inputSample;
    }

    // ---------------------------------------------------------------- Mackity

    private void MackityCoefficients(int sampleRate)
    {
        biquadB[0] = biquadA[0] = 19160.0 / sampleRate;
        biquadA[1] = 0.431684981684982;
        biquadB[1] = 1.1582298;
        double k = EngineMath.Tan(Math.PI * biquadA[0]);   // lowpass
        double norm = 1.0 / (1.0 + (k / biquadA[1]) + (k * k));
        biquadA[2] = k * k * norm;
        biquadA[3] = 2.0 * biquadA[2];
        biquadA[4] = biquadA[2];
        biquadA[5] = 2.0 * ((k * k) - 1.0) * norm;
        biquadA[6] = (1.0 - (k / biquadA[1]) + (k * k)) * norm;
        k = EngineMath.Tan(Math.PI * biquadB[0]);
        norm = 1.0 / (1.0 + (k / biquadB[1]) + (k * k));
        biquadB[2] = k * k * norm;
        biquadB[3] = 2.0 * biquadB[2];
        biquadB[4] = biquadB[2];
        biquadB[5] = 2.0 * ((k * k) - 1.0) * norm;
        biquadB[6] = (1.0 - (k / biquadB[1]) + (k * k)) * norm;
    }

    private void Mackity(ref double left, ref double right)
    {
        double inputSampleL = left, inputSampleR = right;
        if (Math.Abs(iirA[0]) < 1.18e-37) iirA[0] = 0.0;
        iirA[0] = (iirA[0] * (1.0 - iirAmountA)) + (inputSampleL * iirAmountA);
        inputSampleL -= iirA[0];
        if (Math.Abs(iirA[1]) < 1.18e-37) iirA[1] = 0.0;
        iirA[1] = (iirA[1] * (1.0 - iirAmountA)) + (inputSampleR * iirAmountA);
        inputSampleR -= iirA[1];
        if (inTrim != 1.0)
        {
            inputSampleL *= inTrim;
            inputSampleR *= inTrim;
        }

        double[] a = biquadA, b = biquadB;
        double outSampleL = (a[2] * inputSampleL) + (a[3] * a[7]) + (a[4] * a[8]) - (a[5] * a[9]) - (a[6] * a[10]);
        a[8] = a[7];
        a[7] = inputSampleL;
        inputSampleL = outSampleL;
        a[10] = a[9];
        a[9] = inputSampleL;   // DF1 left
        double outSampleR = (a[2] * inputSampleR) + (a[3] * a[11]) + (a[4] * a[12]) - (a[5] * a[13]) - (a[6] * a[14]);
        a[12] = a[11];
        a[11] = inputSampleR;
        inputSampleR = outSampleR;
        a[14] = a[13];
        a[13] = inputSampleR;   // DF1 right
        if (inputSampleL > 1.0) inputSampleL = 1.0;
        if (inputSampleL < -1.0) inputSampleL = -1.0;
        inputSampleL -= ExactPow(inputSampleL, 5) * 0.1768;
        if (inputSampleR > 1.0) inputSampleR = 1.0;
        if (inputSampleR < -1.0) inputSampleR = -1.0;
        inputSampleR -= ExactPow(inputSampleR, 5) * 0.1768;
        outSampleL = (b[2] * inputSampleL) + (b[3] * b[7]) + (b[4] * b[8]) - (b[5] * b[9]) - (b[6] * b[10]);
        b[8] = b[7];
        b[7] = inputSampleL;
        inputSampleL = outSampleL;
        b[10] = b[9];
        b[9] = inputSampleL;
        outSampleR = (b[2] * inputSampleR) + (b[3] * b[11]) + (b[4] * b[12]) - (b[5] * b[13]) - (b[6] * b[14]);
        b[12] = b[11];
        b[11] = inputSampleR;
        inputSampleR = outSampleR;
        b[14] = b[13];
        b[13] = inputSampleR;
        if (Math.Abs(iirB[0]) < 1.18e-37) iirB[0] = 0.0;
        iirB[0] = (iirB[0] * (1.0 - iirAmountB)) + (inputSampleL * iirAmountB);
        inputSampleL -= iirB[0];
        if (Math.Abs(iirB[1]) < 1.18e-37) iirB[1] = 0.0;
        iirB[1] = (iirB[1] * (1.0 - iirAmountB)) + (inputSampleR * iirAmountB);
        inputSampleR -= iirB[1];
        if (outPad != 1.0)
        {
            inputSampleL *= outPad;
            inputSampleR *= outPad;
        }

        left = inputSampleL;
        right = inputSampleR;
    }

    // ---------------------------------------------------------------- Tube2

    private void Tube(ref double left, ref double right)
    {
        double inputSampleL = left, inputSampleR = right;
        if (inputPad < 1.0)
        {
            inputSampleL *= inputPad;
            inputSampleR *= inputPad;
        }

        if (overallscale > 1.9)
        {
            double stored = inputSampleL;
            inputSampleL += prev[0];
            prev[0] = stored;
            inputSampleL *= 0.5;
            stored = inputSampleR;
            inputSampleR += prev[1];
            prev[1] = stored;
            inputSampleR *= 0.5;
        }   // for high sample rates on this plugin we are going to do a simple average

        if (inputSampleL > 1.0) inputSampleL = 1.0;
        if (inputSampleL < -1.0) inputSampleL = -1.0;
        if (inputSampleR > 1.0) inputSampleR = 1.0;
        if (inputSampleR < -1.0) inputSampleR = -1.0;
        // flatten bottom, point top of sine waveshaper L
        inputSampleL /= asymPad;
        double sharpen = -inputSampleL;
        if (sharpen > 0.0) sharpen = 1.0 + Math.Sqrt(sharpen);
        else sharpen = 1.0 - Math.Sqrt(-sharpen);
        inputSampleL -= inputSampleL * Math.Abs(inputSampleL) * sharpen * 0.25;
        inputSampleL *= asymPad;
        // flatten bottom, point top of sine waveshaper R
        inputSampleR /= asymPad;
        sharpen = -inputSampleR;
        if (sharpen > 0.0) sharpen = 1.0 + Math.Sqrt(sharpen);
        else sharpen = 1.0 - Math.Sqrt(-sharpen);
        inputSampleR -= inputSampleR * Math.Abs(inputSampleR) * sharpen * 0.25;
        inputSampleR *= asymPad;
        // original Tube algorithm: powerfactor widens the more linear region of the wave
        double factor = inputSampleL;   // left channel
        for (int x = 0; x < powerfactor; x++) factor *= inputSampleL;
        if ((powerfactor % 2 == 1) && (inputSampleL != 0.0)) factor = factor / inputSampleL * Math.Abs(inputSampleL);
        factor *= gainscaling;
        inputSampleL -= factor;
        inputSampleL *= outputscaling;
        factor = inputSampleR;   // right channel
        for (int x = 0; x < powerfactor; x++) factor *= inputSampleR;
        if ((powerfactor % 2 == 1) && (inputSampleR != 0.0)) factor = factor / inputSampleR * Math.Abs(inputSampleR);
        factor *= gainscaling;
        inputSampleR -= factor;
        inputSampleR *= outputscaling;
        if (overallscale > 1.9)
        {
            double stored = inputSampleL;
            inputSampleL += prev[2];
            prev[2] = stored;
            inputSampleL *= 0.5;
            stored = inputSampleR;
            inputSampleR += prev[3];
            prev[3] = stored;
            inputSampleR *= 0.5;
        }

        // hysteresis and spiky fuzz L
        double slew = prev[4] - inputSampleL;
        if (overallscale > 1.9)
        {
            double stored = inputSampleL;
            inputSampleL += prev[4];
            prev[4] = stored;
            inputSampleL *= 0.5;
        }
        else
        {
            prev[4] = inputSampleL;
        }

        if (slew > 0.0) slew = 1.0 + (Math.Sqrt(slew) * 0.5);
        else slew = 1.0 - (Math.Sqrt(-slew) * 0.5);
        inputSampleL -= inputSampleL * Math.Abs(inputSampleL) * slew * gainscaling;
        if (inputSampleL > 0.52) inputSampleL = 0.52;
        if (inputSampleL < -0.52) inputSampleL = -0.52;
        inputSampleL *= 1.923076923076923;
        // hysteresis and spiky fuzz R
        slew = prev[5] - inputSampleR;
        if (overallscale > 1.9)
        {
            double stored = inputSampleR;
            inputSampleR += prev[5];
            prev[5] = stored;
            inputSampleR *= 0.5;
        }
        else
        {
            prev[5] = inputSampleR;
        }

        if (slew > 0.0) slew = 1.0 + (Math.Sqrt(slew) * 0.5);
        else slew = 1.0 - (Math.Sqrt(-slew) * 0.5);
        inputSampleR -= inputSampleR * Math.Abs(inputSampleR) * slew * gainscaling;
        if (inputSampleR > 0.52) inputSampleR = 0.52;
        if (inputSampleR < -0.52) inputSampleR = -0.52;
        inputSampleR *= 1.923076923076923;
        left = inputSampleL;
        right = inputSampleR;
    }

    // ---------------------------------------------------------------- the power of a whole number

    /// <summary>
    /// <c>pow(x, n)</c> of the C library for a whole <paramref name="n"/> of 2 or more, correctly rounded: the product is kept in two doubles (Dekker's exact product, no fused
    /// multiply-add, so JavaScript runs the same steps) and rounded once at the end. The C library's own <c>pow</c> is correctly rounded in all but a rare case.
    /// </summary>
    /// <param name="x">The base.</param>
    /// <param name="n">The exponent, 2 or more.</param>
    /// <returns>x to the power n.</returns>
    internal static double ExactPow(double x, int n)
    {
        double hi = x, lo = 0.0;
        for (int i = 1; i < n; i++)
        {
            (double ph, double pl) = TwoProduct(hi, x);
            pl += lo * x;
            double s = ph + pl;
            lo = pl - (s - ph);
            hi = s;
        }

        return hi + lo;
    }

    private static (double Hi, double Lo) TwoProduct(double a, double b)
    {
        double p = a * b;
        double c = 134217729.0 * a;
        double ah = c - (c - a), al = a - ah;
        c = 134217729.0 * b;
        double bh = c - (c - b), bl = b - bh;
        double e = ((((ah * bh) - p) + (ah * bl)) + (al * bh)) + (al * bl);
        return (p, e);
    }

    // ---------------------------------------------------------------- PeaksOnly

    // the plugin's clip to full scale before every arc sine ("without this, you can get a NaN condition")
    private static double PeakAsin(double x)
    {
        if (x > 1.0) x = 1.0;
        if (x < -1.0) x = -1.0;
        return EngineMath.Asin(x);
    }

    // one Midiverb-style allpass of a line, for one channel: line * 2 + channel is the delay line of the array
    private double PeakAllpass(double inputSample, int line, int channel)
    {
        int offset = ((line * 2) + channel) * PeakLine;
        int m = peakLength[line];
        int allpasstemp = peakAt[line] - 1;
        if (allpasstemp < 0 || allpasstemp > m) allpasstemp = m;
        inputSample -= peakBuffer[offset + allpasstemp] * 0.5;
        peakBuffer[offset + peakAt[line]] = inputSample;
        inputSample *= 0.5;
        return inputSample;
    }

    private void Peaks(ref double left, ref double right)
    {
        double inputSampleL = PeakAsin(left), inputSampleR = PeakAsin(right);
        for (int line = 0; line < 4; line++)
        {
            inputSampleL = PeakAllpass(inputSampleL, line, 0);
            inputSampleR = PeakAllpass(inputSampleR, line, 1);
            int m = peakLength[line];
            int at = peakAt[line] - 1;
            if (at < 0 || at > m) at = m;
            peakAt[line] = at;
            inputSampleL += peakBuffer[(line * 2 * PeakLine) + at];
            inputSampleR += peakBuffer[(((line * 2) + 1) * PeakLine) + at];
            inputSampleL = PeakAsin(inputSampleL);
            inputSampleR = PeakAsin(inputSampleR);
        }

        left = inputSampleL * 0.63679;   // scale it to 0dB output at full blast
        right = inputSampleR * 0.63679;
    }

    // ---------------------------------------------------------------- Desk4

    private void Desk(ref double left, ref double right)
    {
        if (gcount < 0 || gcount > 4900) gcount = 4900;
        left = DeskChannel(left, 0);
        right = DeskChannel(right, 1);
        gcount--;
    }

    // the sine of the drive sections is limited to its first quarter wave (the plugin's 1.57079633)
    private static double DeskSine(double x) => x > 1.57079633 ? 1.0 : EngineMath.Sin(x);

    private double DeskChannel(double inputSample, int c)
    {
        double drySample = inputSample;
        int ring = c * DeskRing;
        deskRing[ring + gcount + 4900] = deskRing[ring + gcount] = Math.Abs(inputSample) * intensityD;
        deskControl[c] += deskRing[ring + gcount] / offsetA;
        deskControl[c] -= deskRing[ring + gcount + offsetA] / offsetA;
        deskControl[c] -= 0.000001;
        double clamp = 1;
        if (deskControl[c] < 0) deskControl[c] = 0;
        if (deskControl[c] > 1)
        {
            clamp -= deskControl[c] - 1;
            deskControl[c] = 1;
        }

        if (clamp < 0.5) clamp = 0.5;
        // control = 0 to 1
        double thickness = ((1.0 - deskControl[c]) * 2.0) - 1.0;
        double output = Math.Abs(thickness);
        double bridgerectifier = Math.Abs(inputSample);
        if (bridgerectifier > 1.57079633) bridgerectifier = 1.57079633;
        // max value for sine function
        if (thickness > 0) bridgerectifier = EngineMath.Sin(bridgerectifier);
        else bridgerectifier = 1 - EngineMath.Cos(bridgerectifier);
        // produce either boosted or starved version
        if (inputSample > 0) inputSample = (inputSample * (1 - output)) + (bridgerectifier * output);
        else inputSample = (inputSample * (1 - output)) - (bridgerectifier * output);
        // blend according to density control
        inputSample *= clamp;
        double slew = inputSample - deskLast[c];
        deskLast[c] = inputSample;
        bridgerectifier = Math.Abs(slew * slewgain);
        bridgerectifier = DeskSine(bridgerectifier);
        if (slew > 0) slew = bridgerectifier / slewgain;
        else slew = -(bridgerectifier / slewgain);
        inputSample = (deskLastOut[c] * balanceA) + (deskLast[c] * balanceB) + slew;
        // go from last slewed, but include some raw values
        deskLastOut[c] = inputSample;
        double combSample = Math.Abs(drySample * deskLast[c]);
        if (combSample > 1.0) combSample = 1.0;
        // bailout for very high input gains
        inputSample -= deskLastSlew[c] * combSample * prevslew;
        deskLastSlew[c] = slew;
        // slew interaction with previous slew
        inputSample *= deskGain;
        bridgerectifier = DeskSine(Math.Abs(inputSample));
        if (inputSample > 0) inputSample = bridgerectifier;
        else inputSample = -bridgerectifier;
        // drive section
        inputSample /= deskGain;
        inputSample *= gaintrim;
        // end of Desk section
        if (outputgain != 1.0) inputSample *= outputgain;
        if (deskWet != 1.0) inputSample = (inputSample * deskWet) + (drySample * (1.0 - deskWet));
        return inputSample;
    }
}
