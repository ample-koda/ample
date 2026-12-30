namespace Ample.Audio.Engine;

/// <summary>
/// The tape block: a port of the Airwindows plugin ToTape9 (MIT licence, Chris Johnson, https://github.com/airwindows/airwindows), its double-precision
/// path (<c>processDoubleReplacing</c> of <c>plugins/LinuxVST/src/ToTape9/ToTape9Proc.cpp</c>). In order: input gain, "Dubly" encode (a tilt that
/// compands the highs), flutter (a wandering delay of up to about 11 ms), bias (nine golden-ratio slew limiters, or a sticky under-bias), a tiny
/// hysteresis, TapeHack2 (slew-dependent averaging around a Taylor-series saturation), head bump (a resonant low bump driven by a soft-clipped
/// integrator), "Dubly" decode, output gain and ClipOnly3. Differences from the plugin: no denormal noise on silent input, the two random generators
/// of the flutter and the clipper start from fixed numbers, the knobs are the plugin's float values, and pow, sin, tan and log come from
/// <see cref="EngineMath"/> (so every machine gives the same bytes). JavaScript twin: <c>ToTape9Core</c> in web/lib/tape-core.mjs, the same doubles.
/// </summary>
internal sealed class ToTape9Core
{
    private const double Phi = 1.618033988749894848204586, TwoPi = Math.PI * 2.0, Uint32Max = 4294967295.0;
    private const int Gslew = 27, HdbFreq = 0, HdbReso = 1, HdbA0 = 2, HdbA1 = 3, HdbA2 = 4, HdbB1 = 5, HdbB2 = 6, S1 = 7, S2 = 8;

    // the fixed start values of the plugin's random generators (it takes rand(); these are any numbers above 16386)
    internal const uint SeedLeft = 0x9E3779B9, SeedRight = 0x7F4A7C15;

    private readonly double overallscale;
    private double inputGain, dublyAmount, outlyAmount, iirEncFreq, iirDecFreq, flutDepth, flutFrequency, bias, underBias;
    private double headBumpDrive, headBumpMix, outputGain;
    private readonly int spacing, slewsing;
    private readonly double[] gslew = new double[Gslew];
    private readonly double[] hdbA = new double[7], hdbB = new double[7];

    private readonly double[] iirEnc = new double[2], iirDec = new double[2], compEnc = [1.0, 1.0], compDec = [1.0, 1.0], avgEnc = new double[2], avgDec = new double[2];
    private readonly double[][] d = [new double[1002], new double[1002]];
    private readonly double[] sweep = [Math.PI, Math.PI], nextmax = [0.5, 0.5];
    private readonly long[] fpd = [SeedLeft, SeedRight];   // uint values, kept as long so the Pulse twin can save them
    [Streaming.NotState]
    private readonly FlutterPlace place = new();   // worked out from the frame alone
    private const int Glide = 441;   // the frames in which the flutter goes over to another place
    private readonly double[] leaving = new double[2];   // the delay it had there
    private long marked;   // the frame from which the flutter is where the build has it, or -1
    private int fade;
    private int gcount;
    private readonly double[] hysteresis = new double[2], headBump = new double[2], lastDark = new double[2];
    private readonly double[][] hdbStateA = [new double[2], new double[2]], hdbStateB = [new double[2], new double[2]];
    private readonly double[][][] avg = [[new double[33], new double[17], new double[9], new double[5], new double[3]], [new double[33], new double[17], new double[9], new double[5], new double[3]]];
    private readonly double[][][] post = [[new double[33], new double[17], new double[9], new double[5], new double[3]], [new double[33], new double[17], new double[9], new double[5], new double[3]]];
    private int avgPos;
    private static readonly int[] Sizes = [32, 16, 8, 4, 2];
    private readonly double[] frame = new double[2], slewNow = new double[2], bumpNow = new double[2];   // reused every frame: no garbage
    private readonly double[] lastSample = new double[2];
    private readonly bool[] wasPosClip = new bool[2], wasNegClip = new bool[2];
    private readonly double[][] intermediate = [new double[17], new double[17]], slew = [new double[33], new double[33]];

