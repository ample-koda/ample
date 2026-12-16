namespace Ample.Audio.Engine;

/// <summary>The parametric equaliser: up to six bands (peak, low shelf, high shelf, notch, low cut, high cut), each a biquad of the RBJ cookbook in double precision.</summary>
internal sealed partial class PeqRenderer : ExtraEffect
{
    internal const int Bands = 6;

    public override string BlockType => "peq";

    public override string Version => "2";   // 2: coefficients from EngineMath (the same bits on every machine)

    /// <summary>Gets the normalised biquad coefficients (b0, b1, b2, a1, a2) of one band.</summary>
    /// <param name="type">peak, lowshelf, highshelf, notch, lowcut (12 dB per octave high-pass) or highcut (12 dB per octave low-pass).</param>
    /// <param name="hz">The frequency.</param>
    /// <param name="gainDb">The gain in dB (ignored by a notch).</param>
    /// <param name="q">The quality factor.</param>
    /// <param name="rate">The sample rate.</param>
    internal static (double B0, double B1, double B2, double A1, double A2) Coefficients(string type, double hz, double gainDb, double q, int rate)
    {
        double w0 = 2 * Math.PI * Math.Clamp(hz, 20, rate * 0.45) / rate, cw = EngineMath.Cos(w0), sw = EngineMath.Sin(w0);
        double alpha = sw / (2 * Math.Max(0.1, q)), a = EngineMath.Pow(10, gainDb / 40);
        double b0, b1, b2, a0, a1, a2;
        switch (type)
        {
            case "notch":
                b0 = 1; b1 = -2 * cw; b2 = 1; a0 = 1 + alpha; a1 = -2 * cw; a2 = 1 - alpha;
                break;
            case "lowcut":
                b0 = (1 + cw) / 2; b1 = -(1 + cw); b2 = b0; a0 = 1 + alpha; a1 = -2 * cw; a2 = 1 - alpha;
                break;
            case "highcut":
                b0 = (1 - cw) / 2; b1 = 1 - cw; b2 = b0; a0 = 1 + alpha; a1 = -2 * cw; a2 = 1 - alpha;
                break;
            case "lowshelf":
                {
                    double beta = 2 * Math.Sqrt(a) * alpha;
                    b0 = a * ((a + 1) - ((a - 1) * cw) + beta); b1 = 2 * a * ((a - 1) - ((a + 1) * cw)); b2 = a * ((a + 1) - ((a - 1) * cw) - beta);
                    a0 = (a + 1) + ((a - 1) * cw) + beta; a1 = -2 * ((a - 1) + ((a + 1) * cw)); a2 = (a + 1) + ((a - 1) * cw) - beta;
                    break;
                }

            case "highshelf":
                {
                    double beta = 2 * Math.Sqrt(a) * alpha;
                    b0 = a * ((a + 1) + ((a - 1) * cw) + beta); b1 = -2 * a * ((a - 1) + ((a + 1) * cw)); b2 = a * ((a + 1) + ((a - 1) * cw) - beta);
                    a0 = (a + 1) - ((a - 1) * cw) + beta; a1 = 2 * ((a - 1) - ((a + 1) * cw)); a2 = (a + 1) - ((a - 1) * cw) - beta;
                    break;
                }

            default:
                b0 = 1 + (alpha * a); b1 = -2 * cw; b2 = 1 - (alpha * a); a0 = 1 + (alpha / a); a1 = -2 * cw; a2 = 1 - (alpha / a);
                break;
        }

        return (b0 / a0, b1 / a0, b2 / a0, a1 / a0, a2 / a0);
    }

    /// <summary>Runs the bands over one channel.</summary>
    /// <param name="x">The samples.</param>
    /// <param name="bands">The coefficients of the active bands, in order.</param>
    internal static short[] Run(short[] x, IReadOnlyList<(double B0, double B1, double B2, double A1, double A2)> bands)
    {
        double[] y = new double[x.Length];
        for (int i = 0; i < x.Length; i++) y[i] = x[i];
        return Dsp.ToShort(RunD(y, bands));
    }

    /// <summary>The bands over one channel in double at the 16-bit scale, in place: nothing rounded or clipped (ample 3).</summary>
    /// <param name="y">The samples (changed in place).</param>
    /// <param name="bands">The coefficients of the active bands, in order.</param>
    /// <returns>The same array.</returns>
    internal static double[] RunD(double[] y, IReadOnlyList<(double B0, double B1, double B2, double A1, double A2)> bands)
    {
        foreach ((double b0, double b1, double b2, double a1, double a2) in bands)
        {
            double x1 = 0, x2 = 0, y1 = 0, y2 = 0;
            for (int i = 0; i < y.Length; i++)
            {
                double input = y[i], o = (b0 * input) + (b1 * x1) + (b2 * x2) - (a1 * y1) - (a2 * y2);
                x2 = x1; x1 = input; y2 = y1; y1 = o;
                y[i] = o;
            }
        }

        return y;
    }

