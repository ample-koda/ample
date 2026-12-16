using System.Globalization;
using Ample.Audio.Engine;

namespace Ample.Audio.Voice;

/// <summary>One band of a parametric EQ as the engine runs it.</summary>
/// <param name="Number">The band, 1 to 8.</param>
/// <param name="Enabled">False when the band is switched off.</param>
/// <param name="Type">peak, lowshelf, highshelf, notch, lowcut, highcut, bandpass or tilt.</param>
/// <param name="Slope">dB per octave of a cut or a band-pass.</param>
/// <param name="Hz">The frequency.</param>
/// <param name="GainDb">The gain.</param>
/// <param name="Q">The quality factor.</param>
/// <param name="Stereo">stereo, mid, side, left or right.</param>
/// <param name="Dynamic">off, above or below.</param>
public sealed record PeqBandShape(int Number, bool Enabled, string Type, int Slope, double Hz, double GainDb, double Q, string Stereo, string Dynamic)
{
    /// <summary>Gets a value indicating whether the band has a gain (a cut, a notch and a band-pass have none).</summary>
    public bool HasGain => Type is "peak" or "lowshelf" or "highshelf" or "tilt";
}

/// <summary>
/// The frequency response of a peq for the Studio's curve: the bands are read as the engine reads them (flat options of bands 1 to 6, sections of bands 1 to 8) and the
/// response is worked out from the same biquads the engine runs (<c>PeqRenderer.Stages</c>), so the curve and the sound cannot drift apart.
/// </summary>
public static class PeqResponse
{
    /// <summary>The sample rate the curve is worked out at.</summary>
    public const int Rate = 48000;

    private static readonly double[] DefaultHz = [80, 250, 800, 2500, 6000, 12000, 4000, 16000];

    /// <summary>The bands of a block.</summary>
    /// <param name="values">The parameters as written (the flat options).</param>
    /// <param name="patch">The sections, or null.</param>
    /// <returns>The eight bands in order.</returns>
    public static IReadOnlyList<PeqBandShape> Bands(IReadOnlyDictionary<string, string> values, PeqPatch? patch)
    {
        ArgumentNullException.ThrowIfNull(values);
        string Flat(string name, string fallback) => values.TryGetValue(name, out string? v) && v.Trim().Trim('"').Trim() is { Length: > 0 } t ? t : fallback;
        List<PeqBandShape> bands = [];
        for (int n = 1; n <= SynthPatchReader.MaxPeqBands; n++)
        {
            bool flat = n <= 6;
            PeqBandPatch? sec = patch?.Bands.FirstOrDefault(b => b.Number == n);
            string defType = n == 1 ? "lowshelf" : n == 6 ? "highshelf" : "peak";
            string type = sec is not null && sec.Type is not ("auto" or "default") ? sec.Type : flat ? Flat($"band{n}_type", defType) : "peak";
            string hz = sec is { Hz.Length: > 0 } ? sec.Hz : flat ? Flat($"band{n}_hz", string.Empty) : string.Empty;
            string gain = sec is { Gain.Length: > 0 } ? sec.Gain : flat ? Flat($"band{n}_gain", string.Empty) : string.Empty;
            string q = sec is { Q.Length: > 0 } ? sec.Q : flat ? Flat($"band{n}_q", string.Empty) : string.Empty;
            bool enabled = !(flat && Flat($"band{n}_enabled", "on") == "off") && sec?.Off != true;
            bands.Add(new PeqBandShape(
                n, enabled, type, sec?.Slope ?? 12, Math.Clamp(ExtraEffect.NumberOf(hz, DefaultHz[n - 1]), 20, 20000), Math.Clamp(ExtraEffect.NumberOf(gain, 0), -24, 24),
                Math.Clamp(ExtraEffect.NumberOf(q, 1), 0.1, 18), sec?.Stereo ?? "stereo", sec?.Dynamic ?? "off"));
        }

        return bands;
    }