    /// <summary>The knobs are the plugin's nine 0 to 1 values (Input, Tilt, Shape, Flutter, FlutSpd, Bias, HeadBmp, HeadFrq, Output).</summary>
    public ToTape9Core(int sampleRate, double[] knobs)
    {
        ArgumentNullException.ThrowIfNull(knobs);
        // the plugin keeps its knobs as float
        double a = (float)knobs[0], b = (float)knobs[1], c = (float)knobs[2], dd = (float)knobs[3], e = (float)knobs[4], f = (float)knobs[5];
        double g = (float)knobs[6], i = (float)knobs[8];
        float h = (float)knobs[7];
        overallscale = 1.0;
        overallscale /= 44100.0;
        overallscale *= sampleRate;
        spacing = (int)Math.Floor(overallscale);
        if (spacing < 1) spacing = 1;
        if (spacing > 16) spacing = 16;
        slewsing = (int)Math.Floor(overallscale * 2.0);
        if (slewsing < 2) slewsing = 2;
        if (slewsing > 32) slewsing = 32;
        inputGain = EngineMath.Pow(a * 2.0, 2.0);
        dublyAmount = b * 2.0;
        outlyAmount = (1.0 - b) * -2.0;
        if (outlyAmount < -1.0) outlyAmount = -1.0;
        iirEncFreq = (1.0 - c) / overallscale;
        iirDecFreq = c / overallscale;
        flutDepth = EngineMath.Pow(dd, 6) * overallscale * 50;
        if (flutDepth > 498.0) flutDepth = 498.0;
        flutFrequency = 0.02 * EngineMath.Pow(e, 3) / overallscale;
        bias = (f * 2.0) - 1.0;
        underBias = EngineMath.Pow(Math.Abs(bias), 4) * 0.25 / overallscale;
        double overBias = EngineMath.Pow(1.0 - bias, 3) / overallscale;
        if (bias > 0.0) underBias = 0.0;
        if (bias < 0.0) overBias = 1.0 / overallscale;
        // threshold9 down to threshold1, each the one before times the golden ratio
        for (int t = 8; t >= 0; t--)
        {
            gslew[(t * 3) + 2] = overBias;
            overBias *= Phi;
        }

        headBumpDrive = g * 0.1 / overallscale;
        headBumpMix = g * 0.5;
        hdbA[HdbFreq] = ((((double)(h * h)) * 175.0) + 25.0) / sampleRate;
        hdbB[HdbFreq] = hdbA[HdbFreq] * 0.9375;
        hdbB[HdbReso] = hdbA[HdbReso] = 0.618033988749894848204586;
        hdbB[HdbA1] = hdbA[HdbA1] = 0.0;
        Bandpass(hdbA);
        Bandpass(hdbB);
        outputGain = i * 2.0;
    }

    private static void Bandpass(double[] q)
    {
        double k = EngineMath.Tan(Math.PI * q[HdbFreq]);
        double norm = 1.0 / (1.0 + (k / q[HdbReso]) + (k * k));
        q[HdbA0] = k / q[HdbReso] * norm;
        q[HdbA2] = -q[HdbA0];
        q[HdbB1] = 2.0 * ((k * k) - 1.0) * norm;
        q[HdbB2] = (1.0 - (k / q[HdbReso]) + (k * k)) * norm;
    }

    /// <summary>
    /// Takes the knobs of <paramref name="fresh"/> (made from the new values at the same rate) and keeps every state: the plugin works its coefficients
    /// out again at the start of each buffer in the same way, so a turn of a knob in Pulse sounds as a turn of the plugin's knob.
    /// </summary>
    /// <param name="fresh">A core made from the new knobs.</param>
    /// <returns>False when the rate differs (the lengths would change).</returns>
    internal bool Retune(ToTape9Core fresh)
    {
        ArgumentNullException.ThrowIfNull(fresh);
        if (fresh.overallscale != overallscale) return false;
        if (fresh.flutFrequency != flutFrequency || fresh.flutDepth > 0.0 != flutDepth > 0.0) marked = -1;   // its place is no longer that of the build
        (inputGain, dublyAmount, outlyAmount, iirEncFreq, iirDecFreq) = (fresh.inputGain, fresh.dublyAmount, fresh.outlyAmount, fresh.iirEncFreq, fresh.iirDecFreq);
        (flutDepth, flutFrequency, bias, underBias) = (fresh.flutDepth, fresh.flutFrequency, fresh.bias, fresh.underBias);
        (headBumpDrive, headBumpMix, outputGain) = (fresh.headBumpDrive, fresh.headBumpMix, fresh.outputGain);
        for (int t = 0; t < 9; t++) gslew[(t * 3) + 2] = fresh.gslew[(t * 3) + 2];
        Array.Copy(fresh.hdbA, hdbA, hdbA.Length);
        Array.Copy(fresh.hdbB, hdbB, hdbB.Length);
        return true;
    }

