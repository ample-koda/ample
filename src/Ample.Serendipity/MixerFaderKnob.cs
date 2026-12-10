using System.Globalization;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The <c>fader</c> knob of a bus or mixer in the mixer view (0 to 100 %, in hundredths of a percent as the engine reads it). The level it gives comes from
/// <see cref="MixFader.Fixed"/>, the rule the build plays; nothing here copies the curve.
/// </summary>
public static class MixerFaderKnob
{
    /// <summary>The knob at 100 %, the default.</summary>
    public const int Full = 10000;

    /// <summary>The knob of a written fader in hundredths of a percent; a missing or unreadable value is 100 %.</summary>
    /// <param name="text">The fader text.</param>
    public static int Read(string? text) => Math.Clamp(Decibels.Hundredths(text, Full), 0, Full);

    /// <summary>The text the knob writes: <c>42.19 %</c>.</summary>
    /// <param name="knob">The knob, 0 to 10000.</param>
    public static string Text(int knob) => (Math.Clamp(knob, 0, Full) / 100m).ToString("0.##", CultureInfo.InvariantCulture) + " %";

    /// <summary>Why the knob cannot be turned: "curve" for a curve or an expression, "control" for a control connected to it, null when it can.</summary>
    /// <param name="block">The bus or mixer.</param>
    public static string? Moving(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (block.Froms.Any(f => !f.Disabled && f.Input == "fader")) return "control";
        string? text = block.Parameters.LastOrDefault(p => p.Name == "fader")?.Value;
        return text is not null && MixFader.Fixed(text, Curve(block)) is null ? "curve" : null;
    }

    /// <summary>The fader-curve a block has written, or null.</summary>
    /// <param name="block">The bus or mixer.</param>
    public static string? Curve(BlockNode block) => block?.Parameters.LastOrDefault(p => p.Name == "fader-curve")?.Value.Trim().Trim('"').Trim();

    /// <summary>The level of a knob in dB with a fader-curve, from the build's rule (negative infinity at 0 %).</summary>
    /// <param name="knob">The knob, 0 to 10000.</param>
    /// <param name="curve">The fader-curve text (linear when empty).</param>
    public static double Db(int knob, string? curve)
    {
        int gain = MixFader.Fixed(Text(knob), curve) ?? 32768;
        return gain <= 0 ? double.NegativeInfinity : 20 * Math.Log10(gain / 32768.0);
    }

    /// <summary>The hover text of the knob: <c>Fader 42.19 %: -15.14 dB, nectar</c>.</summary>
    /// <param name="knob">The knob, 0 to 10000.</param>
    /// <param name="curve">The fader-curve text.</param>
    /// <param name="moving">"curve" or "control" when the fader moves, else null.</param>
    public static string Tip(int knob, string? curve, string? moving)
    {
        string name = string.Equals(curve, "nectar", StringComparison.Ordinal) ? "nectar" : "linear";
        if (moving is not null) return "Fader: " + moving + ", " + name;
        double db = Db(knob, curve);
        string level = double.IsFinite(db) ? db.ToString("0.00", CultureInfo.InvariantCulture) : "-inf";
        return "Fader " + Text(knob) + ": " + level + " dB, " + name;
    }

    /// <summary>The knob after a notch of the wheel: 1 % (0.1 % with Shift), up is louder.</summary>
    /// <param name="knob">The knob now.</param>
    /// <param name="delta">The wheel delta.</param>
    /// <param name="fine">Whether Shift is held.</param>
    public static int Wheel(int knob, int delta, bool fine) => Math.Clamp(knob + (Math.Sign(delta) * (fine ? 10 : 100)), 0, Full);

    /// <summary>The knob during a drag: 100 px up is the whole range (four times finer with Shift).</summary>
    /// <param name="from">The knob when the drag began.</param>
    /// <param name="up">How far the pointer moved up, in pixels.</param>
    /// <param name="fine">Whether Shift is held.</param>
    public static int Dragged(int from, double up, bool fine) => (int)Math.Clamp(Math.Round(from + (up * 100 / (fine ? 4 : 1))), 0, Full);

    /// <summary>The angle of the knob in degrees: -135 at 0 % to +135 at 100 %.</summary>
    /// <param name="knob">The knob.</param>
    public static double Angle(int knob) => (Math.Clamp(knob, 0, Full) / (double)Full * 270) - 135;
}
