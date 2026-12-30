using Ample.Audio.Voice;
using Ample.Core.Abstractions;

namespace Ample.Audio.Engine;

/// <summary>
/// The peq 2.0 (sections): slopes of 6 to 48 dB per octave for the cuts, band-pass and tilt, bands 7 and 8, a stereo part per band (mid, side, left, right),
/// a dynamic gain per band and an output gain. A band is a cascade of biquads of the RBJ cookbook in double precision, with the coefficients worked out
/// again every <see cref="PeqRenderer.CurveBlock"/> samples when a value follows a curve or the band is dynamic. JavaScript twin: web/lib/clientside-peq-two.mjs.
/// </summary>
internal sealed partial class PeqRenderer
{
    /// <summary>The bands of a block with sections, as the flat parameters and the sections give them.</summary>
    internal sealed record BandTwo(
        string Type, int Slope, string Stereo, string Dynamic, double Threshold, double Ratio, double AttackMs, double ReleaseMs,
        double[]? HzCurve, double Hz, double[]? GainCurve, double Gain, double[]? QCurve, double Q)
    {
        /// <summary>Gets the frequency at a frame of the take where it moves and plays live (<see cref="HzCurve"/> is then only a sign that it moves).</summary>
        public Func<long, double>? HzLive { get; init; }

        /// <summary>Gets the gain at a frame, live.</summary>
        public Func<long, double>? GainLive { get; init; }

        /// <summary>Gets the quality factor at a frame, live.</summary>
        public Func<long, double>? QLive { get; init; }
    }

    private static readonly double[] DefaultHz = [80, 250, 800, 2500, 6000, 12000, 4000, 16000];

    /// <summary>The biquads (b0, b1, b2, a1, a2) of one band at one frequency, gain and Q; a first-order stage has b2 and a2 of 0.</summary>
    /// <param name="type">peak, lowshelf, highshelf, notch, lowcut, highcut, bandpass or tilt.</param>
    /// <param name="slope">6, 12, 18, 24, 36 or 48 dB per octave (cuts and band-pass).</param>
    /// <param name="hz">The frequency.</param>
    /// <param name="gainDb">The gain.</param>
    /// <param name="q">The quality factor.</param>
    /// <param name="rate">The sample rate.</param>
    internal static List<(double B0, double B1, double B2, double A1, double A2)> Stages(string type, int slope, double hz, double gainDb, double q, int rate)
    {
        List<(double, double, double, double, double)> stages = [];
        double w0 = 2 * Math.PI * Math.Clamp(hz, 20, rate * 0.45) / rate, cw = EngineMath.Cos(w0), sw = EngineMath.Sin(w0);
        switch (type)
        {
            case "tilt":
                stages.Add(Coefficients("lowshelf", hz, -gainDb / 2, q, rate));
                stages.Add(Coefficients("highshelf", hz, gainDb / 2, q, rate));
                break;
            case "bandpass":
                {
                    double alpha = sw / (2 * Math.Max(0.1, q));
                    (double, double, double, double, double) one = (alpha / (1 + alpha), 0, -alpha / (1 + alpha), -2 * cw / (1 + alpha), (1 - alpha) / (1 + alpha));
                    for (int k = 0; k < Math.Max(1, slope / 12); k++) stages.Add(one);
                    break;
                }

            case "lowcut" or "highcut" when slope != 12:
                {
                    bool high = type == "lowcut";   // a low cut is a high pass
                    int order = slope / 6;
                    if (order % 2 == 1)
                    {
                        double k = sw / (1 + cw);
                        stages.Add(high ? (1 / (1 + k), -1 / (1 + k), 0, (k - 1) / (1 + k), 0) : (k / (1 + k), k / (1 + k), 0, (k - 1) / (1 + k), 0));
                    }

                    for (int s = 1; s <= order / 2; s++)
                    {
                        double stageQ = 1 / (2 * EngineMath.Sin(Math.PI * ((2 * s) - 1) / (2 * order)));
                        if (s == order / 2) stageQ *= Math.Max(0.1, q) / 0.70710678118654752;
                        stages.Add(Coefficients(type, hz, 0, stageQ, rate));
                    }

                    break;
                }

            default:
                stages.Add(Coefficients(type, hz, gainDb, q, rate));
                break;
        }

        return stages;
    }