    /// <summary>Empties every state as a new core has it, without allocating (a seek of the Pulse twin); the knobs stay.</summary>
    internal void Reset()
    {
        for (int t = 0; t < 9; t++)
        {
            gslew[t * 3] = 0;
            gslew[(t * 3) + 1] = 0;
        }

        Array.Clear(iirEnc);
        Array.Clear(iirDec);
        Array.Clear(avgEnc);
        Array.Clear(avgDec);
        Array.Clear(hysteresis);
        Array.Clear(headBump);
        Array.Clear(lastDark);
        Array.Clear(lastSample);
        for (int c = 0; c < 2; c++)
        {
            Array.Clear(d[c]);
            Array.Clear(hdbStateA[c]);
            Array.Clear(hdbStateB[c]);
            Array.Clear(intermediate[c]);
            Array.Clear(slew[c]);
            for (int k = 0; k < Sizes.Length; k++)
            {
                Array.Clear(avg[c][k]);
                Array.Clear(post[c][k]);
            }
        }

        compEnc[0] = compEnc[1] = compDec[0] = compDec[1] = 1.0;
        sweep[0] = sweep[1] = Math.PI;
        nextmax[0] = nextmax[1] = 0.5;
        fpd[0] = SeedLeft;
        fpd[1] = SeedRight;
        Array.Clear(wasPosClip);
        Array.Clear(wasNegClip);
        gcount = 0;
        avgPos = 0;
        marked = 0;
        fade = 0;
    }

    /// <summary>
    /// Puts the flutter and the noise where they are after <paramref name="frame"/> frames of these knobs (they depend on nothing else), and keeps the sound.
    /// </summary>
    /// <param name="frame">The frame of the take that comes next.</param>
    /// <param name="rang">True at a new lap: what sounds goes over to the new place of the flutter in 10 ms, without a click.</param>
    internal void PlaceAt(long frame, bool rang)
    {
        if (rang && flutDepth > 0.0)
        {
            for (int c = 0; c < 2; c++) leaving[c] = flutDepth + (flutDepth * EngineMath.Sin(sweep[c]));
            fade = Glide;
        }

        marked = frame;
        place.To(frame, flutDepth > 0.0 ? flutFrequency : 0.0, flutDepth > 0.0);
        for (int c = 0; c < 2; c++) (sweep[c], nextmax[c], fpd[c]) = (place.Sweep[c], place.Next[c], place.Noise[c]);

        // the averages are sums in the order of their rings: the rings turn with the place, so the sums round as in the build
        int at = (int)(frame % 32), turn = (at - avgPos) & 31;
        avgPos = at;
        if (turn == 0) return;
        for (int c = 0; c < 2; c++)
        {
            for (int k = 0; k < Sizes.Length; k++)
            {
                Turn(avg[c][k].AsSpan(0, Sizes[k]), turn);
                Turn(post[c][k].AsSpan(0, Sizes[k]), turn);
            }
        }
    }

    /// <summary>
    /// Tells the core where it is while it plays on, so it can keep the place now and then: a new lap then starts from a kept place, not from the start of
    /// the song.
    /// </summary>
    /// <param name="frame">The frame of the take that comes next.</param>
    internal void Playing(long frame)
    {
        if (marked >= 0 && frame >= marked) place.Keep(frame, flutDepth > 0.0 ? flutFrequency : 0.0, flutDepth > 0.0, sweep, nextmax, fpd);
    }

    private static void Turn(Span<double> ring, int by)
    {
        Span<double> old = stackalloc double[32];
        ring.CopyTo(old);
        for (int i = 0; i < ring.Length; i++) ring[(i + by) % ring.Length] = old[i];
    }

