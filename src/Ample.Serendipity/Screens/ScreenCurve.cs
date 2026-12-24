using System.Globalization;

namespace Ample.Serendipity.Screens;

/// <summary>What a curve is of.</summary>
public enum ScreenCurveKind
{
    /// <summary>There is none.</summary>
    None,

    /// <summary>The response of a filter: type (0 low, 1 high, 2 band, 3 notch), octaves above 20 Hz, Q.</summary>
    Filter,

    /// <summary>The response of an equalizer; four numbers a band: type (0 peak, 1 low shelf, 2 high shelf, 3 notch, 4 low cut, 5 high cut), octaves above 20 Hz, dB, Q.</summary>
    Eq,

    /// <summary>An envelope: attack, decay, sustain and release, each 0 to 1, and which of them moves.</summary>
    Envelope,
}

/// <summary>A value of a block, for the curve it belongs to.</summary>
/// <param name="Name">The parameter.</param>
/// <param name="Norm">Its position, 0 to 1.</param>
/// <param name="Text">Its value as text.</param>
public readonly record struct ScreenValue(string Name, double Norm, string Text);

/// <summary>
/// The picture of a filter, an equalizer or an envelope, from the values a block has: a sketch that moves the right way, not a measurement of the sound.
/// The twin of web/lib/device-curves.mjs; both are held to spec-tests/twins/device-screens.json.
/// </summary>
public sealed class ScreenCurve
{
    /// <summary>The octaves from the left edge (20 Hz) to the right edge (20 kHz).</summary>
    public const double Octaves = 10;

    private const int Most = 24;
    private readonly double[] values = new double[Most];

    /// <summary>Gets what it is of.</summary>
    public ScreenCurveKind Kind { get; private set; }

    /// <summary>Gets how many numbers there are.</summary>
    public int Count { get; private set; }

    /// <summary>Gets where the moving part is, 0 to 1 from the left, or -1.</summary>
    public double Mark { get; private set; } = -1;

    /// <summary>Gets the numbers (<see cref="ScreenCurveKind"/>).</summary>
    public ReadOnlySpan<double> Values => values.AsSpan(0, Count);

    /// <summary>Forgets the curve.</summary>
    public void Clear() => (Kind, Count, Mark) = (ScreenCurveKind.None, 0, -1);

    /// <summary>Takes the curve of another.</summary>
    /// <param name="other">The other.</param>
    public void CopyFrom(ScreenCurve other)
    {
        ArgumentNullException.ThrowIfNull(other);
        (Kind, Count, Mark) = (other.Kind, other.Count, other.Mark);
        other.values.AsSpan(0, other.Count).CopyTo(values);
    }

    /// <summary>Finds the curve a parameter belongs to, or none.</summary>
    /// <param name="all">The values of the block.</param>
    /// <param name="moving">The parameter that moves.</param>
    public void Find(IReadOnlyList<ScreenValue> all, string moving)
    {
        ArgumentNullException.ThrowIfNull(all);
        ArgumentNullException.ThrowIfNull(moving);
        Clear();
        if (moving is "attack" or "decay" or "sustain" or "release") Envelope(all, moving);
        else if (moving.StartsWith("band", StringComparison.Ordinal)) Bands(all, moving);
        else if (moving is "low" or "mid" or "high" or "low_hz" or "high_hz") Tones(all, moving);
        else if (moving is "cutoff" or "resonance" or "type") Filter(all);
    }

    /// <summary>The height at a place.</summary>
    /// <param name="place">0 to 1 from the left.</param>
    /// <returns>0 for the bottom to 1 for the top.</returns>
    public double At(double place) => Math.Clamp(
        Kind switch
        {
            ScreenCurveKind.Filter => (FilterDb(place * Octaves) + 24) / 44,
            ScreenCurveKind.Eq => (EqDb(place * Octaves) + 26) / 52,
            ScreenCurveKind.Envelope => EnvelopeAt(place),
            _ => 0,
        },
        0,
        1);

    /// <summary>Two to a power, close enough for a picture and the same on every machine: whole steps exactly, a parabola between them.</summary>
    /// <param name="power">The power.</param>
    /// <returns>The value.</returns>
    public static double Pow2(double power)
    {
        double held = Math.Clamp(power, -30, 30), whole = Math.Floor(held), part = held - whole, value = 1 + (part * (0.6565 + (0.3435 * part)));
        for (; whole > 0; whole--) value *= 2;
        for (; whole < 0; whole++) value /= 2;
        return value;
    }

    /// <summary>The logarithm of base two, the way back of <see cref="Pow2"/>.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The power, -30 at the least.</returns>
    public static double Log2(double value)
    {
        if (!(value > 0.000000001)) return -30;
        double whole = 0, part = value;
        for (; part >= 2 && whole < 60; whole++) part /= 2;
        for (; part < 1; whole--) part *= 2;
        return whole + ((-0.6565 + Math.Sqrt((0.6565 * 0.6565) + (4 * 0.3435 * (part - 1)))) / (2 * 0.3435));
    }