    private static double At(double[]? curve, int i, double fixedValue) => curve is null ? fixedValue : curve[Math.Min(i, curve.Length - 1)];

    // the part of the detector: the band-pass (or low pass for a low shelf, high pass for a high shelf) where the band works
    internal static (double B0, double B1, double B2, double A1, double A2) DetectorStage(string type, double hz, double q, int rate)
    {
        switch (type)
        {
            case "lowshelf":
                return Coefficients("highcut", hz, 0, 0.7071, rate);
            case "highshelf" or "lowcut":
                return Coefficients("lowcut", hz, 0, 0.7071, rate);
            case "highcut":
                return Coefficients("highcut", hz, 0, 0.7071, rate);
            default:
                return Stages("bandpass", 12, hz, 0, Math.Max(0.5, q), rate)[0];
        }
    }

    /// <summary>Runs one band over the given channels (one array each, changed in place).</summary>
    /// <param name="chs">The channels the band works on.</param>
    /// <param name="b">The band.</param>
    /// <param name="rate">The sample rate.</param>
    internal static void RunBand(double[][] chs, BandTwo b, int rate)
    {
        int n = chs[0].Length;
        BandRunner runner = new(b, chs.Length, rate);
        double[] frame = new double[chs.Length];
        for (int i = 0; i < n; i++)
        {
            for (int c = 0; c < chs.Length; c++) frame[c] = chs[c][i];
            runner.Next(i, frame);
            for (int c = 0; c < chs.Length; c++) chs[c][i] = frame[c];
        }
    }

    /// <summary>One band over one or two channels, one frame at a time (the build and the live twin run the same steps).</summary>
    internal sealed class BandRunner
    {
        private readonly BandTwo b;
        private readonly int rate, count;
        private readonly bool dynamic, varying;
        private readonly double[][][] state;
        private readonly double[][] det;
        private readonly double attack, release;
        private readonly (double B0, double B1, double B2, double A1, double A2)[] stages;
        private (double B0, double B1, double B2, double A1, double A2) dc;
        private double env;
        private bool primed;

        public BandRunner(BandTwo b, int channels, int rate)
        {
            this.b = b;
            this.rate = rate;
            dynamic = b.Dynamic != "off";
            varying = dynamic || b.HzCurve is not null || b.GainCurve is not null || b.QCurve is not null;
            stages = [.. Stages(b.Type, b.Slope, b.Hz, b.Gain, b.Q, rate)];
            count = stages.Length;
            state = new double[channels][][];
            det = new double[channels][];
            for (int c = 0; c < channels; c++)
            {
                state[c] = new double[count][];
                for (int s = 0; s < count; s++) state[c][s] = new double[4];
                det[c] = new double[4];
            }

            if (dynamic)
            {
                attack = EngineMath.Exp(-1 / (Math.Max(0.1, b.AttackMs) * 0.001 * rate));
                release = EngineMath.Exp(-1 / (Math.Max(1, b.ReleaseMs) * 0.001 * rate));
                dc = DetectorStage(b.Type, Math.Clamp(b.Hz, 20, 20000), b.Q, rate);
            }
        }