    // The sweep of the flutter and the two generators, from the start of the take to a frame: from one turn of a sweep to the next at once. It keeps a place
    // about every six seconds (up to 25 minutes), also while the tape plays, so a new lap costs next to nothing.
    private sealed class FlutterPlace
    {
        private const int Spacing = 18, Slots = 256;   // 2^18 frames
        private readonly (long Frame, double SweepL, double SweepR, double NextL, double NextR, long NoiseL, long NoiseR)[] kept =
            new (long, double, double, double, double, long, long)[Slots];

        private double frequency = double.NaN;
        private long at;
        private bool flutters;

        public double[] Sweep { get; } = new double[2];

        public double[] Next { get; } = new double[2];

        public long[] Noise { get; } = new long[2];

        // the place of a frame, unless its stretch has one
        public void Keep(long frame, double speed, bool on, double[] sweep, double[] next, long[] noise)
        {
            long slot = frame >> Spacing;
            if (slot is <= 0 or >= Slots) return;
            Of(speed, on);
            if (kept[slot].Frame == 0) kept[slot] = (frame, sweep[0], sweep[1], next[0], next[1], noise[0], noise[1]);
        }

        // other knobs of the flutter: every place is another one
        private void Of(double speed, bool on)
        {
            if (speed == frequency && on == flutters) return;
            (frequency, flutters, at) = (speed, on, long.MaxValue);
            Array.Clear(kept);
        }

        public void To(long frame, double speed, bool on)
        {
            Of(speed, on);
            int slot = (int)Math.Min(Slots - 1, frame >> Spacing);
            while (slot > 0 && (kept[slot].Frame == 0 || kept[slot].Frame > frame)) slot--;
            if (frame < at || kept[slot].Frame > at)
            {
                (at, Sweep[0], Sweep[1], Next[0], Next[1], Noise[0], Noise[1]) = slot > 0 ? kept[slot] : (0, Math.PI, Math.PI, 0.5, 0.5, SeedLeft, SeedRight);
            }

            while (at < frame)
            {
                Keep(at, speed, on, Sweep, Next, Noise);
                long run = frame - at;
                if (flutters)
                {
                    for (int c = 0; c < 2; c++) ExactRun.Add(Sweep[c], Next[c] * frequency, run, TwoPi, out run);
                    for (int c = 0; c < 2; c++) Sweep[c] = ExactRun.Add(Sweep[c], Next[c] * frequency, run, TwoPi, out _);
                }

                for (int c = 0; c < 2; c++) Noise[c] = ExactRun.XorShift((uint)Noise[c], run);
                at += run;
                if (at == frame) return;
                for (int c = 0; c < 2; c++) Sway(c, Sweep, Next, Noise, frequency);
                for (int c = 0; c < 2; c++) Noise[c] = XorShift((uint)Noise[c]);
                at++;
            }
        }
    }

    // one frame of the sweep of a channel; at the end of a turn the noise picks how fast the next one goes
    private static void Sway(int c, double[] sweep, double[] nextmax, long[] fpd, double frequency)
    {
        int other = 1 - c;
        sweep[c] += nextmax[c] * frequency;
        if (sweep[c] <= TwoPi) return;
        sweep[c] -= TwoPi;
        double flutA = 0.24 + (fpd[c] / Uint32Max * 0.74);
        fpd[c] = XorShift((uint)fpd[c]);
        double flutB = 0.24 + (fpd[c] / Uint32Max * 0.74);
        double target = EngineMath.Sin(sweep[other] + nextmax[other]);
        nextmax[c] = Math.Abs(flutA - target) < Math.Abs(flutB - target) ? flutA : flutB;
    }

    /// <summary>The samples of latency the clipper adds (one 44.1 kHz sample: <c>spacing</c>).</summary>
    internal int Spacing => spacing;