    /// <summary>The number at the start of a text.</summary>
    /// <param name="text">The text.</param>
    /// <param name="without">What it is when there is none.</param>
    /// <returns>The number.</returns>
    internal static double Number(string? text, double without)
    {
        string whole = (text ?? string.Empty).Trim();
        int length = 0;
        while (length < whole.Length && length < 24 && (char.IsAsciiDigit(whole[length]) || whole[length] == '.' || (length == 0 && whole[length] is '-' or '+'))) length++;
        return double.TryParse(whole.AsSpan(0, length), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : without;
    }

    private static ScreenValue? Of(IReadOnlyList<ScreenValue> all, string name)
    {
        for (int i = 0; i < all.Count; i++) if (all[i].Name == name) return all[i];
        return null;
    }

    private static double NumberOf(IReadOnlyList<ScreenValue> all, string name, double without) => Number(Of(all, name)?.Text, without);

    private static double Octave(double hz) => Math.Clamp(Log2(Math.Max(1, hz) / 20), -4, 12);

    private void Add(double value)
    {
        if (Count < Most) values[Count++] = value;
    }

    private void Envelope(IReadOnlyList<ScreenValue> all, string moving)
    {
        if (Of(all, "attack") is not { } attack || Of(all, "decay") is not { } decay || Of(all, "sustain") is not { } sustain || Of(all, "release") is not { } release) return;
        Kind = ScreenCurveKind.Envelope;
        Add(attack.Norm);
        Add(decay.Norm);
        Add(sustain.Norm);
        Add(release.Norm);
        double rise = attack.Norm * 0.3, fall = rise + (decay.Norm * 0.3);
        Mark = moving switch { "attack" => rise, "decay" => fall, "sustain" => fall + 0.05, _ => fall + 0.1 + (release.Norm * 0.3) };
    }

    private void Bands(IReadOnlyList<ScreenValue> all, string moving)
    {
        for (int band = 1; band <= Most / 4; band++)
        {
            string name = "band" + band.ToString(CultureInfo.InvariantCulture) + "_";
            if (Of(all, name + "hz") is not { } hz || Of(all, name + "enabled")?.Text == "off") continue;
            int type = Of(all, name + "type")?.Text switch { "lowshelf" => 1, "highshelf" => 2, "notch" => 3, "lowcut" => 4, "highcut" => 5, _ => 0 };
            double at = Octave(Number(hz.Text, 1000));
            Add(type);
            Add(at);
            Add(NumberOf(all, name + "gain", 0));
            Add(Math.Max(0.1, NumberOf(all, name + "q", 1)));
            if (moving.StartsWith(name, StringComparison.Ordinal)) Mark = at / Octaves;
        }

        if (Count > 0) Kind = ScreenCurveKind.Eq;
    }

    private void Tones(IReadOnlyList<ScreenValue> all, string moving)
    {
        if (Of(all, "low") is null || Of(all, "mid") is null || Of(all, "high") is null) return;
        Kind = ScreenCurveKind.Eq;
        double low = Octave(NumberOf(all, "low_hz", 250)), high = Octave(NumberOf(all, "high_hz", 3000)), middle = (low + high) / 2;
        Add(1);
        Add(low);
        Add(NumberOf(all, "low", 0));
        Add(1);
        Add(0);
        Add(middle);
        Add(NumberOf(all, "mid", 0));
        Add(1);
        Add(2);
        Add(high);
        Add(NumberOf(all, "high", 0));
        Add(1);
        Mark = (moving is "low" or "low_hz" ? low : moving == "mid" ? middle : high) / Octaves;
    }

    private void Filter(IReadOnlyList<ScreenValue> all)
    {
        if (Of(all, "cutoff") is not { } cutoff) return;
        int type = Of(all, "type")?.Text switch { null or "lowpass" => 0, "highpass" => 1, "bandpass" => 2, "notch" => 3, _ => -1 };
        if (type < 0) return;   // a type there is no sketch of
        Kind = ScreenCurveKind.Filter;
        Add(type);
        Add(Octave(Number(cutoff.Text, 1000)));
        Add(0.7 + (Math.Clamp(NumberOf(all, "resonance", 0), 0, 100) * 0.09));
        Mark = values[1] / Octaves;
    }

    private double FilterDb(double octave)
    {
        double far = octave - values[1], q = values[2], square = Pow2(2 * far), gap = 1 - square, below = -3.0103 * Log2((gap * gap) + (square / (q * q)));
        return values[0] switch
        {
            0 => below,
            1 => below + (12.0412 * far),
            2 => below + (6.0206 * (far - Log2(q))),
            _ => below + (3.0103 * Log2(gap * gap)),
        };
    }

    private double EqDb(double octave)
    {
        double sum = 0;
        for (int i = 0; i + 3 < Count; i += 4)
        {
            double far = octave - values[i + 1], gain = values[i + 2], wide = far * values[i + 3];
            sum += values[i] switch
            {
                0 => gain / (1 + (wide * wide)),
                1 => gain / (1 + Pow2(4 * far)),
                2 => gain / (1 + Pow2(-4 * far)),
                3 => -24 / (1 + (16 * wide * wide)),
                4 => -3.0103 * Log2(1 + Pow2(-4 * far)),
                _ => -3.0103 * Log2(1 + Pow2(4 * far)),
            };
        }

        return sum;
    }

    private double EnvelopeAt(double place)
    {
        double rise = values[0] * 0.3, fall = values[1] * 0.3, sustain = values[2], release = values[3] * 0.3, at = place;
        if (at < rise) return at / rise;
        at -= rise;
        if (at < fall) return 1 - ((1 - sustain) * at / fall);
        at -= fall;
        if (at < 0.1) return sustain;
        at -= 0.1;
        return at < release ? sustain * (1 - (at / release)) : 0;
    }
}
