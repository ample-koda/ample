using System.Globalization;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Voice;

/// <summary>What one <c>band N</c> section of a <c>peq</c> 2.0 block says; an empty text or a null leaves the value to the flat parameters of the band.</summary>
/// <param name="Number">The band, 1..8.</param>
/// <param name="Type">auto, peak, lowshelf, highshelf, notch, lowcut, highcut, bandpass or tilt.</param>
/// <param name="Hz">A frequency, or a curve, or empty.</param>
/// <param name="Gain">A gain in dB, or a curve, or empty.</param>
/// <param name="Q">A quality factor, or a curve, or empty.</param>
/// <param name="Off">True when the section switches the band off.</param>
/// <param name="Slope">6, 12, 18, 24, 36 or 48 dB per octave.</param>
/// <param name="Stereo">stereo, mid, side, left or right.</param>
/// <param name="Dynamic">off, above or below.</param>
/// <param name="ThresholdDb">The level where a dynamic band starts.</param>
/// <param name="Ratio">How far a dynamic band moves its gain.</param>
/// <param name="AttackMs">The attack of the detector.</param>
/// <param name="ReleaseMs">The release of the detector.</param>
public sealed record PeqBandPatch(
    int Number, string Type = "auto", string Hz = "", string Gain = "", string Q = "", bool Off = false, int Slope = 12, string Stereo = "stereo",
    string Dynamic = "off", double ThresholdDb = -30, double Ratio = 2, double AttackMs = 10, double ReleaseMs = 100);

/// <summary>The sections of a <c>peq</c> 2.0 block.</summary>
/// <param name="Bands">The written bands, by number.</param>
/// <param name="OutputGainDb">The level after the last band.</param>
/// <param name="Linear">True for the linear-phase mode (the sound is delayed and the build moves it back).</param>
/// <param name="Quality">low, medium or high: the length of the linear-phase filter.</param>
/// <param name="FollowCurves">True when bands that follow a curve or are dynamic may be used with linear phase.</param>
public sealed record PeqPatch(IReadOnlyList<PeqBandPatch> Bands, double OutputGainDb = 0, bool Linear = false, string Quality = "medium", bool FollowCurves = false);

/// <summary>The sections of an <c>eq</c> 2.0 block.</summary>
/// <param name="Low">The low band section: gain, corner and Q as written (a number, a curve, or empty for the flat option).</param>
/// <param name="Mid">The mid band section.</param>
/// <param name="High">The high band section.</param>
/// <param name="OutputGainDb">The level after the bands.</param>
public sealed record EqPatch(EqBandPatch Low, EqBandPatch Mid, EqBandPatch High, double OutputGainDb = 0)
{
    /// <summary>Gets a patch with no band sections.</summary>
    public EqPatch()
        : this(new EqBandPatch(), new EqBandPatch(), new EqBandPatch())
    {
    }

    /// <summary>The Q of the low shelf as a number (a curve counts as the default).</summary>
    public double LowQ => Low.QValue(0.7071);

    /// <summary>The Q of the mid band as a number.</summary>
    public double MidQ => Mid.QValue(0.8);

    /// <summary>The Q of the high shelf as a number.</summary>
    public double HighQ => High.QValue(0.7071);
}