    /// <summary>One frame in (full scale is 1.0), one frame out.</summary>
    public (double Left, double Right) Next(double inLeft, double inRight)
    {
        double[] x = frame;
        x[0] = inLeft;
        x[1] = inRight;
        if (inputGain != 1.0)
        {
            x[0] *= inputGain;
            x[1] *= inputGain;
        }

        for (int c = 0; c < 2; c++) x[c] = Dubly(x[c], ref iirEnc[c], ref avgEnc[c], ref compEnc[c], iirEncFreq, 2.848, 1.152, dublyAmount);
        if (flutDepth > 0.0) Flutter(x);
        if (Math.Abs(bias) > 0.001) Bias(x);
        for (int c = 0; c < 2; c++)
        {
            double applyHysteresis = (1.0 - Math.Abs(x[c])) * (1.0 - Math.Abs(x[c])) * 0.012;
            hysteresis[c] = Math.Max(Math.Min(hysteresis[c] + (x[c] * Math.Abs(x[c])), 0.011449), -0.011449) * 0.999;
            x[c] += hysteresis[c] * applyHysteresis;
        }

        // TapeHack2: the averages before the saturation set how much of the averaged sound is taken, after it too
        if (avgPos > 31) avgPos = 0;
        double[] avgSlew = slewNow;
        for (int c = 0; c < 2; c++)
        {
            double dark = Average(avg[c], x[c]);
            avgSlew[c] = Math.Min(Math.Abs(lastDark[c] - x[c]) * 0.12 * overallscale, 1.0);
            avgSlew[c] = 1.0 - (1.0 - (avgSlew[c] * 1.0) - avgSlew[c]);
            x[c] = (x[c] * (1.0 - avgSlew[c])) + (dark * avgSlew[c]);
            lastDark[c] = dark;
        }

        for (int c = 0; c < 2; c++) x[c] = TapeHack(x[c]);
        if (avgPos > 31) avgPos = 0;
        double darkPostL = Average(post[0], x[0]), darkPostR = Average(post[1], x[1]);
        avgPos++;
        x[0] = (x[0] * (1.0 - avgSlew[0])) + (darkPostL * avgSlew[0]);
        x[1] = (x[1] * (1.0 - avgSlew[1])) + (darkPostR * avgSlew[1]);

        double[] headBumpSample = bumpNow;
        headBumpSample[0] = 0;
        headBumpSample[1] = 0;
        if (headBumpMix > 0.0)
        {
            for (int c = 0; c < 2; c++)
            {
                headBump[c] += x[c] * headBumpDrive;
                headBump[c] -= headBump[c] * headBump[c] * headBump[c] * (0.0618 / Math.Sqrt(overallscale));
            }

            for (int c = 0; c < 2; c++)
            {
                double biq = (headBump[c] * hdbA[HdbA0]) + hdbStateA[c][0];
                hdbStateA[c][0] = (headBump[c] * hdbA[HdbA1]) - (biq * hdbA[HdbB1]) + hdbStateA[c][1];
                hdbStateA[c][1] = (headBump[c] * hdbA[HdbA2]) - (biq * hdbA[HdbB2]);
                headBumpSample[c] = (biq * hdbB[HdbA0]) + hdbStateB[c][0];
                hdbStateB[c][0] = (biq * hdbB[HdbA1]) - (headBumpSample[c] * hdbB[HdbB1]) + hdbStateB[c][1];
                hdbStateB[c][1] = (biq * hdbB[HdbA2]) - (headBumpSample[c] * hdbB[HdbB2]);
            }
        }

        for (int c = 0; c < 2; c++) x[c] += headBumpSample[c] * headBumpMix;
        for (int c = 0; c < 2; c++) x[c] = Dubly(x[c], ref iirDec[c], ref avgDec[c], ref compDec[c], iirDecFreq, 2.628, 1.372, outlyAmount);
        if (outputGain != 1.0)
        {
            x[0] *= outputGain;
            x[1] *= outputGain;
        }

        for (int c = 0; c < 2; c++) x[c] = ClipOnly3(c, x[c]);

        // the plugin moves both generators on at the end of every frame (in its dither, which the double path leaves off)
        fpd[0] = XorShift((uint)fpd[0]);
        fpd[1] = XorShift((uint)fpd[1]);
        return (x[0], x[1]);
    }

