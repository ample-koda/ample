namespace Ample.Audio.Engine;

/// <summary>How often a number parameter that follows a curve is read: per sample, per render block, or at the start of each note.</summary>
public enum FollowRate
{
    /// <summary>Every sample (gain-like values that cannot click because the curve is joined by straight lines).</summary>
    Sample,

    /// <summary>At the start of every render block, smoothed (coefficients of a filter, a pitch).</summary>
    Block,

    /// <summary>At the start of each note: the value changes through the song, not inside one note (envelope and glide times).</summary>
    Note,
}

/// <summary>
/// The one reader of a number parameter that is written as a curve (auto, lfo or env): the value per sample in the unit of the parameter, in hundredths, clamped
/// to the range of the parameter. The browser twin is web/lib/curve-reader.mjs; the shared corpus is spec-tests/curves/reader.json.
/// </summary>
public static class CurveReader
{
    /// <summary>The value per sample of a parameter text that is a curve, or null when the text is not a curve.</summary>
    /// <param name="text">The parameter text.</param>
    /// <param name="samplesPerBar">Samples in a bar.</param>
    /// <param name="sampleRate">The sample rate.</param>
    /// <param name="firstBar">The first bar of the range (1-based).</param>
    /// <param name="length">The number of samples.</param>
    /// <param name="min">The lowest value of the parameter (points are clamped).</param>
    /// <param name="max">The highest value of the parameter.</param>
    /// <returns>The values, or null.</returns>
    public static double[]? PerSample(string text, int samplesPerBar, int sampleRate, int firstBar, int length, double min, double max) =>
        PerSampleFrom(text, samplesPerBar, sampleRate, (long)(firstBar - 1) * samplesPerBar, length, min, max);

    /// <summary>The same values from the sample <paramref name="start"/> on (counted from bar 1), without the samples before it.</summary>
    /// <param name="text">The parameter text.</param>
    /// <param name="samplesPerBar">Samples in a bar.</param>
    /// <param name="sampleRate">The sample rate.</param>
    /// <param name="start">The first sample, counted from the start of bar 1.</param>
    /// <param name="length">The number of samples.</param>
    /// <param name="min">The lowest value of the parameter (points are clamped).</param>
    /// <param name="max">The highest value of the parameter.</param>
    /// <returns>The values, or null.</returns>
    public static double[]? PerSampleFrom(string text, int samplesPerBar, int sampleRate, long start, int length, double min, double max)
    {
        ArgumentNullException.ThrowIfNull(text);
        string t = text.Trim().Trim('"').Trim();
        if (!Automation.Is(t) || Fades.Is(t) || ControlBinding.Is(t))
        {
            return null;
        }

        int[] curve = Automation.CurveFrom(Automation.ParseSamples(t, samplesPerBar, sampleRate, 100), start, length,
            v => (int)Math.Round(Math.Clamp(v, min * 100, max * 100)));
        double[] values = new double[length];
        for (int i = 0; i < length; i++)
        {
            values[i] = curve[i] / 100.0;
        }

        return values;
    }

    /// <summary>The value at a sample (clamped into the curve), or the fixed value when there is no curve.</summary>
    /// <param name="curve">The curve of <see cref="PerSample"/>, or null.</param>
    /// <param name="sample">The sample.</param>
    /// <param name="fixedValue">The value without a curve.</param>
    /// <returns>The value.</returns>
    public static double At(double[]? curve, long sample, double fixedValue) =>
        curve is null || curve.Length == 0 ? fixedValue : curve[(int)Math.Clamp(sample, 0, curve.Length - 1)];
}