    /// <summary>How many samples share one set of coefficients when a frequency or a gain follows a curve (curves step 5).</summary>
    internal const int CurveBlock = 32;

    /// <summary>One band whose frequency or gain follows a curve: its type and q, and per parameter the curve (null: the fixed value).</summary>
    internal sealed record CurvedBand(string Type, double Q, double[]? Hz, double FixedHz, double[]? Gain, double FixedGain, double[]? QCurve = null);

    /// <summary>
    /// The bands with curves (curves step 5): the coefficients of every band are worked out again every <see cref="CurveBlock"/> samples from the curves at the
    /// start of that block, and the state of each biquad is kept, so a sweep has no steps and no clicks. JavaScript twin: the curve path of web/lib/clientside-peq.mjs.
    /// </summary>
    internal static short[] RunCurved(short[] x, IReadOnlyList<CurvedBand> bands, int rate)
    {
        double[] y = new double[x.Length];
        for (int i = 0; i < x.Length; i++) y[i] = x[i];
        return Dsp.ToShort(RunCurvedD(y, bands, rate));
    }

    /// <summary>The curved bands in double at the 16-bit scale, in place: nothing rounded or clipped (ample 3).</summary>
    /// <param name="y">The samples (changed in place).</param>
    /// <param name="bands">The bands.</param>
    /// <param name="rate">The sample rate.</param>
    /// <returns>The same array.</returns>
    internal static double[] RunCurvedD(double[] y, IReadOnlyList<CurvedBand> bands, int rate)
    {
        foreach (CurvedBand band in bands)
        {
            double x1 = 0, x2 = 0, y1 = 0, y2 = 0, b0 = 0, b1 = 0, b2 = 0, a1 = 0, a2 = 0;
            for (int i = 0; i < y.Length; i++)
            {
                if (i % CurveBlock == 0)
                {
                    double hz = band.Hz is null ? band.FixedHz : band.Hz[Math.Min(i, band.Hz.Length - 1)];
                    double gain = band.Gain is null ? band.FixedGain : band.Gain[Math.Min(i, band.Gain.Length - 1)];
                    double q = band.QCurve is null ? band.Q : band.QCurve[Math.Min(i, band.QCurve.Length - 1)];
                    (b0, b1, b2, a1, a2) = Coefficients(band.Type, Math.Clamp(hz, 20, 20000), Math.Clamp(gain, -24, 24), Math.Clamp(q, 0.1, 18), rate);
                }

                double input = y[i], o = (b0 * input) + (b1 * x1) + (b2 * x2) - (a1 * y1) - (a2 * y2);
                x2 = x1; x1 = input; y2 = y1; y1 = o;
                y[i] = o;
            }
        }

        return y;
    }

    protected override bool HasFloatPath => true;