/// <summary>One band section of an <c>eq</c> 2.0 block; an option that is not written is empty and the flat option of the block counts.</summary>
/// <param name="Gain">The gain in dB: a number, a curve or empty.</param>
/// <param name="Hz">The corner (mid: the centre) in Hz: a number, a curve or empty.</param>
/// <param name="Q">The Q: a number, a curve or empty.</param>
public sealed record EqBandPatch(string Gain = "", string Hz = "", string Q = "")
{
    /// <summary>The Q as a number; the fallback when it is empty or a curve.</summary>
    /// <param name="fallback">The Q of the band without the option.</param>
    /// <returns>The Q.</returns>
    public double QValue(double fallback) => double.TryParse(Q, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : fallback;
}

public static partial class SynthPatchReader
{
    /// <summary>Reads the sections of an eq.</summary>
    /// <param name="block">The name of the block (for the messages).</param>
    /// <param name="sections">The sections written in the block.</param>
    /// <param name="specs">What the template says about them.</param>
    /// <returns>The settings.</returns>
    public static EqPatch ReadEq(string block, IReadOnlyList<SectionNode> sections, IReadOnlyList<SectionSpec> specs)
    {
        ArgumentNullException.ThrowIfNull(sections);
        ArgumentNullException.ThrowIfNull(specs);
        EqBandPatch Band(string kind, double minHz, double maxHz)
        {
            Reader r = Single(block, sections, specs, kind);
            return new EqBandPatch(PeqValue(r, "gain", "dB", -12, 12), PeqValue(r, "hz", "Hz", minHz, maxHz), PeqValue(r, "q", string.Empty, 0.1, 18));
        }

        return new EqPatch(Band("low", 40, 2000), Band("mid", 20, 20000), Band("high", 1000, 12000), Single(block, sections, specs, "output").Num("gain"));
    }

    /// <summary>The most bands of a peq.</summary>
    public const int MaxPeqBands = 8;

    // a number of text (with its unit) or a curve, checked against a range; empty stays empty
    private static string PeqValue(Reader r, string name, string unit, double min, double max)
    {
        string text = r.Text(name).Trim();
        if (text.Length == 0 || Automation.Is(text)) return text;
        string number = UnitValues.Normalize(text, unit).Trim();
        if (unit.Length > 0 && number.EndsWith(unit, StringComparison.OrdinalIgnoreCase)) number = number[..^unit.Length].Trim();
        if (!double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) || !double.IsFinite(v)) throw r.Fail($"{name} {text} is not a number or a curve");
        if (v < min || v > max) throw r.Fail($"{name} {text} is outside {min.ToString(CultureInfo.InvariantCulture)} to {max.ToString(CultureInfo.InvariantCulture)}");
        return number;
    }

    /// <summary>Reads the sections of a peq.</summary>
    /// <param name="block">The name of the block (for the messages).</param>
    /// <param name="sections">The sections written in the block.</param>
    /// <param name="specs">What the template says about them.</param>
    /// <returns>The settings.</returns>
    public static PeqPatch ReadPeq(string block, IReadOnlyList<SectionNode> sections, IReadOnlyList<SectionSpec> specs)
    {
        ArgumentNullException.ThrowIfNull(sections);
        ArgumentNullException.ThrowIfNull(specs);
        List<PeqBandPatch> bands = [];
        foreach (SectionNode s in sections.Where(s => s.Kind == "band").OrderBy(s => Index(block, s, MaxPeqBands, "band")))
        {
            int n = Index(block, s, MaxPeqBands, "band");
            if (bands.Any(b => b.Number == n)) throw new AmpleException("AMP5351", $"{block}: band {n} is written twice");
            Reader r = For(block, specs, "band", s);
            string type = r.Choice("type");
            int slope = int.Parse(r.Choice("slope"), CultureInfo.InvariantCulture);
            if (type == "bandpass" && slope is 6 or 18) throw r.Fail($"slope {slope} is not for a bandpass (12, 24, 36 or 48)");
            bands.Add(new PeqBandPatch(
                n, type, PeqValue(r, "hz", "Hz", 20, 20000), PeqValue(r, "gain", "dB", -24, 24), PeqValue(r, "q", string.Empty, 0.1, 18), r.Choice("enabled") == "off", slope,
                r.Choice("stereo"), r.Choice("dynamic"), r.Num("threshold"), r.Num("ratio"), r.Num("attack"), r.Num("release")));
        }

        Reader phase = Single(block, sections, specs, "phase");
        return new PeqPatch(bands, Single(block, sections, specs, "output").Num("gain"), phase.Choice("mode") == "linear", phase.Choice("quality"), phase.Choice("follow-curves") == "on");
    }
}
