using System.Globalization;

namespace Ample.Audio.Engine;

/// <summary>Scales the sound to a target peak or a target integrated loudness (never past -0.1 dBFS), so a quiet recording needs no hand-found gain.</summary>
internal sealed class NormalizeRenderer : ExtraEffect
{
    public override string BlockType => "normalize";

    public override string Version => "2";

    public override string Determinism => "exact";

    /// <summary>The largest absolute sample of the input (both channels of a stereo one).</summary>
    /// <param name="left">The left (or only) channel.</param>
    /// <param name="right">The right channel.</param>
    /// <param name="stereo">Whether the right channel counts.</param>
    /// <returns>The peak.</returns>
    internal static double PeakOf(short[] left, short[] right, bool stereo)
    {
        double peak = 0;
        foreach (short v in left)
        {
            peak = Math.Max(peak, Math.Abs((double)v));
        }

        if (stereo)
        {
            foreach (short v in right)
            {
                peak = Math.Max(peak, Math.Abs((double)v));
            }
        }

        return peak;
    }

    /// <summary>The most gain that may be added. Only what made the clamp of the gain throw is changed (security finding 255): a value that is not finite gives the
    /// fallback 48, a value below -60 gives -60. Everything above stays as written: older songs play with max_gain 80, and a cap would change their sound.</summary>
    /// <param name="written">The value as read.</param>
    internal static double MaxGainOf(double written) => double.IsFinite(written) ? Math.Max(written, -60) : 48;

    /// <summary>The one gain of a normalize (linear), from the peak and the integrated loudness of its whole input; shared with the Fuse twin (W30).</summary>
    /// <param name="peak">The peak of the input (<see cref="PeakOf"/>).</param>
    /// <param name="lufs">The integrated loudness of the input, asked only in the loudness mode.</param>
    /// <param name="mode">The mode text.</param>
    /// <param name="peakTarget">The target peak in dBFS.</param>
    /// <param name="loudnessTarget">The target loudness in LUFS.</param>
    /// <param name="maxGain">The largest gain in dB.</param>
    /// <param name="math">The maths of the block.</param>
    /// <returns>The gain.</returns>
    internal static double GainOf(double peak, Func<double?> lufs, string mode, double peakTarget, double loudnessTarget, double maxGain, SampleMath math) =>
        Dsp.DbToLinear(GainDb(peak, lufs, mode, peakTarget, loudnessTarget, maxGain, peakStops: true, math).Db, math);

    /// <summary>The gain in dB and what stopped it short of the loudness target: "peak" (the -0.1 dBFS rule), "max_gain", "iteration_limit" (limit on: the corrections were not enough), or null.</summary>
    /// <param name="peak">The peak of the input.</param>
    /// <param name="lufs">The integrated loudness of the input, asked only in the loudness mode.</param>
    /// <param name="mode">peak or loudness.</param>
    /// <param name="peakTarget">The target peak in dBFS.</param>
    /// <param name="loudnessTarget">The target loudness in LUFS.</param>
    /// <param name="maxGain">The most that may be added, in dB.</param>
    /// <param name="peakStops">False when a limiter follows, so the peak does not stop the gain.</param>
    /// <param name="math">The maths of the block.</param>
    /// <returns>The gain in dB and the stop.</returns>
    internal static (double Db, string? Stop) GainDb(
        double peak, Func<double?> lufs, string mode, double peakTarget, double loudnessTarget, double maxGain, bool peakStops, SampleMath math)
    {
        maxGain = MaxGainOf(maxGain);
        double gainDb = 0;
        string? stop = null;
        if (peak > 0)
        {
            double peakDb = 20 * math.Log10(peak / 32768);
            if (mode == "loudness")
            {
                double? measured = lufs();
                gainDb = measured is null ? 0 : loudnessTarget - measured.Value;
                if (peakStops && gainDb > -0.1 - peakDb)
                {
                    gainDb = -0.1 - peakDb;
                    stop = "peak";
                }
            }
            else
            {
                gainDb = peakTarget - peakDb;
            }
        }

        if (gainDb > maxGain)
        {
            stop = "max_gain";
        }

        return (Math.Clamp(gainDb, -60, maxGain), stop);
    }

