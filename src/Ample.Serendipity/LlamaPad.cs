using System.Globalization;
using System.Text.RegularExpressions;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>A point of a recording on the pad: seconds since the recording started, the vowel and the mouth (0 to 1).</summary>
/// <param name="Seconds">The time.</param>
/// <param name="Vowel">The vowel.</param>
/// <param name="Mouth">The mouth.</param>
public sealed record PadPoint(double Seconds, double Vowel, double Mouth);

/// <summary>
/// The pure part of the Delay Llama window (plan/native-studio-gaps.md S1, web/lib/llama-pad.mjs): the vowel and the mouth of a block as places on the
/// pad (x is the vowel a e i o u, y the mouth from closed to open), what the Set mode writes, and the curves a recording writes.
/// </summary>
public static partial class LlamaPad
{
    /// <summary>The knobs of the window: parameter, label, lowest, highest, unit as written, and the default.</summary>
    public static IReadOnlyList<(string Name, string Label, double Min, double Max, string Unit, double Default)> Knobs { get; } =
    [
        ("voice", "Voice", 0, 100, string.Empty, 50), ("glide", "Glide", 0, 600, " ms", 60), ("vibrato", "Vibrato", 0, 100, "%", 30),
        ("breath", "Breath", 0, 100, "%", 50), ("unison", "Unison", 1, 7, string.Empty, 1), ("echo", "Echo", 0, 100, "%", 0),
        ("gain", "Level", -36, 6, " dB", -6), ("leveler", "Leveler", 0, 100, "%", 50),
    ];

    /// <summary>The vowel of a value as a place from 0 (a) to 1 (u): a letter, a number 0 to 100, or the middle for anything else (a curve).</summary>
    /// <param name="value">The value as written.</param>
    /// <returns>The place.</returns>
    public static double VowelOf(string? value)
    {
        string t = Clean(value).ToLowerInvariant();
        int letter = t.Length == 1 ? "aeiou".IndexOf(t[0], StringComparison.Ordinal) : -1;
        return letter >= 0 ? letter / 4.0 : Math.Clamp(KnobValue(t, 50) / 100, 0, 1);
    }

    /// <summary>The mouth of a value as a place from 0 (closed) to 1 (open); 0.6 when it does not start with a number.</summary>
    /// <param name="value">The value as written.</param>
    /// <returns>The place.</returns>
    public static double MouthOf(string? value) => Math.Clamp(KnobValue(value, 60) / 100, 0, 1);

    /// <summary>Whether a value is a curve (<c>auto(...)</c>, <c>lfo(...)</c>, <c>env(...)</c>): the Set mode leaves it alone and its knob is off.</summary>
    /// <param name="value">The value as written.</param>
    /// <returns>True when it is.</returns>
    public static bool IsCurve(string? value)
    {
        string t = Clean(value);
        return t.StartsWith("auto(", StringComparison.Ordinal) || t.StartsWith("lfo(", StringComparison.Ordinal) || t.StartsWith("env(", StringComparison.Ordinal);
    }

    /// <summary>What the Set mode writes for a place on the pad: vowel and mouth as whole numbers, but not over a curve.</summary>
    /// <param name="vowel">The vowel place.</param>
    /// <param name="mouth">The mouth place.</param>
    /// <param name="vowelNow">The vowel as written now.</param>
    /// <param name="mouthNow">The mouth as written now.</param>
    /// <returns>The parameters to write.</returns>
    public static IReadOnlyList<(string Name, string Value)> SetValues(double vowel, double mouth, string? vowelNow, string? mouthNow)
    {
        List<(string, string)> values = [];
        if (!IsCurve(vowelNow)) values.Add(("vowel", Whole(vowel)));
        if (!IsCurve(mouthNow)) values.Add(("mouth", Whole(mouth)));
        return values;
    }

    /// <summary>
    /// The curve a recording writes for one of the two values: a point in bars of the song (from the bar the recording started at) wherever the value moved 4 or more,
    /// and the last point; a single point is a plain number. Bars keep two decimals and always go up.
    /// </summary>
    /// <param name="points">The recording.</param>
    /// <param name="vowel">True for the vowel, false for the mouth.</param>
    /// <param name="firstBar">The bar the recording started at.</param>
    /// <param name="tempo">The tempo.</param>
    /// <param name="beatsPerBar">Quarter beats per bar.</param>
    /// <returns>The value to write.</returns>
    public static string CurveText(IReadOnlyList<PadPoint> points, bool vowel, double firstBar, double tempo, double beatsPerBar = 4) =>
        CurveText(points, vowel, seconds => firstBar + (seconds * tempo / (beatsPerBar * 60)));

    /// <summary>The recorded points of one hand as a curve, with the bar of each moment told by the song (its later tempos and meters).</summary>
    /// <param name="points">The points.</param>
    /// <param name="vowel">The vowel, or the mouth.</param>
    /// <param name="barAt">The bar (from 1, with a fraction) at a number of seconds from the start of the recording.</param>
    /// <returns>The text of the value.</returns>
    public static string CurveText(IReadOnlyList<PadPoint> points, bool vowel, Func<double, double> barAt)
    {
        ArgumentNullException.ThrowIfNull(barAt);
        ArgumentNullException.ThrowIfNull(points);
        List<(double Bar, int Value)> kept = [];
        for (int i = 0; i < points.Count; i++)
        {
            PadPoint p = points[i];
            int value = (int)WebRounding.HalfUp((vowel ? p.Vowel : p.Mouth) * 100);
            double bar = WebRounding.HalfUp(barAt(p.Seconds), 2);
            if (kept.Count == 0 || Math.Abs(value - kept[^1].Value) >= 4 || i == points.Count - 1)
                kept.Add((kept.Count > 0 && bar <= kept[^1].Bar ? WebRounding.HalfUp(kept[^1].Bar + 0.01, 2) : bar, value));
        }

        if (kept.Count == 0) return vowel ? "50" : "60";
        if (kept.Count == 1) return kept[0].Value.ToString(CultureInfo.InvariantCulture);
        return "auto(" + string.Join(", ", kept.Select(k => Math.Max(1, k.Bar).ToString("0.##", CultureInfo.InvariantCulture) + ":" + k.Value.ToString(CultureInfo.InvariantCulture))) + ")";
    }

    /// <summary>The number of a knob value as written (60 ms, 30%, -6 dB), or the fallback.</summary>
    /// <param name="value">The value.</param>
    /// <param name="fallback">The fallback.</param>
    /// <returns>The number.</returns>
    public static double KnobValue(string? value, double fallback)
    {
        Match found = StartNumber().Match(Clean(value));
        return found.Success ? double.Parse(found.Value, NumberStyles.Float, CultureInfo.InvariantCulture) : fallback;
    }

    /// <summary>A knob value as it is written (a whole number with the unit of the knob).</summary>
    /// <param name="value">The number.</param>
    /// <param name="unit">The unit as written (" ms", "%", " dB" or empty).</param>
    /// <returns>The text.</returns>
    public static string KnobText(double value, string unit) => ((int)WebRounding.HalfUp(value)).ToString(CultureInfo.InvariantCulture) + unit;

    private static string Whole(double place) => ((int)WebRounding.HalfUp(Math.Clamp(place, 0, 1) * 100)).ToString(CultureInfo.InvariantCulture);

    private static string Clean(string? value) => (value ?? string.Empty).Trim().Trim('"').Trim();

    [GeneratedRegex(@"^[+-]?(?:[0-9]+\.?[0-9]*|\.[0-9]+)", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex StartNumber();
}
