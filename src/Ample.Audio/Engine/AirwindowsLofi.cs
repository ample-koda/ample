namespace Ample.Audio.Engine;

/// <summary>
/// The lo-fi models of the <c>bitcrusher</c> block (<c>crusher { model bitglitter }</c> and the others): C# translations of the Airwindows plugins of the same names
/// (MIT licence, Chris Johnson, https://github.com/airwindows/airwindows, <c>plugins/WinVST/&lt;Name&gt;/&lt;Name&gt;Proc.cpp</c>, the <c>processDoubleReplacing</c> of each).
/// Same order of operations and the same <c>double</c> type as the originals; the knobs are the originals' own 0 to 1 values with the originals' defaults. A frame is full scale
/// at 1.0 (the build divides its 16 bit samples by 32768 and multiplies the result back). Differences from the plugins: no dither, no denormal noise (a sample below 1.18e-23
/// is not replaced by a random number). The sine and the non-whole powers come from <see cref="EngineMath"/> (the same bits on every machine, a few units in the last place from
/// the C library the plugin was compiled against); the whole powers are the correctly rounded value, as the C library gives.
/// </summary>
internal sealed class AirwindowsLofi
{
    /// <summary>The models, in the order of the template.</summary>
    internal static readonly string[] Models = ["bitglitter", "derez5", "pockey2"];

    /// <summary>The names of the knobs of a model, in the order of the plugin's own parameters A, B, C and so on.</summary>
    internal static IReadOnlyList<string> KnobNames(string model) => model switch
    {
        "bitglitter" => ["input", "glitter", "output", "dry-wet"],
        "derez5" => ["derez", "trim", "square", "bright", "bassis", "output"],
        "pockey2" => ["defreq", "derez", "dry-wet"],
        _ => [],
    };

    /// <summary>The default knobs of a model (the values of the plugin's constructor).</summary>
    internal static IReadOnlyList<double> Defaults(string model) => model switch
    {
        "bitglitter" => [0.5, 0.0, 0.5, 1.0],
        "derez5" => [1.0, 1.0, 0.0, 1.0, 0.0, 1.0],
        "pockey2" => [0.0, 0.66, 1.0],
        _ => [],
    };

    private readonly string model;
    private readonly double[] knob;   // read at every call of Begin: a knob that turns is a new value in this array
    private readonly double overallscale;

    // BitGlitter: per channel (left, right) what the plugin keeps
    private double ingain, outgain, wet, rateA, rezA, rateB, rezB;
    private readonly double[] ataLast = new double[2], ataHalfway = new double[2], heldA = new double[2], heldB = new double[2];
    private readonly double[] positionA = new double[2], positionB = new double[2], lastOutput = new double[2];

    // DeRez5: the plugin's bezEQ[x][stage] (stage 0 before the de-rez, 1 after it; the cycle counters are shared by both channels), the de-rez points, the direction memory
    private double applyDerez, trimDerez, square, brightBez, brightTrim, bassisBez, bassisTrim, outputLevel;
    private readonly double[] hmA = new double[4], hmB = new double[4], hmC = new double[4], hmD = new double[4];   // [stage * 2 + channel]
    private readonly double[] lmA = new double[4], lmB = new double[4], lmC = new double[4], lmD = new double[4];
    private readonly double[] hmCycle = new double[2], lmCycle = new double[2];
    private readonly double[] pointCycle = new double[2], pointA = new double[2], pointB = new double[2], sDerez = new double[2];
    private readonly double[] lastSampleOf = new double[2], directionCount = new double[2];
    private readonly bool[] goingUp = new bool[2];

    // Pockey2: the hold counter is shared by both channels
    private int freq, rezFactor;
    private double logOf255, pockeyPosition;
    private readonly double[] pockeyLast = new double[2], pockeyHeld = new double[2], pockeyPrevious = new double[2];

    // the plugin never writes its lastSample (it stays 0.0): the held sample is mixed with that constant
    private const double LastSample = 0.0;