        /// <summary>Filters frame <paramref name="i"/> of the take in place (one value per channel).</summary>
        public void Next(long i, double[] frame)
        {
            if (i == 0 || !primed || (varying && i % CurveBlock == 0))
            {
                int at = (int)Math.Min(i, int.MaxValue);
                long block = i - (i % CurveBlock);   // a live twin that starts inside a block reads the value the build has for it
                double hz = Math.Clamp(b.HzLive?.Invoke(block) ?? At(b.HzCurve, at, b.Hz), 20, 20000);
                double gain = Math.Clamp(b.GainLive?.Invoke(block) ?? At(b.GainCurve, at, b.Gain), -24, 24), q = Math.Clamp(b.QLive?.Invoke(block) ?? At(b.QCurve, at, b.Q), 0.1, 18);
                if (dynamic)
                {
                    double level = 8.685889638065037 * EngineMath.Log(Math.Max(env, 1e-9) / 32768);
                    double over = b.Dynamic == "above" ? level - b.Threshold : b.Threshold - level;
                    double move = over > 0 ? over * (1 - (1 / Math.Max(1, b.Ratio))) : 0;
                    gain = Math.Abs(gain) < 1e-9 ? 0 : gain * Math.Min(1, move / Math.Abs(gain));
                    if (b.HzCurve is not null || b.QCurve is not null) dc = DetectorStage(b.Type, hz, q, rate);
                }

                List<(double B0, double B1, double B2, double A1, double A2)> made = Stages(b.Type, b.Slope, hz, gain, q, rate);
                for (int s = 0; s < count; s++) stages[s] = made[s];
                primed = true;
            }

            double peak = 0;
            for (int c = 0; c < frame.Length; c++)
            {
                double x = frame[c];
                if (dynamic)
                {
                    double[] ds = det[c];
                    double o = (dc.B0 * x) + (dc.B1 * ds[0]) + (dc.B2 * ds[1]) - (dc.A1 * ds[2]) - (dc.A2 * ds[3]);
                    ds[1] = ds[0]; ds[0] = x; ds[3] = ds[2]; ds[2] = o;
                    peak = Math.Max(peak, Math.Abs(o));
                }

                for (int s = 0; s < count; s++)
                {
                    double[] st = state[c][s];
                    (double b0, double b1, double b2, double a1, double a2) = stages[s];
                    double y = Vanishing.Settled((b0 * x) + (b1 * st[0]) + (b2 * st[1]) - (a1 * st[2]) - (a2 * st[3]));
                    st[1] = st[0]; st[0] = x; st[3] = st[2]; st[2] = y;
                    x = y;
                }

                frame[c] = x;
            }

            if (dynamic) env = peak > env ? (attack * env) + ((1 - attack) * peak) : (release * env) + ((1 - release) * peak);
        }
    }

    /// <summary>The bands and the output gain as a live twin (Fuse): the steps of <see cref="RunTwoD"/> one frame at a time.</summary>
    internal sealed class Live
    {
        private readonly (BandRunner Runner, string Stereo)[] bands;
        private readonly bool stereo;
        private readonly double gain;
        private readonly double[] one = new double[1], two = new double[2];

        /// <summary>Initializes a new instance of the <see cref="Live"/> class.</summary>
        /// <param name="bands">The bands in order.</param>
        /// <param name="stereo">Whether the build sees two channels (false for a mono input).</param>
        /// <param name="outputDb">The gain after the bands.</param>
        /// <param name="rate">The sample rate.</param>
        public Live(IReadOnlyList<BandTwo> bands, bool stereo, double outputDb, int rate)
        {
            this.stereo = stereo;
            gain = outputDb != 0 ? EngineMath.Exp10(outputDb / 20) : 1;
            this.bands = [.. bands
                .Where(b => stereo || b.Stereo != "side")
                .Select(b => (new BandRunner(b, stereo && b.Stereo is not ("left" or "right" or "mid" or "side") ? 2 : 1, rate), b.Stereo))];
        }

        /// <summary>Filters frame <paramref name="i"/> of the take (the right channel is ignored when mono).</summary>
        public void Next(long i, ref double l, ref double r)
        {
            foreach ((BandRunner runner, string mode) in bands)
            {
                if (!stereo)
                {
                    Run(runner, i, ref l);
                    continue;
                }

                switch (mode)
                {
                    case "left":
                        Run(runner, i, ref l);
                        break;
                    case "right":
                        Run(runner, i, ref r);
                        break;
                    case "mid" or "side":
                        {
                            double m = (l + r) * 0.5, s = (l - r) * 0.5;
                            if (mode == "mid") Run(runner, i, ref m);
                            else Run(runner, i, ref s);
                            l = m + s;
                            r = m - s;
                            break;
                        }

                    default:
                        two[0] = l;
                        two[1] = r;
                        runner.Next(i, two);
                        l = two[0];
                        r = two[1];
                        break;
                }
            }

            if (gain != 1)
            {
                l *= gain;
                r *= gain;
            }
        }

        private void Run(BandRunner runner, long i, ref double x)
        {
            one[0] = x;
            runner.Next(i, one);
            x = one[0];
        }
    }