    // Dubly encode (2.848, 1.152, the tilt) and decode (2.628, 1.372, the outly amount)
    private static double Dubly(double x, ref double iir, ref double avgPart, ref double comp, double freq, double high, double avgScale, double amount)
    {
        iir = (iir * (1.0 - freq)) + (x * freq);
        double highPart = (x - iir) * high;
        highPart += avgPart;
        avgPart = (x - iir) * avgScale;
        if (highPart > 1.0) highPart = 1.0;
        if (highPart < -1.0) highPart = -1.0;
        double dubly = Math.Abs(highPart);
        if (dubly > 0.0)
        {
            double adjust = EngineMath.Log(1.0 + (255.0 * dubly)) / 2.40823996531;
            if (adjust > 0.0) dubly /= adjust;
            comp = (comp * (1.0 - freq)) + (dubly * freq);
            x += highPart * comp * amount;
        }

        return x;
    }

    private void Flutter(double[] x)
    {
        if (gcount < 0 || gcount > 999) gcount = 999;
        for (int c = 0; c < 2; c++)
        {
            double[] line = d[c];
            line[gcount] = x[c];
            int count = gcount;
            double offset = flutDepth + (flutDepth * EngineMath.Sin(sweep[c]));
            Sway(c, sweep, nextmax, fpd, flutFrequency);
            x[c] = Delayed(line, count, offset);
            if (fade > 0) x[c] += (Delayed(line, count, leaving[c]) - x[c]) * fade / Glide;
        }

        if (fade > 0) fade--;
        gcount--;
    }

    private static double Delayed(double[] line, int count, double offset)
    {
        count += (int)Math.Floor(offset);
        double fraction = offset - Math.Floor(offset);
        double x = line[count - (count > 999 ? 1000 : 0)] * (1 - fraction);
        x += line[count + 1 - (count + 1 > 999 ? 1000 : 0)] * fraction;
        return x;
    }

    private void Bias(double[] x)
    {
        for (int k = 0; k < Gslew; k += 3)
        {
            if (underBias > 0.0)
            {
                for (int c = 0; c < 2; c++)
                {
                    double stuck = Math.Abs(x[c] - (gslew[k + c] / 0.975)) / underBias;
                    if (stuck < 1.0) x[c] = (x[c] * stuck) + (gslew[k + c] / 0.975 * (1.0 - stuck));
                }
            }

            for (int c = 0; c < 2; c++)
            {
                if (x[c] - gslew[k + c] > gslew[k + 2]) x[c] = gslew[k + c] + gslew[k + 2];
                if (-(x[c] - gslew[k + c]) > gslew[k + 2]) x[c] = gslew[k + c] - gslew[k + 2];
                gslew[k + c] = x[c] * 0.975;
            }
        }
    }

    // the cascade of 32, 16, 8, 4 and 2 sample averages that the rate allows (slewsing), each fed by the one before
    private double Average(double[][] rings, double x)
    {
        double dark = x;
        for (int s = 0; s < 5; s++)
        {
            int size = Sizes[s];
            if (slewsing <= size - 1) continue;
            rings[s][avgPos % size] = dark;
            dark = 0.0;
            for (int k = 0; k < size; k++) dark += rings[s][k];
            dark /= size;
        }

        return dark;
    }

    // TapeHack: a degenerate Taylor series of sin() on the clamped sample
    private static double TapeHack(double x)
    {
        x = Math.Max(Math.Min(x, 2.305929007734908), -2.305929007734908);
        double addtwo = x * x;
        double empower = x * addtwo;
        x -= empower / 6.0;
        empower *= addtwo;
        x += empower / 69.0;
        empower *= addtwo;
        x -= empower / 2530.08;
        empower *= addtwo;
        x += empower / 224985.6;
        empower *= addtwo;
        x -= empower / 9979200.0;
        return x;
    }