    /// <summary>Makes a model.</summary>
    /// <param name="model">bitglitter, derez5 or pockey2.</param>
    /// <param name="sampleRate">The rate of the samples.</param>
    /// <param name="knobs">The knobs (0 to 1), read again at every <see cref="Begin"/>.</param>
    public AirwindowsLofi(string model, int sampleRate, double[] knobs)
    {
        ArgumentNullException.ThrowIfNull(knobs);
        if (Array.IndexOf(Models, model) < 0) throw new ArgumentException("not a lo-fi model: " + model, nameof(model));
        this.model = model;
        knob = knobs;
        double scale = 1.0;
        scale /= 44100.0;
        scale *= sampleRate;
        overallscale = scale;
        Reset();
        Begin();
    }

    // the plugins keep their knobs as float (a VST parameter), so a knob is rounded to float first, as the plugin holds it
    private double K(int index) => (float)(index < knob.Length ? knob[index] : Defaults(model)[index]);

    /// <summary>The work the plugins do once per block before their sample loop: the knobs become the values the loop uses.</summary>
    public void Begin()
    {
        if (model == "derez5")
        {
            BeginDeRez();
            return;
        }

        if (model == "pockey2")
        {
            BeginPockey();
            return;
        }

        double factor = K(1) + 1.0;
        factor = AirwindowsSaturation.ExactPow(factor, 7) + 2.0;
        int divvy = (int)(factor * overallscale);
        rateA = 1.0 / divvy;
        rezA = 0.0016666666666667;
        rateB = 1.61803398875 / divvy;
        rezB = 0.0026666666666667;
        ingain = EngineMath.Pow(10.0, ((K(0) * 36.0) - 18.0) / 14.0);
        outgain = EngineMath.Pow(10.0, ((K(2) * 36.0) - 18.0) / 14.0);
        wet = K(3);
    }

    /// <summary>Forgets what the memories hold (a seek).</summary>
    public void Reset()
    {
        Array.Clear(ataLast);
        Array.Clear(ataHalfway);
        Array.Clear(heldA);
        Array.Clear(heldB);
        Array.Clear(positionA);
        Array.Clear(positionB);
        Array.Clear(lastOutput);
        pockeyPosition = 0.0;
        foreach (double[] a in new[] { pockeyLast, pockeyHeld, pockeyPrevious, hmA, hmB, hmC, hmD, lmA, lmB, lmC, lmD, hmCycle, lmCycle, pointCycle, pointA, pointB, lastSampleOf }) Array.Clear(a);
        for (int c = 0; c < 2; c++)
        {
            sDerez[c] = 1.0;
            directionCount[c] = 1.0;
            goingUp[c] = false;
        }
    }

    /// <summary>One frame in (full scale is 1.0), one frame out.</summary>
    /// <param name="left">The left sample, replaced by the result.</param>
    /// <param name="right">The right sample, replaced by the result.</param>
    public void Next(ref double left, ref double right)
    {
        if (model == "derez5")
        {
            DeRez(ref left, ref right);
            return;
        }

        if (model == "pockey2")
        {
            Pockey(ref left, ref right);
            return;
        }

        left = BitGlitter(left, 0);
        right = BitGlitter(right, 1);
    }

    // ---------------------------------------------------------------- BitGlitter

    // what the plugin does with the quantising of a held sample: subtract the step until it is past zero, then take the remainder
    private static double Quantise(double outputSample, double rez)
    {
        double offset;
        if (outputSample > 0)
        {
            offset = outputSample;
            while (offset > 0) offset -= rez;
            outputSample -= offset;
        }

        if (outputSample < 0)
        {
            offset = outputSample;
            while (offset < 0) offset += rez;
            outputSample -= offset;
        }

        outputSample *= 1.0 - rez;
        if (Math.Abs(outputSample) < rez) outputSample = 0.0;
        return outputSample;
    }