    /// <summary>Runs the bands and the output gain over the channels.</summary>
    /// <param name="left">The left channel (the only one when mono).</param>
    /// <param name="right">The right channel (the same array as left when mono).</param>
    /// <param name="stereo">Whether there are two channels.</param>
    /// <param name="bands">The bands in order.</param>
    /// <param name="outputDb">The gain after the bands.</param>
    /// <param name="rate">The sample rate.</param>
    internal static (short[] Left, short[] Right) RunTwo(short[] left, short[] right, bool stereo, IReadOnlyList<BandTwo> bands, double outputDb, int rate)
    {
        double[] l = new double[left.Length], r = new double[left.Length];
        for (int i = 0; i < l.Length; i++)
        {
            l[i] = left[i];
            r[i] = stereo ? right[i] : left[i];
        }

        RunTwoD(l, r, stereo, bands, outputDb, rate);
        short[] ol = Dsp.ToShort(l);
        return (ol, stereo ? Dsp.ToShort(r) : ol);
    }

    /// <summary>Runs the bands and the output gain over channels of doubles (changed in place; the right channel is ignored when mono).</summary>
    /// <param name="l">The left channel.</param>
    /// <param name="r">The right channel.</param>
    /// <param name="stereo">Whether there are two channels.</param>
    /// <param name="bands">The bands in order.</param>
    /// <param name="outputDb">The gain after the bands.</param>
    /// <param name="rate">The sample rate.</param>
    internal static void RunTwoD(double[] l, double[] r, bool stereo, IReadOnlyList<BandTwo> bands, double outputDb, int rate)
    {

        foreach (BandTwo band in bands)
        {
            if (!stereo)
            {
                if (band.Stereo != "side") RunBand([l], band, rate);
                continue;
            }

            switch (band.Stereo)
            {
                case "left":
                    RunBand([l], band, rate);
                    break;
                case "right":
                    RunBand([r], band, rate);
                    break;
                case "mid" or "side":
                    {
                        double[] m = new double[l.Length], s = new double[l.Length];
                        for (int i = 0; i < l.Length; i++)
                        {
                            m[i] = (l[i] + r[i]) * 0.5;
                            s[i] = (l[i] - r[i]) * 0.5;
                        }

                        RunBand([band.Stereo == "mid" ? m : s], band, rate);
                        for (int i = 0; i < l.Length; i++)
                        {
                            l[i] = m[i] + s[i];
                            r[i] = m[i] - s[i];
                        }

                        break;
                    }

                default:
                    RunBand([l, r], band, rate);
                    break;
            }
        }

        if (outputDb != 0)
        {
            double g = EngineMath.Exp10(outputDb / 20);
            for (int i = 0; i < l.Length; i++)
            {
                l[i] *= g;
                r[i] *= g;
            }
        }
    }

    /// <summary>The bands of an eq 2.0 that sound (the build and the live twin read them here).</summary>
    internal static BandTwo[] EqBands(EqPatch patch, Func<string, string> text, Func<string, double, double, double[]?> curve, int length)
    {
        // the band section holds the value, else the flat option of the block (writing both is the error AMP2267)
        string Pick(string written, string flat) => written.Length > 0 ? written : text(flat);
        double Fixed(string value, double fallback, double min, double max) => Math.Clamp(NumberOf(value, fallback), min, max);
        string lowHzText = Pick(patch.Low.Hz, "low_hz"), highHzText = Pick(patch.High.Hz, "high_hz");
        double[]? lowHzCurve = curve(lowHzText, 40, 2000), highHzCurve = curve(highHzText, 1000, 12000);
        double lowHz = Fixed(lowHzText, 250, 40, 2000), highHz = Fixed(highHzText, 3000, 1000, 12000);
        if (lowHz > highHz) (lowHz, highHz) = (highHz, lowHz);
        double[]? midHzCurve = curve(patch.Mid.Hz, 20, 20000);
        double midHz = patch.Mid.Hz.Length > 0 && midHzCurve is null ? Math.Clamp(NumberOf(patch.Mid.Hz, 1000), 20, 20000) : Math.Sqrt(lowHz * highHz);
        if (patch.Mid.Hz.Length == 0 && (lowHzCurve is not null || highHzCurve is not null))
        {
            midHzCurve = new double[length];
            for (int i = 0; i < length; i++)
            {
                double lo = lowHzCurve is null ? lowHz : lowHzCurve[Math.Min(i, lowHzCurve.Length - 1)], hi = highHzCurve is null ? highHz : highHzCurve[Math.Min(i, highHzCurve.Length - 1)];
                midHzCurve[i] = Math.Sqrt(Math.Max(1, lo) * Math.Max(1, hi));
            }
        }

        string lowGain = Pick(patch.Low.Gain, "low"), midGain = Pick(patch.Mid.Gain, "mid"), highGain = Pick(patch.High.Gain, "high");
        double[]? lowCurve = curve(lowGain, -12, 12), midCurve = curve(midGain, -12, 12), highCurve = curve(highGain, -12, 12);
        double[]? lowQCurve = curve(patch.Low.Q, 0.1, 18), midQCurve = curve(patch.Mid.Q, 0.1, 18), highQCurve = curve(patch.High.Q, 0.1, 18);
        BandTwo[] bands =
        [
            new("lowshelf", 12, "stereo", "off", 0, 1, 0, 0, lowHzCurve, lowHz, lowCurve, Fixed(lowGain, 0, -12, 12), lowQCurve, patch.LowQ),
            new("peak", 12, "stereo", "off", 0, 1, 0, 0, midHzCurve, midHz, midCurve, Fixed(midGain, 0, -12, 12), midQCurve, patch.MidQ),
            new("highshelf", 12, "stereo", "off", 0, 1, 0, 0, highHzCurve, highHz, highCurve, Fixed(highGain, 0, -12, 12), highQCurve, patch.HighQ),
        ];
        return bands.Where(b => b.GainCurve is not null || b.Gain != 0).ToArray();
    }

