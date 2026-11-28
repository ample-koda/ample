namespace Ample.Audio.Engine;

/// <summary>Scales the sound to a target peak or a target integrated loudness (never past -0.1 dBFS), so a quiet recording needs no hand-found gain.</summary>
internal sealed class NormalizeRenderer : ExtraEffect
{
    public override string BlockType => "normalize";

    public override string Version => "1";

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

    /// <summary>The one gain of a normalize (linear), from the peak and the integrated loudness of its whole input; shared with the Fuse twin (W30).</summary>
    /// <param name="peak">The peak of the input (<see cref="PeakOf"/>).</param>
    /// <param name="lufs">The integrated loudness of the input, asked only in the loudness mode.</param>
    /// <param name="mode">The mode text.</param>
    /// <param name="peakTarget">The target peak in dBFS.</param>
    /// <param name="loudnessTarget">The target loudness in LUFS.</param>
    /// <param name="maxGain">The largest gain in dB.</param>
    /// <returns>The gain.</returns>
    internal static double GainOf(double peak, Func<double?> lufs, string mode, double peakTarget, double loudnessTarget, double maxGain)
    {
        double gainDb = 0;
        if (peak > 0)
        {
            double peakDb = 20 * Math.Log10(peak / 32768);
            if (mode == "loudness")
            {
                double? measured = lufs();
                gainDb = measured is null ? 0 : loudnessTarget - measured.Value;
                gainDb = Math.Min(gainDb, -0.1 - peakDb);
            }
            else
            {
                gainDb = peakTarget - peakDb;
            }
        }

        gainDb = Math.Clamp(gainDb, -60, maxGain);
        return Dsp.DbToLinear(gainDb);
    }

    protected override IReadOnlyList<RenderOutput> Process(RenderRequest r, CancellationToken cancellationToken)
    {
        (short[] left, short[] right, int rate, bool stereo) = Input(r);
        double peak = PeakOf(left, right, stereo);
        double g = GainOf(
            peak, () => Loudness.IntegratedLufs(stereo ? [left, right] : [left], rate), Text(r, "mode"), Num(r, "peak", -1), Num(r, "loudness", -18), Num(r, "max_gain", 48));
        short[] l = new short[left.Length];
        short[] rr = stereo ? new short[right.Length] : l;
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

        return Out(Encode(l, rr, rate, stereo));
    }
}