    private double BitGlitter(double inputSample, int c)
    {
        double drySample = inputSample;
        inputSample *= ingain;
        if (inputSample > 1.0) inputSample = 1.0;
        if (inputSample < -1.0) inputSample = -1.0;
        inputSample *= 1.2533141373155;
        inputSample = EngineMath.Sin(inputSample * Math.Abs(inputSample)) / (Math.Abs(inputSample) == 0.0 ? 1 : Math.Abs(inputSample));
        ataHalfway[c] = (inputSample + ataLast[c]) / 2.0;
        ataLast[c] = inputSample;

        // the raw sample
        positionA[c] += rateA;
        double outputSample = heldA[c];
        if (positionA[c] > 1.0)
        {
            positionA[c] -= 1.0;
            heldA[c] = (LastSample * positionA[c]) + (inputSample * (1 - positionA[c]));
            outputSample = (outputSample * 0.5) + (heldA[c] * 0.5);
        }

        inputSample = Quantise(outputSample, rezA);

        // the interpolated sample
        positionB[c] += rateB;
        outputSample = heldB[c];
        if (positionB[c] > 1.0)
        {
            positionB[c] -= 1.0;
            heldB[c] = (LastSample * positionB[c]) + (ataHalfway[c] * (1 - positionB[c]));
            outputSample = (outputSample * 0.5) + (heldB[c] * 0.5);
        }

        ataHalfway[c] = Quantise(outputSample, rezB);
        inputSample += ataHalfway[c];
        inputSample /= 2.0;
        outputSample = (inputSample * (1.0 - (wet / 2))) + (lastOutput[c] * (wet / 2));
        lastOutput[c] = inputSample;
        outputSample *= outgain;
        if (wet < 1.0) outputSample = (drySample * (1.0 - wet)) + (outputSample * wet);
        return outputSample;
    }

    // ---------------------------------------------------------------- DeRez5

    // pow(x, y) of the C library for the exponents DeRez5 uses: a whole exponent is the correctly rounded product, another one is EngineMath's
    private static double Pow(double x, double y) => y is >= 2.0 and <= 12.0 && y == Math.Floor(y) ? AirwindowsSaturation.ExactPow(x, (int)y) : EngineMath.Pow(x, y);

    private void BeginDeRez()
    {
        applyDerez = 1.0 - Pow(K(0), 2.0 + overallscale);
        trimDerez = (1.0 - K(1)) * 16.0 * overallscale;
        square = 1.0 - Pow(K(2), 3.0);
        brightBez = (1.0 - Pow(K(3), 2.0)) * 4.0 * overallscale;
        int stepped = 999999;
        if (brightBez > 1.0)
        {
            stepped = (int)brightBez;
            brightBez = 0.99999999 / stepped;
        }
        else
        {
            brightBez = 1.1;
        }

        brightTrim = 1.0 - (brightBez * ((double)stepped / (stepped + 1.0)));
        double bassRef = Pow(K(4), 4.0);
        bassisBez = (bassRef * 0.25) / overallscale;
        stepped = 999999;
        if (bassisBez > 0.000001) stepped = (int)(1.0 / bassisBez);
        if (bassisBez > 0.0) bassisBez = 0.99999999 / stepped;
        bassisTrim = 1.0 - (bassisBez * ((double)stepped / (stepped + 1.0)));
        outputLevel = K(5);
    }