    private double ClipOnly3(int c, double x)
    {
        double noise = 1.0 - (fpd[c] / Uint32Max * 0.076);
        if (wasPosClip[c])
        {
            lastSample[c] = x < lastSample[c] ? (0.9085097 * noise) + (x * (1.0 - noise)) : 0.94;
        }

        wasPosClip[c] = false;
        if (x > 0.9085097)
        {
            wasPosClip[c] = true;
            x = (0.9085097 * noise) + (lastSample[c] * (1.0 - noise));
        }

        if (wasNegClip[c])
        {
            lastSample[c] = x > lastSample[c] ? (-0.9085097 * noise) + (x * (1.0 - noise)) : -0.94;
        }

        wasNegClip[c] = false;
        if (x < -0.9085097)
        {
            wasNegClip[c] = true;
            x = (-0.9085097 * noise) + (lastSample[c] * (1.0 - noise));
        }

        double[] sl = slew[c], inter = intermediate[c];
        sl[spacing * 2] = Math.Abs(lastSample[c] - x);
        for (int k = spacing * 2; k > 0; k--) sl[k - 1] = sl[k];
        inter[spacing] = x;
        x = lastSample[c];
        for (int k = spacing; k > 0; k--) inter[k - 1] = inter[k];
        lastSample[c] = inter[0];
        if (wasPosClip[c] || wasNegClip[c])
        {
            for (int k = spacing; k > 0; k--) lastSample[c] += inter[k];
            lastSample[c] /= spacing;
        }

        double finalSlew = 0.0;
        for (int k = spacing * 2; k >= 0; k--)
        {
            if (finalSlew < sl[k]) finalSlew = sl[k];
        }

        double postclip = 0.94 / (1.0 + (finalSlew * 1.3986013));
        if (x > postclip) x = postclip;
        if (x < -postclip) x = -postclip;
        return x;
    }

    internal static uint XorShift(uint v)
    {
        v ^= v << 13;
        v ^= v >> 17;
        v ^= v << 5;
        return v;
    }
}

/// <summary>
/// Airwindows TapeDust (MIT, Chris Johnson; <c>plugins/LinuxVST/src/TapeDust/TapeDustProc.cpp</c>, the double path): every sample is scaled by a random
/// gain between 1 / (1 + 0.4 r) and 1 / (1 + 1.4 r), r = 5 x dust², and a little noise is added that is quieter where the sound is loud; at dust 0 it passes
/// the sound unchanged. As in the plugin, its shift of the older samples never runs (its loop counts from 9 while below 0), so only the current sample is used.
/// The plugin's rand() is a xorshift from a fixed number here (rand() differs between C libraries), so the grain is the same on every machine but not
/// the plugin's own sequence; no dry/wet (the plugin's default is fully wet).
/// </summary>
internal sealed class TapeDustCore
{
    internal const uint Seed = 0x2545F491;
    private double rRange, xfuzz, rOffset;
    private bool fpFlip = true;
    private long random = Seed;   // a uint value, kept as long so the Pulse twin can save it

    /// <summary>The plugin's Dust knob, 0 to 1 (kept as float).</summary>
    public TapeDustCore(double dust)
    {
        double a = (float)dust;
        rRange = a * a * 5.0;
        xfuzz = rRange * 0.002;
        rOffset = (rRange * 0.4) + 1.0;
    }

    /// <summary>Takes the dust of <paramref name="fresh"/> and keeps the place of the grain.</summary>
    /// <param name="fresh">A core made from the new dust.</param>
    /// <returns>Always true.</returns>
    internal bool Retune(TapeDustCore fresh)
    {
        ArgumentNullException.ThrowIfNull(fresh);
        (rRange, xfuzz, rOffset) = (fresh.rRange, fresh.xfuzz, fresh.rOffset);
        return true;
    }

    /// <summary>Starts the grain again from its seed (a seek of the Pulse twin).</summary>
    internal void Reset()
    {
        random = Seed;
        fpFlip = true;
    }

    /// <summary>Puts the grain where it is after <paramref name="frame"/> frames (two numbers per frame).</summary>
    /// <param name="frame">The frame of the take that comes next.</param>
    internal void PlaceAt(long frame)
    {
        random = ExactRun.XorShift(Seed, 2 * frame);
        fpFlip = frame % 2 == 0;
    }

    // rand() / RAND_MAX: a number from 0 to 1
    private double Rand()
    {
        random = ToTape9Core.XorShift((uint)random);
        return random / 4294967295.0;
    }