    /// <summary>The bands of a peq 2.0 as the flat options and the sections give them (the build and the live twin read them here).</summary>
    /// <param name="name">The block's name (for the error).</param>
    /// <param name="patch">The sections.</param>
    /// <param name="flat">The flat option of a name.</param>
    /// <param name="curve">The values of a text that follows a curve between a minimum and a maximum, or null.</param>
    internal static List<BandTwo> BandsOf(string name, PeqPatch patch, Func<string, string> flat, Func<string, double, double, double[]?> curve)
    {
        List<BandTwo> bands = [];
        for (int n = 1; n <= SynthPatchReader.MaxPeqBands; n++)
        {
            PeqBandPatch? sec = patch.Bands.FirstOrDefault(b => b.Number == n);
            bool isFlat = n <= Bands;
            if ((isFlat && flat($"band{n}_enabled") == "off") || sec?.Off == true) continue;
            string type = sec is not null && sec.Type is not ("auto" or "default") ? sec.Type : isFlat ? flat($"band{n}_type") : "peak";
            string hzText = sec is { Hz.Length: > 0 } ? sec.Hz : isFlat ? flat($"band{n}_hz") : string.Empty;
            string gainText = sec is { Gain.Length: > 0 } ? sec.Gain : isFlat ? flat($"band{n}_gain") : string.Empty;
            string qText = sec is { Q.Length: > 0 } ? sec.Q : isFlat ? flat($"band{n}_q") : string.Empty;
            double[]? hzCurve = curve(hzText, 20, 20000);
            double[]? gainCurve = curve(gainText, -24, 24);
            double[]? qCurve = curve(qText, 0.1, 18);
            double gain = Math.Clamp(NumberOf(gainText, 0), -24, 24);
            PeqBandPatch p = sec ?? new PeqBandPatch(n);
            if (patch.Linear && !patch.FollowCurves && (hzCurve is not null || gainCurve is not null || qCurve is not null || p.Dynamic != "off"))
            {
                throw new AmpleException("AMP5351", $"{name}: linear phase takes fixed bands: band {n} follows a curve or is dynamic (phase {{ follow-curves on }} lets it follow)");
            }

            if (!patch.Linear && type is "peak" or "lowshelf" or "highshelf" or "tilt" && gainCurve is null && gain == 0) continue;
            bands.Add(new BandTwo(
                type, p.Slope, p.Stereo, p.Dynamic, p.ThresholdDb, p.Ratio, p.AttackMs, p.ReleaseMs, hzCurve, Math.Clamp(NumberOf(hzText, DefaultHz[n - 1]), 20, 20000), gainCurve, gain,
                qCurve, Math.Clamp(NumberOf(qText, 1), 0.1, 18)));
        }

        return bands;
    }

