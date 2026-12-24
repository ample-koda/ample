using System.Windows;
using Ample.Audio.Engine;

namespace Ample.Serendipity;

/// <summary>
/// The curve of a control take as a lane of the arrangement draws it (plan task C1, web/lib/control-choices.mjs): the bar it starts on, its unit, the values and how many values
/// make a second. The points are made for the visible part only, one per pixel column, so drawing costs the width of the view and never the length of the song.
/// </summary>
/// <param name="FirstBar">The bar the curve starts on (1-based).</param>
/// <param name="Unit">The unit (Hz, dB), or null for a general control (0 to 1000).</param>
/// <param name="Values">The values.</param>
/// <param name="Rate">The values per second.</param>
public sealed record ControlLine(int FirstBar, string? Unit, int[] Values, double Rate)
{
    /// <summary>The most values a lane keeps (the server's control route allows as many).</summary>
    public const int MaxPoints = 4000;

    /// <summary>Makes the line of a decoded control curve, cut down to at most <see cref="MaxPoints"/> values.</summary>
    /// <param name="curve">The curve (one value per millisecond).</param>
    /// <returns>The line.</returns>
    public static ControlLine From(ControlCurve curve)
    {
        ArgumentNullException.ThrowIfNull(curve);
        int step = Math.Max(1, (int)Math.Ceiling(curve.Values.Length / (double)MaxPoints));
        int[] values = new int[(curve.Values.Length + step - 1) / step];
        for (int i = 0; i < values.Length; i++) values[i] = curve.Values[Math.Min(curve.Values.Length - 1, i * step)];
        return new ControlLine(Math.Max(1, curve.FirstBar), curve.Unit, values, ControlCurve.Rate / (double)step);
    }

    /// <summary>Gets the value (in the unit of the control, not thousandths) at a time, or null when the time is before the curve or after it.</summary>
    /// <param name="seconds">The time in seconds from bar 1 of the song.</param>
    /// <param name="secondsPerBar">The seconds of a bar at the song's tempo.</param>
    /// <returns>The value.</returns>
    public double? ValueAt(double seconds, double secondsPerBar)
    {
        if (Values.Length == 0 || Rate <= 0 || secondsPerBar <= 0) return null;
        return ValueInCurve(seconds - ((FirstBar - 1) * secondsPerBar));
    }

    /// <summary>Gets the value at a time of the curve itself, or null outside it.</summary>
    /// <param name="seconds">The seconds from the first bar of the curve.</param>
    /// <returns>The value.</returns>
    public double? ValueInCurve(double seconds)
    {
        if (Values.Length == 0 || Rate <= 0) return null;
        int index = (int)Math.Floor(seconds * Rate);
        return index < 0 || index >= Values.Length ? null : Values[index] / 1000.0;
    }

    /// <summary>Gets the range the lane shows: a general control 0 to 1000, one with a unit the range its values really have.</summary>
    /// <returns>The lowest and highest value.</returns>
    public (double Low, double High) Range()
    {
        if (string.IsNullOrEmpty(Unit) || Values.Length == 0) return (0, 1000);
        double low = Values.Min(), high = Values.Max();
        return high > low ? (low, high) : (low, low + 1);
    }

    /// <summary>Makes the points of the line between two x positions of the view, one per pixel column.</summary>
    /// <param name="barOneX">The x of the start of bar 1 (may be left of the view).</param>
    /// <param name="barWidth">The width of a bar in pixels.</param>
    /// <param name="secondsPerBar">The seconds of a bar at the song's tempo.</param>
    /// <param name="left">The left edge of what is visible.</param>
    /// <param name="right">The right edge of what is visible.</param>
    /// <param name="top">The top of the lane.</param>
    /// <param name="height">The height of the lane.</param>
    /// <returns>The points, left to right (empty when the curve is not in view).</returns>
    public IReadOnlyList<Point> Points(double barOneX, double barWidth, double secondsPerBar, double left, double right, double top, double height)
    {
        if (Values.Length == 0 || barWidth <= 0 || secondsPerBar <= 0 || Rate <= 0) return [];
        double start = barOneX + ((FirstBar - 1) * barWidth);
        double pxPerValue = barWidth / secondsPerBar / Rate;
        double end = start + ((Values.Length - 1) * pxPerValue);
        return Points(x => (x - start) / pxPerValue, start, end, left, right, top, height);
    }

    /// <summary>Makes the points of the line in a song with later tempos or meters: every column reads the value that sounds at its place.</summary>
    /// <param name="axis">The bars of the song.</param>
    /// <param name="barX">The x of a bar, from 0.</param>
    /// <param name="barAt">The bar, from 0, at an x.</param>
    /// <param name="left">The left edge of what is visible.</param>
    /// <param name="right">The right edge of what is visible.</param>
    /// <param name="top">The top of the lane.</param>
    /// <param name="height">The height of the lane.</param>
    /// <returns>The points, left to right (empty when the curve is not in view).</returns>
    public IReadOnlyList<Point> Points(BarAxis axis, Func<double, double> barX, Func<double, double> barAt, double left, double right, double top, double height)
    {
        if (Values.Length == 0 || Rate <= 0) return [];
        double origin = axis.SecondsAt(FirstBar - 1), end = barX(axis.BarAtSeconds(origin + ((Values.Length - 1) / Rate)));
        return Points(x => (axis.SecondsAt(barAt(x)) - origin) * Rate, barX(FirstBar - 1), end, left, right, top, height);
    }

    private List<Point> Points(Func<double, double> valueAt, double start, double end, double left, double right, double top, double height)
    {
        double from = Math.Max(left, start), to = Math.Min(right, end);
        if (to < from) return [];
        (double low, double high) = Range();
        List<Point> points = [];
        for (double x = from; ; x = Math.Min(to, Math.Floor(x) + 1))
        {
            int i = Math.Clamp((int)Math.Round(valueAt(x)), 0, Values.Length - 1);
            double y = top + height - 2 - ((Values[i] - low) / (high - low) * (height - 4));
            points.Add(new Point(x, Math.Clamp(y, top, top + height)));
            if (x >= to) break;
        }

        return points;
    }
}
