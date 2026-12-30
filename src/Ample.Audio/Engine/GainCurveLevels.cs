using System.Globalization;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>
/// The curve on the gain of an instrument, a frame at a time: what <see cref="GainCurve.Apply"/> does to the whole take, for a live twin. The numbers are those of
/// <see cref="CurveReader.PerSample"/> (hundredths of a dB) and the factor and its rounding those of the build.
/// </summary>
internal sealed class GainCurveLevels : ITakeLevels
{
    private readonly CurveLine line;
    private readonly double defaultDb;
    private int last = int.MinValue;
    private double factor = 1;

    private GainCurveLevels(CurveLine line, double defaultDb, string key)
    {
        this.line = line;
        this.defaultDb = defaultDb;
        Key = key;
    }

    /// <inheritdoc/>
    public string Key { get; }

    /// <inheritdoc/>
    public bool HasPan => false;

    /// <summary>Reads the curve on the gain of a block.</summary>
    /// <param name="block">The block with the curve.</param>
    /// <param name="template">Its template.</param>
    /// <param name="samplesPerBar">The frames of a bar at <paramref name="rate"/>.</param>
    /// <param name="rate">The sample rate of the sound.</param>
    /// <returns>The levels, or null when the gain is not a curve this step follows (a fade, a control).</returns>
    /// <exception cref="Ample.Core.Abstractions.AmpleException">The curve is malformed.</exception>
    public static GainCurveLevels? Of(BlockNode block, TemplateSpec template, int samplesPerBar, int rate)
    {
        if (!GainCurve.Follows(block)) return null;
        string text = block.Parameters.First(p => p.Name == "gain").Value.Trim().Trim('"').Trim();
        (double min, double max, double defaultDb) = GainCurve.RangeOf(template);
        IReadOnlyList<(long Sample, int Value)> points = Automation.ParseSamples(text, samplesPerBar, rate, 100);
        if (points.Count == 0) return null;
        CurveLine line = new([.. points.Select(p => (p.Sample, (int)Math.Round(Math.Clamp(p.Value, min * 100, max * 100))))], int.MinValue, int.MaxValue);
        return new GainCurveLevels(line, defaultDb, string.Create(CultureInfo.InvariantCulture, $"gain;bar={samplesPerBar};rate={rate};{min};{max};{defaultDb};{text}"));
    }

    /// <inheritdoc/>
    public ITakeLevels ForAnotherReader() => new GainCurveLevels(line.Again(), defaultDb, Key);

    /// <inheritdoc/>
    public void Step(long frame, ref int left, ref int right, bool stereo)
    {
        double now = FactorAt(frame);
        left = Rounded(left * now);
        right = stereo ? Rounded(right * now) : left;
    }

    /// <inheritdoc/>
    public void Step(long frame, ref float left, ref float right, bool stereo)
    {
        double now = FactorAt(frame);
        left = (float)(left * now);
        right = stereo ? (float)(right * now) : left;
    }

    private static int Rounded(double value) => (int)Math.Clamp(Math.Round(value, MidpointRounding.ToEven), short.MinValue, short.MaxValue);

    private double FactorAt(long frame)
    {
        int centi = line.At(frame);
        if (centi == last) return factor;
        last = centi;
        return factor = GainCurve.Factor(centi / 100.0, defaultDb);
    }
}
