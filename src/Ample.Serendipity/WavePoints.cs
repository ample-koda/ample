using System.Globalization;

namespace Ample.Serendipity;

/// <summary>The pure rules of the drawn wave: one cycle of 2 to 2048 values from -100 to 100, joined by straight lines.</summary>
public static class WavePoints
{
    /// <summary>The most values.</summary>
    public const int MaxCount = 2048;

    /// <summary>Reads the values of an option text (space or comma between them, optionally in quotes).</summary>
    /// <param name="text">The text.</param>
    /// <returns>The values clamped to -100..100; empty when the text holds anything else.</returns>
    public static IReadOnlyList<double> Parse(string text)
    {
        List<double> values = [];
        foreach (string word in (text ?? string.Empty).Trim().Trim('"').Split([' ', ','], StringSplitOptions.RemoveEmptyEntries))
        {
            if (!double.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) || !double.IsFinite(v)) return [];
            values.Add(Math.Clamp(v, -100, 100));
        }

        return values.Count > MaxCount ? [] : values;
    }

    /// <summary>The text written for the values: up to three decimals (a value that was typed with fewer keeps its text), in quotes like the examples.</summary>
    /// <param name="values">The values.</param>
    /// <returns>For example <c>"0 60 100"</c>.</returns>
    public static string Format(IReadOnlyList<double> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        return "\"" + string.Join(' ', values.Select(One)) + "\"";
    }

    private static string One(double v)
    {
        string text = Math.Clamp(v, -100, 100).ToString("0.###", CultureInfo.InvariantCulture);
        return text == "-0" ? "0" : text;
    }

    /// <summary>Moves one value up or down.</summary>
    /// <param name="values">The values.</param>
    /// <param name="index">The value.</param>
    /// <param name="y">The new value.</param>
    /// <returns>The new list.</returns>
    public static IReadOnlyList<double> Move(IReadOnlyList<double> values, int index, double y)
    {
        ArgumentNullException.ThrowIfNull(values);
        List<double> copy = [.. values];
        if (index >= 0 && index < copy.Count) copy[index] = Math.Clamp(y, -100, 100);
        return copy;
    }

    /// <summary>Adds a value at the place along the cycle (0 to 1).</summary>
    /// <param name="values">The values.</param>
    /// <param name="x">The place, 0 start and 1 end of the cycle.</param>
    /// <param name="y">The value.</param>
    /// <returns>The new list (unchanged at the limit).</returns>
    public static IReadOnlyList<double> Insert(IReadOnlyList<double> values, double x, double y)
    {
        ArgumentNullException.ThrowIfNull(values);
        List<double> copy = [.. values];
        if (copy.Count >= MaxCount) return copy;
        int at = Math.Clamp((int)Math.Round(Math.Clamp(x, 0, 1) * copy.Count), 0, copy.Count);
        copy.Insert(at, Math.Clamp(y, -100, 100));
        return copy;
    }

    /// <summary>Removes a value; two values stay.</summary>
    /// <param name="values">The values.</param>
    /// <param name="index">The value.</param>
    /// <returns>The new list.</returns>
    public static IReadOnlyList<double> Remove(IReadOnlyList<double> values, int index)
    {
        ArgumentNullException.ThrowIfNull(values);
        List<double> copy = [.. values];
        if (copy.Count > 2 && index >= 0 && index < copy.Count) copy.RemoveAt(index);
        return copy;
    }

    /// <summary>The x of a value on a canvas of a width: the values are spread over the width, the last one at the right edge.</summary>
    /// <param name="index">The value.</param>
    /// <param name="count">The number of values.</param>
    /// <param name="width">The width.</param>
    /// <returns>The x.</returns>
    public static double X(int index, int count, double width) => count < 2 ? 0 : width * index / (count - 1);

    /// <summary>The y of a value on a canvas of a height (100 at the top).</summary>
    /// <param name="value">The value.</param>
    /// <param name="height">The height.</param>
    /// <returns>The y.</returns>
    public static double Y(double value, double height) => (100 - value) / 200 * height;

    /// <summary>The value at a y of the canvas.</summary>
    /// <param name="y">The y.</param>
    /// <param name="height">The height.</param>
    /// <returns>The value from -100 to 100.</returns>
    public static double ValueAt(double y, double height) => height <= 0 ? 0 : Math.Clamp(100 - (y / height * 200), -100, 100);

    /// <summary>The value under a pointer, or -1.</summary>
    /// <param name="values">The values.</param>
    /// <param name="x">The pointer x.</param>
    /// <param name="y">The pointer y.</param>
    /// <param name="width">The canvas width.</param>
    /// <param name="height">The canvas height.</param>
    /// <param name="radius">How near counts as a hit.</param>
    /// <returns>The index of the nearest value within the radius.</returns>
    public static int Hit(IReadOnlyList<double> values, double x, double y, double width, double height, double radius)
    {
        ArgumentNullException.ThrowIfNull(values);
        int best = -1;
        double bestD = radius;
        for (int i = 0; i < values.Count; i++)
        {
            double dx = X(i, values.Count, width) - x, dy = Y(values[i], height) - y;
            double d = Math.Sqrt((dx * dx) + (dy * dy));
            if (d <= bestD) { best = i; bestD = d; }
        }

        return best;
    }
}