    /// <summary>The text of the <c>report</c> output when the loudness target was missed, or null.</summary>
    /// <param name="target">The target in LUFS.</param>
    /// <param name="reached">The loudness of the result.</param>
    /// <param name="stop">What stopped the gain.</param>
    /// <returns>The text.</returns>
    internal static string? Missed(double target, double reached, string? stop)
    {
        if (stop is null || target - reached < 0.1) return null;
        string why = stop switch { "peak" => "the peak stops it (limit on reaches it)", "iteration_limit" => "iteration_limit stops it (the limiter takes what the gain adds)", _ => "max_gain stops it" };
        return string.Create(CultureInfo.InvariantCulture, $"{target:0.0} LUFS asked, {reached:0.0} reached; {why}");
    }

    protected override IReadOnlyList<RenderOutput> Process(RenderRequest r, CancellationToken cancellationToken)
    {
        (short[] left, short[] right, int rate, bool stereo) = Input(r);
        SampleMath math = SampleMath.Of(r);
        double peak = PeakOf(left, right, stereo);
        string mode = Text(r, "mode");
        double target = Num(r, "loudness", -18), maxGain = MaxGainOf(Num(r, "max_gain", 48));
        double? measured = null;
        double? Measure() => measured ??= Loudness.IntegratedLufs(stereo ? [left, right] : [left], rate, math);
        bool limit = mode == "loudness" && Text(r, "limit") == "on";
        (double gainDb, string? stop) = GainDb(peak, Measure, mode, Num(r, "peak", -1), target, maxGain, peakStops: !limit, math);
        short[] l, rr;
        double? reached = measured is { } input ? input + gainDb : null;
        if (limit && peak > 0 && measured is not null)
        {
            (l, rr, gainDb, reached) = Limited(left, right, stereo, rate, target, gainDb, maxGain, math);
            stop = gainDb >= maxGain - 1e-9 ? "max_gain" : reached is { } now && target - now >= 0.1 ? "iteration_limit" : null;
        }
        else
        {
            double g = Dsp.DbToLinear(gainDb, math);
            l = new short[left.Length];
            rr = stereo ? new short[right.Length] : l;
            for (int i = 0; i < left.Length; i++)
            {
                l[i] = FixedAudio.Clip((long)Math.Round(left[i] * g));
            }

            if (stereo)
            {
                for (int i = 0; i < right.Length; i++)
                {
                    rr[i] = FixedAudio.Clip((long)Math.Round(right[i] * g));
                }
            }
        }

        byte[] audio = Encode(l, rr, rate, stereo);
        string? report = mode == "loudness" && reached is { } got && peak > 0 ? Missed(target, got, stop) : null;
        return report is null ? Out(audio) : [.. Out(audio), new RenderOutput("report", System.Text.Encoding.UTF8.GetBytes(report))];
    }

    /// <inheritdoc />
    protected override bool HasFloatPath => true;

    /// <inheritdoc />
    protected override IReadOnlyList<RenderOutput> ProcessFloat(RenderRequest r, CancellationToken cancellationToken)
    {
        (float[] left, float[] right, int rate, bool stereo) = FloatInput(r);
        SampleMath math = SampleMath.Of(r);
        double peak = 0;
        foreach (float v in left) peak = Math.Max(peak, Math.Abs((double)v) * 32768.0);
        if (stereo) foreach (float v in right) peak = Math.Max(peak, Math.Abs((double)v) * 32768.0);
        string mode = Text(r, "mode");
        double target = Num(r, "loudness", -18), maxGain = MaxGainOf(Num(r, "max_gain", 48));
        double? measured = null;
        double? Measure() => measured ??= LufsOf(stereo ? [left, right] : [left], rate, math);
        bool limit = mode == "loudness" && Text(r, "limit") == "on";
        (double gainDb, string? stop) = GainDb(peak, Measure, mode, Num(r, "peak", -1), target, maxGain, peakStops: !limit, math);
        float[] l, rr;
        double? reached = measured is { } input ? input + gainDb : null;
        if (limit && peak > 0 && measured is not null)
        {
            (l, rr, gainDb, reached) = LimitedFloat(left, right, stereo, rate, target, gainDb, maxGain, math);
            stop = gainDb >= maxGain - 1e-9 ? "max_gain" : reached is { } now && target - now >= 0.1 ? "iteration_limit" : null;
        }
        else
        {
            double g = Dsp.DbToLinear(gainDb, math);
            l = [.. left.Select(v => (float)(v * g))];
            rr = stereo ? [.. right.Select(v => (float)(v * g))] : l;
        }

        byte[] audio = EncodeFloat(l, rr, rate, stereo);
        string? report = mode == "loudness" && reached is { } got && peak > 0 ? Missed(target, got, stop) : null;
        return report is null ? Out(audio) : [.. Out(audio), new RenderOutput("report", System.Text.Encoding.UTF8.GetBytes(report))];
    }