    /// <inheritdoc />
    protected override IReadOnlyList<RenderOutput> ProcessFloat(RenderRequest r, CancellationToken cancellationToken)
    {
        (float[] left, float[] right, int rate, bool stereo) = FloatInput(r);
        if (r.Block.Sections.Count > 0)
        {
            return ProcessTwoD(r, [.. left.Select(v => v * 32768.0)], [.. right.Select(v => v * 32768.0)], rate, stereo, true, cancellationToken);
        }

        List<CurvedBand> curved = [];
        bool anyCurve = false;
        for (int n = 1; n <= Bands; n++)
        {
            if (Text(r, $"band{n}_enabled") == "off") continue;
            double[]? hz = CurveReader.PerSample(Text(r, $"band{n}_hz"), r.SamplesPerBar, rate, r.FirstBar, left.Length, 20, 20000);
            double[]? gainCurve = CurveReader.PerSample(Text(r, $"band{n}_gain"), r.SamplesPerBar, rate, r.FirstBar, left.Length, -24, 24);
            double[]? qCurve = CurveReader.PerSample(Text(r, $"band{n}_q"), r.SamplesPerBar, rate, r.FirstBar, left.Length, 0.1, 18);
            anyCurve |= hz is not null || gainCurve is not null || qCurve is not null;
            string bandType = Text(r, $"band{n}_type");
            double fixedGain = Math.Clamp(Num(r, $"band{n}_gain", 0), -24, 24);
            if (bandType is not ("notch" or "lowcut" or "highcut") && gainCurve is null && fixedGain == 0) continue;
            curved.Add(new CurvedBand(bandType, Math.Clamp(Num(r, $"band{n}_q", 1), 0.1, 18), hz, Math.Clamp(Num(r, $"band{n}_hz", 1000), 20, 20000), gainCurve, fixedGain, qCurve));
        }

        static double[] Scaled(float[] x) => [.. x.Select(v => v * 32768.0)];
        static float[] Back(double[] x) => [.. x.Select(v => (float)(v / 32768.0))];
        if (anyCurve)
        {
            double[] cl = RunCurvedD(Scaled(left), curved, rate);
            double[] cr = stereo ? RunCurvedD(Scaled(right), curved, rate) : cl;
            return Out(EncodeFloat(Back(cl), Back(cr), rate, stereo));
        }

        List<(double, double, double, double, double)> active = [];
        for (int n = 1; n <= Bands; n++)
        {
            if (Text(r, $"band{n}_enabled") == "off") continue;
            string type = Text(r, $"band{n}_type");
            double gain = Math.Clamp(Num(r, $"band{n}_gain", 0), -24, 24);
            if (type is not ("notch" or "lowcut" or "highcut") && gain == 0) continue;
            active.Add(Coefficients(type, Math.Clamp(Num(r, $"band{n}_hz", 1000), 20, 20000), gain, Math.Clamp(Num(r, $"band{n}_q", 1), 0.1, 18), rate));
        }

        if (active.Count == 0) return Out(EncodeFloat(left, right, rate, stereo));
        double[] l = RunD(Scaled(left), active);
        double[] rr = stereo ? RunD(Scaled(right), active) : l;
        return Out(EncodeFloat(Back(l), Back(rr), rate, stereo));
    }

    protected override IReadOnlyList<RenderOutput> Process(RenderRequest r, CancellationToken cancellationToken)
    {
        (short[] left, short[] right, int rate, bool stereo) = Input(r);
        if (r.Block.Sections.Count > 0) return ProcessTwo(r, left, right, rate, stereo, cancellationToken);
        List<CurvedBand> curved = [];
        bool anyCurve = false;
        for (int n = 1; n <= Bands; n++)
        {
            if (Text(r, $"band{n}_enabled") == "off") continue;
            double[]? hz = CurveReader.PerSample(Text(r, $"band{n}_hz"), r.SamplesPerBar, rate, r.FirstBar, left.Length, 20, 20000);
            double[]? gainCurve = CurveReader.PerSample(Text(r, $"band{n}_gain"), r.SamplesPerBar, rate, r.FirstBar, left.Length, -24, 24);
            double[]? qCurve = CurveReader.PerSample(Text(r, $"band{n}_q"), r.SamplesPerBar, rate, r.FirstBar, left.Length, 0.1, 18);
            anyCurve |= hz is not null || gainCurve is not null || qCurve is not null;
            string bandType = Text(r, $"band{n}_type");
            double fixedGain = Math.Clamp(Num(r, $"band{n}_gain", 0), -24, 24);
            if (bandType is not ("notch" or "lowcut" or "highcut") && gainCurve is null && fixedGain == 0) continue;
            curved.Add(new CurvedBand(bandType, Math.Clamp(Num(r, $"band{n}_q", 1), 0.1, 18), hz, Math.Clamp(Num(r, $"band{n}_hz", 1000), 20, 20000), gainCurve, fixedGain, qCurve));
        }

        if (anyCurve)
        {
            short[] cl = RunCurved(left, curved, rate);
            return Out(Encode(cl, stereo ? RunCurved(right, curved, rate) : cl, rate, stereo));
        }

        List<(double, double, double, double, double)> active = [];
        for (int n = 1; n <= Bands; n++)
        {
            if (Text(r, $"band{n}_enabled") == "off") continue;
            string type = Text(r, $"band{n}_type");
            double gain = Math.Clamp(Num(r, $"band{n}_gain", 0), -24, 24);
            if (type is not ("notch" or "lowcut" or "highcut") && gain == 0) continue;
            active.Add(Coefficients(type, Math.Clamp(Num(r, $"band{n}_hz", 1000), 20, 20000), gain, Math.Clamp(Num(r, $"band{n}_q", 1), 0.1, 18), rate));
        }

        if (active.Count == 0) return Out(Encode(left, right, rate, stereo));
        short[] l = Run(left, active);
        return Out(Encode(l, stereo ? Run(right, active) : l, rate, stereo));
    }
}