    // the bezier brightness filter (high-mid) of the plugin at one stage: the first stage feeds half of the sample, the second all of it
    private void Bright(int stage, double feed, ref double inL, ref double inR)
    {
        int l = stage * 2, r = l + 1;
        hmCycle[stage] += brightBez;
        hmA[l] += inL * feed * brightBez;
        hmA[r] += inR * feed * brightBez;
        if (hmCycle[stage] > brightTrim)
        {
            hmD[l] = hmC[l];
            hmC[l] = hmB[l];
            hmB[l] = hmA[l] * (0.5 - (brightBez * 0.082));
            hmA[l] = 0.0;
            hmD[r] = hmC[r];
            hmC[r] = hmB[r];
            hmB[r] = hmA[r] * (0.5 - (brightBez * 0.082));
            hmA[r] = 0.0;
            hmCycle[stage] = 0.0;
        }

        double x = hmCycle[stage];
        inL = hmC[l] + (hmD[l] * (1.0 - x) * (1.0 - x));
        inL += (hmC[l] * 2.0 * (1.0 - x) * x) + (hmB[l] * x * x);
        inL /= brightTrim;
        inR = hmC[r] + (hmD[r] * (1.0 - x) * (1.0 - x));
        inR += (hmC[r] * 2.0 * (1.0 - x) * x) + (hmB[r] * x * x);
        inR /= brightTrim;
    }

    // the bezier bass filter (low-mid) of the plugin at one stage: what it keeps is taken from the sample
    private void Bass(int stage, ref double inL, ref double inR)
    {
        int l = stage * 2, r = l + 1;
        lmCycle[stage] += bassisBez;
        lmA[l] += inL * bassisBez;
        lmA[r] += inR * bassisBez;
        if (lmCycle[stage] > bassisTrim)
        {
            lmD[l] = lmC[l];
            lmC[l] = lmB[l];
            lmB[l] = lmA[l] * (0.5 - (bassisBez * 0.082));
            lmA[l] = 0.0;
            lmD[r] = lmC[r];
            lmC[r] = lmB[r];
            lmB[r] = lmA[r] * (0.5 - (bassisBez * 0.082));
            lmA[r] = 0.0;
            lmCycle[stage] = 0.0;
        }

        double x = lmCycle[stage];
        inL -= (lmC[l] + (lmD[l] * (1.0 - x) * (1.0 - x))) * 0.5;
        inL -= ((lmC[l] * 2.0 * (1.0 - x) * x) + (lmB[l] * x * x)) * 0.5;
        inL /= bassisTrim;
        inR -= (lmC[r] + (lmD[r] * (1.0 - x) * (1.0 - x))) * 0.5;
        inR -= ((lmC[r] * 2.0 * (1.0 - x) * x) + (lmB[r] * x * x)) * 0.5;
        inR /= bassisTrim;
    }

    // the de-rez of one channel: hold a point for a number of samples that the run of the signal in one direction limits, and draw a line from the last point to the next
    private double DeRezPoint(double inputSample, int c)
    {
        pointCycle[c] += sDerez[c];
        if (pointCycle[c] > 0.9999999)
        {
            pointA[c] = pointB[c];
            pointB[c] = inputSample;
            pointCycle[c] = 0.0;
            int stepped = 999999;
            if (applyDerez < 0.999999) stepped = (int)(1.0 / (1.0 - applyDerez));
            if (stepped > directionCount[c]) stepped = (int)directionCount[c];
            if (stepped < 1) stepped = 1;
            sDerez[c] = 0.99999999 / stepped;
        }

        double x = pointCycle[c] * square;
        return sDerez[c] > 0.0 ? pointA[c] + ((pointB[c] - pointA[c]) * x) : 0.0;
    }

    private void DeRez(ref double inputSampleL, ref double inputSampleR)
    {
        if (inputSampleL > lastSampleOf[0] == goingUp[0]) directionCount[0] += applyDerez + trimDerez;
        else directionCount[0] = trimDerez + 1.0;
        goingUp[0] = inputSampleL > lastSampleOf[0];
        lastSampleOf[0] = inputSampleL;
        if (inputSampleR > lastSampleOf[1] == goingUp[1]) directionCount[1] += applyDerez + trimDerez;
        else directionCount[1] = trimDerez + 1.0;
        goingUp[1] = inputSampleR > lastSampleOf[1];
        lastSampleOf[1] = inputSampleR;
        if (brightBez < 1.0) Bright(0, 0.5, ref inputSampleL, ref inputSampleR);
        if (bassisBez > 0.0) Bass(0, ref inputSampleL, ref inputSampleR);
        if (applyDerez + trimDerez > 0.0)
        {
            inputSampleL = DeRezPoint(inputSampleL, 0);
            inputSampleR = DeRezPoint(inputSampleR, 1);
        }

        if (brightBez < 1.0) Bright(1, 1.0, ref inputSampleL, ref inputSampleR);
        if (bassisBez > 0.0) Bass(1, ref inputSampleL, ref inputSampleR);
        if (outputLevel < 1.0)
        {
            inputSampleL *= outputLevel;
            inputSampleR *= outputLevel;
        }
    }

