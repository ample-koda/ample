using System.Globalization;

namespace Ample.Tracker.Foundations;

// The twin (web/lib/tracker/foundations/num.mjs) is written by hand: both languages round to and from decimal in the same way.

/// <summary>Numbers to text and back, always with a point and never with a culture.</summary>
internal static class Num
{
    /// <summary>Whether a text is digits with at most one point and a minus in front, at most 64 characters.</summary>
    internal static bool IsNumber(string text)
    {
        if (text.Length is 0 or > 64) return false;
        int digits = 0, points = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c >= '0' && c <= '9') digits++;
            else if (c == '.') points++;
            else if (c != '-' || i != 0) return false;
        }

        return digits > 0 && points <= 1;
    }

    /// <summary>The number in a text that <see cref="IsNumber"/> accepts; NaN for another text.</summary>
    internal static double Parse(string text) =>
        IsNumber(text) && double.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double value)
            ? value : double.NaN;

    /// <summary>The whole number in a text of digits (and a minus in front) of at most 9 digits, else the other value.</summary>
    internal static int Int(string text, int otherwise)
    {
        int from = text.StartsWith('-') ? 1 : 0, n = text.Length - from;
        if (n is < 1 or > 9) return otherwise;
        int value = 0;
        for (int i = from; i < text.Length; i++)
        {
            char c = text[i];
            if (c < '0' || c > '9') return otherwise;
            value = value * 10 + (c - '0');
        }

        return from == 1 ? -value : value;
    }

    /// <summary>The value of a hex text of 1 to 8 digits, or -1.</summary>
    internal static long Hex(string text) =>
        text.Length is > 0 and <= 8 && long.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out long value) ? value : -1;

    /// <summary>Upper-case hex with leading zeros.</summary>
    internal static string ToHex(long value, int digits) => value.ToString("X" + digits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    /// <summary>A whole number.</summary>
    internal static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>The shortest decimal that reads back to this double, never with an exponent.</summary>
    internal static string Shortest(double value) => Plain(value.ToString("R", CultureInfo.InvariantCulture));

    /// <summary>The shortest decimal that reads back to this 32-bit float.</summary>
    internal static string Shortest32(double value) => Plain(((float)value).ToString("R", CultureInfo.InvariantCulture));

    /// <summary>A decimal with so many digits behind the point.</summary>
    internal static string Fixed(double value, int digits) =>
        value.ToString("F" + digits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    private static string Plain(string text)
    {
        int e = text.IndexOf('E', StringComparison.Ordinal);
        if (e < 0) return text == "-0" ? "0" : text;
        bool minus = text[0] == '-';
        string digits = text[(minus ? 1 : 0)..e];
        int point = digits.IndexOf('.', StringComparison.Ordinal);
        int whole = (point < 0 ? digits.Length : point) + int.Parse(text[(e + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        digits = digits.Replace(".", "", StringComparison.Ordinal);
        string result = whole <= 0 ? "0." + new string('0', -whole) + digits
            : whole >= digits.Length ? digits + new string('0', whole - digits.Length) : digits[..whole] + "." + digits[whole..];
        return minus ? "-" + result : result;
    }
}