    /// <summary>The linear-phase mode: one filter per part (left and right with the stereo bands, mid and side), the output moved back by the delay of the filter.</summary>
    /// <param name="left">The left channel (the only one when mono).</param>
    /// <param name="right">The right channel.</param>
    /// <param name="stereo">Whether there are two channels.</param>
    /// <param name="bands">The bands in order (fixed values only).</param>
    /// <param name="outputDb">The gain after the bands.</param>
    /// <param name="quality">low, medium or high.</param>
    /// <param name="rate">The sample rate.</param>
    /// <param name="follow">Whether bands that move are followed (<see cref="PeqLinearMoving"/>).</param>
    /// <param name="cancellationToken">Checked once per grid point while the moving filters are made.</param>
    internal static (short[] Left, short[] Right) RunLinear(short[] left, short[] right, bool stereo, IReadOnlyList<BandTwo> bands, double outputDb, string quality, int rate, bool follow = false, CancellationToken cancellationToken = default)
    {
        double[] l = new double[left.Length], r = new double[left.Length];
        for (int i = 0; i < l.Length; i++)
        {
            l[i] = left[i];
            r[i] = stereo ? right[i] : left[i];
        }

        (double[] dl, double[] dr) = RunLinearD(l, r, stereo, bands, outputDb, quality, rate, follow, cancellationToken);
        short[] ol = Dsp.ToShort(dl);
        return (ol, stereo ? Dsp.ToShort(dr) : ol);
    }

    /// <summary><see cref="RunLinear"/> over doubles at the 16-bit scale, nothing rounded or clipped (ample 3).</summary>
    /// <param name="l">The left channel.</param>
    /// <param name="r">The right channel (the same values as l when mono).</param>
    /// <param name="stereo">Whether there are two channels.</param>
    /// <param name="bands">The bands in order.</param>
    /// <param name="outputDb">The gain after the bands.</param>
    /// <param name="quality">low, medium or high.</param>
    /// <param name="rate">The sample rate.</param>
    /// <param name="follow">Whether bands that move are followed.</param>
    /// <param name="cancellationToken">Cancels.</param>
    /// <returns>The channels.</returns>
    internal static (double[] Left, double[] Right) RunLinearD(
        double[] l, double[] r, bool stereo, IReadOnlyList<BandTwo> bands, double outputDb, string quality, int rate, bool follow = false,
        CancellationToken cancellationToken = default)
    {

        List<BandTwo> forL = [.. bands.Where(b => b.Stereo is "stereo" or "left")], forR = [.. bands.Where(b => b.Stereo is "stereo" or "right")];
        List<BandTwo> forM = [.. bands.Where(b => b.Stereo == "mid")], forS = [.. bands.Where(b => b.Stereo == "side")];
        if (!stereo)
        {
            forL = [.. bands.Where(b => b.Stereo != "side")];
            forM = [];
            forS = [];
        }

        double[] l0 = l, r0 = r;   // what the bands listen to when they are dynamic
        if (follow)
        {
            double[][] both = [l0, r0];
            l = PeqLinearMoving.Filter(l0, forL, b => !stereo ? [l0] : b.Stereo == "stereo" ? both : [l0], quality, rate, cancellationToken);
            if (stereo) r = PeqLinearMoving.Filter(r0, forR, b => b.Stereo == "stereo" ? both : [r0], quality, rate, cancellationToken);
        }
        else
        {
            double[] kl = PeqLinear.Kernel(forL, quality, rate);
            l = PeqLinear.Filter(l, kl, cancellationToken);
            if (stereo) r = forR.SequenceEqual(forL) ? PeqLinear.Filter(r, kl, cancellationToken) : PeqLinear.Filter(r, PeqLinear.Kernel(forR, quality, rate), cancellationToken);
        }

        if (stereo && (forM.Count > 0 || forS.Count > 0))
        {
            double[] m = new double[l.Length], s = new double[l.Length];
            for (int i = 0; i < l.Length; i++)
            {
                m[i] = (l[i] + r[i]) * 0.5;
                s[i] = (l[i] - r[i]) * 0.5;
            }

            double[] m0 = m, s0 = s;
            m = follow ? PeqLinearMoving.Filter(m0, forM, _ => [m0], quality, rate, cancellationToken) : PeqLinear.Filter(m, PeqLinear.Kernel(forM, quality, rate), cancellationToken);
            s = follow ? PeqLinearMoving.Filter(s0, forS, _ => [s0], quality, rate, cancellationToken) : PeqLinear.Filter(s, PeqLinear.Kernel(forS, quality, rate), cancellationToken);
            for (int i = 0; i < l.Length; i++)
            {
                l[i] = m[i] + s[i];
                r[i] = m[i] - s[i];
            }
        }

        if (outputDb != 0)
        {
            double g = EngineMath.Exp10(outputDb / 20);
            for (int i = 0; i < l.Length; i++)
            {
                l[i] *= g;
                r[i] *= g;
            }
        }

        return (l, r);
    }

