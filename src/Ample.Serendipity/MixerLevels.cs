using System.Globalization;

namespace Ample.Serendipity;

/// <summary>
/// The level rules of a mixer strip in one place: what a gain may be (the language: -60 to +48 dB), where the fader ends (+12 dB) and what a step, a typed
/// value and the fader do with a level above the end of the scale. Twin of web/lib/mixer-level.mjs; both read spec-tests/twins/mixer-level.json.
/// </summary>
internal static class MixerLevels
{
    /// <summary>The lowest level, in dB.</summary>
    public const int Min = -60;

    /// <summary>The highest level the language allows for a mixer gain, in dB: what can be typed.</summary>
    public const int Max = 48;

    /// <summary>The top of the fader scale, in dB: a higher level is shown at the top, marked as above the scale.</summary>
    public const int ScaleMax = 12;

    /// <summary>A level from the song: "-6", "-6dB" or "-6 dB", to a tenth, cut to the limits like the build does; a missing or unreadable value is 0 dB.</summary>
    /// <param name="text">The text of the song.</param>
    /// <returns>The level in dB.</returns>
    public static double Read(string? text)
    {
        if (text is null) return 0;
        string t = text.Trim();
        if (t.EndsWith("dB", StringComparison.OrdinalIgnoreCase)) t = t[..^2].Trim();
        return double.TryParse(t, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double db) && double.IsFinite(db)
            ? Clamp(db)
            : 0;
    }

    /// <summary>A level cut to the limits of the language and rounded to a tenth.</summary>
    /// <param name="db">The level.</param>
    /// <returns>The level in dB.</returns>
    public static double Clamp(double db) => Math.Clamp(Math.Round(db, 1, MidpointRounding.AwayFromZero), Min, Max);

    /// <summary>A level someone typed: the number is kept when it is inside the limits, else it is refused (null), never cut.</summary>
    /// <param name="text">What was typed.</param>
    /// <returns>The level, or null.</returns>
    public static double? Typed(string? text)
    {
        if (text is null) return null;
        string t = text.Trim().Replace(',', '.');
        if (t.EndsWith("dB", StringComparison.OrdinalIgnoreCase)) t = t[..^2].TrimEnd();
        if (!double.TryParse(t, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double db) || !double.IsFinite(db)) return null;
        return db < Min || db > Max ? null : Math.Round(db, 1, MidpointRounding.AwayFromZero);
    }

    /// <summary>Where the fader stands for a level: at the top for a level above the scale.</summary>
    /// <param name="db">The level.</param>
    /// <returns>The level of the fader position, in dB.</returns>
    public static double FaderAt(double db) => Math.Min(db, ScaleMax);

    /// <summary>Whether a level is above the end of the fader scale.</summary>
    /// <param name="db">The level.</param>
    /// <returns>True above +12 dB.</returns>
    public static bool AboveScale(double db) => db > ScaleMax;

    /// <summary>The level after a step (key or wheel): from the real level, so a step on a level above the scale never starts from +12.</summary>
    /// <param name="db">The real level.</param>
    /// <param name="by">The step in dB, up or down.</param>
    /// <returns>The new level.</returns>
    public static double Step(double db, double by) => Clamp(db + by);

    /// <summary>The level of a strip for a drag: the level it had when the drag began (above the scale) until the fader is moved by more than a few pixels, then the level of the fader.</summary>
    /// <param name="from">The level when the press came.</param>
    /// <param name="movedPixels">How far the pointer went up (negative: down).</param>
    /// <param name="pixelsPerDb">The height of a dB on the fader.</param>
    /// <param name="fine">Whether the drag is the fine one.</param>
    /// <returns>The level in dB.</returns>
    public static double Dragged(double from, double movedPixels, double pixelsPerDb, bool fine)
    {
        if (AboveScale(from) && Math.Abs(movedPixels) < DragSlop) return from;
        return Clamp(from + (movedPixels / pixelsPerDb / (fine ? 4 : 1)));
    }

    /// <summary>The distance in pixels that a drag must go before the level changes.</summary>
    public const double DragSlop = 3;

    /// <summary>The status line of a chosen strip, which a screen reader reads: name, kind and the real level.</summary>
    /// <param name="title">The name of the strip.</param>
    /// <param name="sub">The kind of the strip.</param>
    /// <param name="db">The level.</param>
    /// <param name="steered">Whether a control moves the level.</param>
    /// <param name="moving">Whether a curve moves the level.</param>
    /// <returns>The text.</returns>
    public static string Status(string title, string sub, double db, bool steered, bool moving) =>
        $"strip {title} {sub}" + (steered ? ", level follows a control" : moving ? ", level follows a curve" : ", level " + Spoken(db));

    /// <summary>What a screen reader hears for a strip: its level in full, and when it stands above the scale, that.</summary>
    /// <param name="db">The level.</param>
    /// <returns>The text.</returns>
    public static string Spoken(double db) =>
        (db > 0 ? "+" : string.Empty) + db.ToString(CultureInfo.InvariantCulture) + " dB" + (AboveScale(db) ? ", above the fader scale" : string.Empty);
}