    /// <summary>The gain in dB that the build ends on with <c>limit on</c>: raised until the limited sound has the loudness that was asked, in its own rounds.</summary>
    internal static double LimitedGainDb(short[][] input, int rate, double target, double firstGainDb, double maxGain, SampleMath math) =>
        Limited(input[0], input[^1], input.Length > 1, rate, target, firstGainDb, maxGain, math).GainDb;

    /// <summary>The same on a float take.</summary>
    internal static double LimitedGainDb(float[][] input, int rate, double target, double firstGainDb, double maxGain, SampleMath math) =>
        LimitedFloat(input[0], input[^1], input.Length > 1, rate, target, firstGainDb, maxGain, math).GainDb;

    private static double? LufsOf(IReadOnlyList<float[]> channels, int rate, SampleMath math) =>
        channels[0].Length < rate * 400 / 1000
            ? null
            : Loudness.IntegratedLufsOfWeighted([.. channels.Select(c => Loudness.KWeight([.. c.Select(v => (double)v)], rate, math))], rate, math);

    // the same correction loop on float samples; the limiter is the float master limiter (ceiling -0.1 dBFS)
    private static (float[] Left, float[] Right, double GainDb, double? Reached) LimitedFloat(
        float[] left, float[] right, bool stereo, int rate, double target, double firstGainDb, double maxGain, SampleMath math)
    {
        double gainDb = firstGainDb;
        float[] bestL = left, bestR = right;
        double? now = null;
        for (int round = 0; round < 5; round++)
        {
            double g = Dsp.DbToLinear(gainDb, math);
            float[] a = [.. left.Select(v => (float)(v * g))];
            float[][] limited = stereo ? FloatMaster.Limit(-10, rate, a, [.. right.Select(v => (float)(v * g))]) : FloatMaster.Limit(-10, rate, a);
            bestL = limited[0];
            bestR = stereo ? limited[1] : bestL;
            now = LufsOf(stereo ? [bestL, bestR] : [bestL], rate, math);
            double missing = now is null ? 0 : target - now.Value;
            if (round == 4 || Math.Abs(missing) < 0.05 || (missing > 0 && gainDb >= maxGain)) break;
            gainDb = Math.Clamp(gainDb + missing, -60, maxGain);
        }

        return (bestL, bestR, gainDb, now);
    }

    /// <summary>
    /// The gain with a look-ahead limiter after it (ceiling -0.1 dBFS, 100 ms release, 5 ms look-ahead as the master): the limiter takes some level off the
    /// peaks, so the gain is corrected by what is still missing, up to four times, until the result is within 0.05 LU of the target or max_gain is reached.
    /// </summary>
    private static (short[] Left, short[] Right, double GainDb, double? Reached) Limited(
        short[] left, short[] right, bool stereo, int rate, double target, double firstGainDb, double maxGain, SampleMath math)
    {
        double gainDb = firstGainDb;
        short[] bestL = left, bestR = right;
        double? now = null;
        for (int round = 0; round < 5; round++)
        {
            double g = Dsp.DbToLinear(gainDb, math);
            int[] a = [.. left.Select(v => (int)Math.Round(v * g))];
            int[][] limited = stereo ? AudioEffects.LimitSamples([a, [.. right.Select(v => (int)Math.Round(v * g))]], rate, -10) : AudioEffects.LimitSamples([a], rate, -10);
            bestL = [.. limited[0].Select(v => FixedAudio.Clip(v))];
            bestR = stereo ? [.. limited[1].Select(v => FixedAudio.Clip(v))] : bestL;
            now = Loudness.IntegratedLufs(stereo ? [bestL, bestR] : [bestL], rate, math);
            double missing = now is null ? 0 : target - now.Value;
            if (round == 4 || Math.Abs(missing) < 0.05 || (missing > 0 && gainDb >= maxGain)) break;
            gainDb = Math.Clamp(gainDb + missing, -60, maxGain);
        }

        return (bestL, bestR, gainDb, now);
    }
}