    // how many filters the linear mode makes at one grid point: one per part that has bands (left, right, mid, side)
    internal static int LinearParts(IReadOnlyList<BandTwo> bands, bool stereo) => !stereo ? 1 : new[]
    {
        bands.Any(b => b.Stereo is "stereo" or "left"), bands.Any(b => b.Stereo is "stereo" or "right"), bands.Any(b => b.Stereo == "mid"), bands.Any(b => b.Stereo == "side"),
    }.Count(x => x);

    // peq 2.0: the flat parameters of bands 1 to 6 and the sections of bands 1 to 8
    private static IReadOnlyList<RenderOutput> ProcessTwo(RenderRequest r, short[] left, short[] right, int rate, bool stereo, CancellationToken cancellationToken) =>
        ProcessTwoD(r, [.. left.Select(v => (double)v)], [.. (stereo ? right : left).Select(v => (double)v)], rate, stereo, false, cancellationToken);

    // the 2.0 form over doubles at the 16-bit scale: the 16-bit take rounds at the end (as before), the float take (ample 3) does not
    private static IReadOnlyList<RenderOutput> ProcessTwoD(RenderRequest r, double[] left, double[] right, int rate, bool stereo, bool floatOut, CancellationToken cancellationToken)
    {
        IReadOnlyList<RenderOutput> Done(double[] dl, double[] dr)
        {
            if (!floatOut)
            {
                short[] sl = Dsp.ToShort(dl);
                return Out(Encode(sl, stereo ? Dsp.ToShort(dr) : sl, rate, stereo));
            }

            return Out(EncodeScaled(dl, dr, rate, stereo));
        }

        PeqPatch patch = SynthPatchReader.ReadPeq(r.Block.Name, r.Block.Sections, r.Template.Sections);
        List<BandTwo> bands = BandsOf(
            r.Block.Name, patch, name => Text(r, name), (text, min, max) => CurveReader.PerSample(text, r.SamplesPerBar, rate, r.FirstBar, left.Length, min, max));

        if (patch.Linear)
        {
            bool moving = bands.Any(b => b.HzCurve is not null || b.GainCurve is not null || b.QCurve is not null || b.Dynamic != "off");
            if (patch.FollowCurves && moving)
            {
                int parts = LinearParts(bands, stereo);
                int movingBands = bands.Count(b => b.HzCurve is not null || b.GainCurve is not null || b.QCurve is not null || b.Dynamic != "off");
                double cost = PeqLinearMoving.Cost(parts, left.Length, patch.Quality, movingBands);
                if (cost > PeqLinearMoving.MaxCost)
                {
                    int made = parts * PeqLinearMoving.Designs(left.Length, patch.Quality);
                    throw new AmpleException(
                        "AMP5351",
                        $"{r.Block.Name}: linear phase that follows curves would design {made} filters of {PeqLinear.Taps(patch.Quality)} points ({cost:0} filter points); "
                        + $"the limit is {PeqLinearMoving.MaxCost:0}. Use a shorter block or a lower quality.");
                }
            }

            (double[] ll, double[] lr) = RunLinearD(left, right, stereo, bands, patch.OutputGainDb, patch.Quality, rate, patch.FollowCurves, cancellationToken);
            return Done(ll, lr);
        }

        if (bands.Count == 0 && patch.OutputGainDb == 0) return Done(left, right);
        RunTwoD(left, right, stereo, bands, patch.OutputGainDb, rate);
        return Done(left, right);
    }
}