    /// <summary>One frame in (full scale is 1.0), one frame out.</summary>
    public (double Left, double Right) Next(double inLeft, double inRight)
    {
        double left = Rand(), right = Rand();
        double depthL = (left * rRange) + rOffset, depthR = (right * rRange) + rOffset;
        // bL[1] stays 0 in the plugin: 1 - |bL[0] - bL[1]| is 1 - |input|
        left *= (1.0 - Math.Abs(inLeft - 0.0)) * xfuzz;
        right *= (1.0 - Math.Abs(inRight - 0.0)) * xfuzz;
        if (fpFlip)
        {
            left = -left;
            right = -right;
        }

        fpFlip = !fpFlip;
        return (Spread(left, inLeft, depthL), Spread(right, inRight, depthR));
    }

    // the plugin's loop over nine taps: only the first has a sample, so it adds input x (the part of the gain up to 1) / depth
    private static double Spread(double noise, double input, double depth)
    {
        double gain = depth, f0 = gain > 1.0 ? 1.0 : gain;
        double y = noise + (input * (f0 / depth));
        gain = gain > 1.0 ? gain - 1.0 : 0.0;
        for (int count = 1; count < 9; count++)
        {
            double f = gain > 1.0 ? 1.0 : gain;
            gain = gain > 1.0 ? gain - 1.0 : 0.0;
            y += 0.0 * (f / depth);
        }

        return y;
    }
}

/// <summary>The tape block: Airwindows ToTape9 with an optional TapeDust in front (MIT). Stereo out, also from a mono source.</summary>
internal sealed class TapeRenderer : ExtraEffect
{
    /// <summary>The knobs in the plugin's order, with their template defaults in percent.</summary>
    internal static readonly (string Name, double Default)[] Knobs =
    [
        ("input", 50), ("tilt", 50), ("shape", 50), ("flutter", 50), ("flutter-speed", 50), ("bias", 50), ("head-bump", 50), ("head-frequency", 50),
        ("output", 50),
    ];

    public override string BlockType => "tape";

    public override string Version => "1";

    private static double Unit(RenderRequest r, string name, double fallback) => Math.Clamp(NumberOf(Text(r, name), fallback), 0, 100) / 100;

    protected override IReadOnlyList<RenderOutput> Process(RenderRequest r, CancellationToken cancellationToken)
    {
        (short[] left, short[] right, int rate, _) = Input(r);
        ToTape9Core tape = new(rate, [.. Knobs.Select(k => Unit(r, k.Name, k.Default))]);
        double dust = Unit(r, "dust", 0);
        TapeDustCore? grain = dust > 0 ? new TapeDustCore(dust) : null;
        int n = left.Length;
        short[] l = new short[n];
        short[] rr = new short[n];
        for (int i = 0; i < n; i++)
        {
            if ((i & 0xFFFF) == 0) cancellationToken.ThrowIfCancellationRequested();
            double inL = left[i] / 32768.0, inR = right[i] / 32768.0;
            if (grain is not null) (inL, inR) = grain.Next(inL, inR);
            (double outL, double outR) = tape.Next(inL, inR);
            l[i] = FixedAudio.Clip((long)Math.Round(outL * 32768.0));
            rr[i] = FixedAudio.Clip((long)Math.Round(outR * 32768.0));
        }

        return Out(Encode(l, rr, rate, true));
    }

    /// <inheritdoc />
    protected override bool HasFloatPath => true;

    /// <inheritdoc />
    protected override IReadOnlyList<RenderOutput> ProcessFloat(RenderRequest r, CancellationToken cancellationToken)
    {
        (float[] left, float[] right, int rate, _) = FloatInput(r);
        ToTape9Core tape = new(rate, [.. Knobs.Select(k => Unit(r, k.Name, k.Default))]);
        double dust = Unit(r, "dust", 0);
        TapeDustCore? grain = dust > 0 ? new TapeDustCore(dust) : null;
        int n = left.Length;
        float[] l = new float[n], rr = new float[n];
        for (int i = 0; i < n; i++)
        {
            if ((i & 0xFFFF) == 0) cancellationToken.ThrowIfCancellationRequested();
            double inL = left[i], inR = right[i];
            if (grain is not null) (inL, inR) = grain.Next(inL, inR);
            (double outL, double outR) = tape.Next(inL, inR);
            l[i] = (float)outL;
            rr[i] = (float)outR;
        }

        return Out(EncodeFloat(l, rr, rate, true));
    }
}
