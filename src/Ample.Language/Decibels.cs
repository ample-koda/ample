using System.Globalization;

namespace Ample.Language;

/// <summary>
/// Levels in decibels as every block reads them: a number with or without "dB", decimals included, kept in hundredths of a decibel.
/// The names listed in <see cref="Is"/> are the effect levels, for knobs and for the renderers that share one number reader.
/// </summary>
public static class Decibels
{
    /// <summary>True when the parameter of the block type is a level of an effect in decibels.</summary>
    /// <param name="blockType">The type of the block (eq, compressor...).</param>
    /// <param name="name">The name of the parameter.</param>
    public static bool Is(string blockType, string name) => (blockType, name) is ("eq", "low" or "mid" or "high") or ("compressor", "threshold" or "makeup")
        or ("limiter", "ceiling") or ("gate", "threshold") or ("deesser", "threshold") or ("duck", "depth") or ("master", "limiter")
        or ("distortion", "drive" or "level");

    /// <summary>The leading number of a level ("-3.5 dB", "6", in quotes or not) in hundredths of a decibel; halves go away from zero.</summary>
    /// <param name="text">The text as written.</param>
    /// <param name="fallback">What a missing or unreadable value gives, in hundredths.</param>
    /// <returns>The level in hundredths of a decibel.</returns>
    public static int Hundredths(string? text, int fallback)
    {
        string t = (text ?? string.Empty).Trim().Trim('"').Trim();
        int end = 0;
        bool dot = false;
        while (end < t.Length && (char.IsAsciiDigit(t[end]) || (end == 0 && t[end] is '-' or '+') || (!dot && t[end] == '.')))
        {
            dot |= t[end] == '.';
            end++;
        }

        return decimal.TryParse(t[..end], NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal v)
            && Math.Abs(v) < 1000000m
            ? (int)Math.Round(v * 100m, MidpointRounding.AwayFromZero)
            : fallback;
    }
}
