namespace Ample.Language;

/// <summary>
/// The rounding of a value that the web Studio rounds as well. <c>Math.Round</c> takes a half to the even number while the browser's <c>Math.round</c> takes it up,
/// so the two would write another number for the same drag or draw a block one step further.
/// </summary>
public static class WebRounding
{
    /// <summary>The nearest whole number, a half up (2.5 is 3, -2.5 is -2), as <c>Math.round</c> of the browser.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The whole number; NaN and infinity stay as they are.</returns>
    public static double HalfUp(double value)
    {
        double floor = Math.Floor(value);
        return value - floor >= 0.5 ? floor + 1 : floor;
    }

    /// <summary>The nearest number with this many decimals, a half up.</summary>
    /// <param name="value">The value.</param>
    /// <param name="decimals">The decimals, 0 to 9.</param>
    /// <returns>The number.</returns>
    public static double HalfUp(double value, int decimals)
    {
        double scale = Math.Pow(10, decimals);
        return HalfUp(value * scale) / scale;
    }
}