    /// <summary>The three bands of an eq 2.0 as the engine runs them: a low shelf, a peak and a high shelf, each with its Q.</summary>
    /// <param name="values">The parameters as written.</param>
    /// <param name="patch">The sections of the eq.</param>
    /// <returns>The three bands.</returns>
    public static IReadOnlyList<PeqBandShape> EqBands(IReadOnlyDictionary<string, string> values, EqPatch patch)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(patch);
        double Number(string name, double fallback, double min, double max) =>
            Math.Clamp(values.TryGetValue(name, out string? v) ? ExtraEffect.NumberOf(v.Trim().Trim('"').Trim(), fallback) : fallback, min, max);
        // a band section holds the option itself; empty, or a curve (the plot shows the flat value), the flat option of the block counts
        double Section(string written, string flat, double fallback, double min, double max) =>
            double.TryParse(written, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? Math.Clamp(v, min, max) : Number(flat, fallback, min, max);
        double low = Section(patch.Low.Hz, "low_hz", 250, 40, 2000), high = Section(patch.High.Hz, "high_hz", 3000, 1000, 12000);
        if (low > high) (low, high) = (high, low);
        double mid = Section(patch.Mid.Hz, "mid_hz", Math.Sqrt(low * high), 20, 20000);
        return
        [
            new PeqBandShape(1, true, "lowshelf", 12, low, Section(patch.Low.Gain, "low", 0, -12, 12), patch.LowQ, "stereo", "off"),
            new PeqBandShape(2, true, "peak", 12, mid, Section(patch.Mid.Gain, "mid", 0, -12, 12), patch.MidQ, "stereo", "off"),
            new PeqBandShape(3, true, "highshelf", 12, high, Section(patch.High.Gain, "high", 0, -12, 12), patch.HighQ, "stereo", "off"),
        ];
    }

    /// <summary>The delay of the linear-phase mode in milliseconds (the build moves the sound back by it).</summary>
    /// <param name="quality">low, medium or high.</param>
    /// <param name="rate">The sample rate of the song.</param>
    public static double LinearDelayMs(string quality, int rate = 44100) => PeqLinear.Delay(quality) * 1000.0 / rate;

    /// <summary>How many times a second the linear mode makes its filter again when bands follow curves (<c>follow-curves on</c>).</summary>
    /// <param name="quality">low, medium or high.</param>
    /// <param name="rate">The sample rate of the song.</param>
    public static double LinearRedesignsPerSecond(string quality, int rate = 44100) => rate / (double)PeqLinearMoving.Grid(quality);

    /// <summary>The response in dB of one band at a frequency.</summary>
    /// <param name="band">The band.</param>
    /// <param name="frequency">The frequency in Hz.</param>
    public static double BandDb(PeqBandShape band, double frequency)
    {
        ArgumentNullException.ThrowIfNull(band);
        if (!band.Enabled || (band.HasGain && band.GainDb == 0)) return 0;
        // sample-math-ok: the response curve the Studio draws, never in a sample
        double w = 2 * Math.PI * Math.Clamp(frequency, 1, Rate * 0.499) / Rate, c1 = Math.Cos(w), s1 = Math.Sin(w), c2 = Math.Cos(2 * w), s2 = Math.Sin(2 * w), db = 0;
        foreach ((double b0, double b1, double b2, double a1, double a2) in PeqRenderer.Stages(band.Type, band.Slope, band.Hz, band.GainDb, band.Q, Rate))
        {
            double nr = b0 + (b1 * c1) + (b2 * c2), ni = -(b1 * s1) - (b2 * s2), dr = 1 + (a1 * c1) + (a2 * c2), di = -(a1 * s1) - (a2 * s2);
            // sample-math-ok: the response curve the Studio draws, never in a sample
            db += 10 * Math.Log10(Math.Max(1e-24, ((nr * nr) + (ni * ni)) / Math.Max(1e-24, (dr * dr) + (di * di))));
        }

        return db;
    }

    /// <summary>The response in dB of all bands together at a frequency.</summary>
    /// <param name="bands">The bands.</param>
    /// <param name="frequency">The frequency in Hz.</param>
    public static double Db(IReadOnlyList<PeqBandShape> bands, double frequency)
    {
        ArgumentNullException.ThrowIfNull(bands);
        double db = 0;
        foreach (PeqBandShape b in bands) db += BandDb(b, frequency);
        return db;
    }
}