    // ---------------------------------------------------------------- Pockey2

    private void BeginPockey()
    {
        freq = (int)Math.Floor(Pow(K(0), 3.0) * 32.0 * overallscale);
        double rez = 4 + (K(1) * 12.0);
        // 2 to the whole power is exact, any other power is EngineMath's (a whole power of it can come out a hair under, and the plugin truncates)
        rezFactor = rez == Math.Floor(rez) ? 1 << (int)rez : (int)EngineMath.Pow(2.0, rez);
        wet = K(2);
        logOf255 = EngineMath.Log(255.0);
    }

    // the mu-law encode of the plugin: clip, then a logarithmic curve of the size
    private double PockeyEncode(double x)
    {
        if (x > 1.0) x = 1.0;
        if (x < -1.0) x = -1.0;
        if (x > 0) x = EngineMath.Log(1.0 + (255 * Math.Abs(x))) / logOf255;
        if (x < 0) x = -EngineMath.Log(1.0 + (255 * Math.Abs(x))) / logOf255;
        return x;
    }

    // the whole-number steps of the plugin, away from zero in neither direction (towards zero for both signs), then the mu-law decode
    private double PockeyDecode(double x)
    {
        x *= rezFactor;
        if (x > 0) x = Math.Floor(x);
        if (x < 0) x = -Math.Floor(-x);
        x /= rezFactor;
        if (x > 1.0) x = 1.0;
        if (x < -1.0) x = -1.0;
        if (x > 0) x = (EngineMath.Pow(256, Math.Abs(x)) - 1.0) / 255;
        if (x < 0) x = -(EngineMath.Pow(256, Math.Abs(x)) - 1.0) / 255;
        return x;
    }

    private void Pockey(ref double inputSampleL, ref double inputSampleR)
    {
        double drySampleL = inputSampleL, drySampleR = inputSampleR;
        inputSampleL = PockeyDecode(PockeyEncode(inputSampleL));
        inputSampleR = PockeyDecode(PockeyEncode(inputSampleR));
        double blurL = 0.618033988749894848204586 - (Math.Abs(inputSampleL - pockeyLast[0]) * overallscale);
        if (blurL < 0.0) blurL = 0.0;
        double blurR = 0.618033988749894848204586 - (Math.Abs(inputSampleR - pockeyLast[1]) * overallscale);
        if (blurR < 0.0) blurR = 0.0;
        if (pockeyPosition < 1)
        {
            pockeyPosition = freq;
            pockeyHeld[0] = inputSampleL;
            pockeyHeld[1] = inputSampleR;
        }

        inputSampleL = pockeyHeld[0];
        inputSampleR = pockeyHeld[1];
        pockeyLast[0] = drySampleL;
        pockeyLast[1] = drySampleR;
        pockeyPosition--;
        inputSampleL = (inputSampleL * blurL) + (pockeyPrevious[0] * (1.0 - blurL));
        inputSampleR = (inputSampleR * blurR) + (pockeyPrevious[1] * (1.0 - blurR));
        pockeyPrevious[0] = pockeyHeld[0];
        pockeyPrevious[1] = pockeyHeld[1];
        if (wet != 1.0)
        {
            inputSampleL = (inputSampleL * wet) + (drySampleL * (1.0 - wet));
            inputSampleR = (inputSampleR * wet) + (drySampleR * (1.0 - wet));
        }
    }
}
