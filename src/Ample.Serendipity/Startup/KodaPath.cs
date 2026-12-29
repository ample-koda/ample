namespace Ample.Serendipity.Startup;

/// <summary>Where Koda is: the point under the head, how long it waits there, and whether it hops.</summary>
/// <param name="X">The place.</param>
/// <param name="Y">The height, down the screen.</param>
/// <param name="Waits">How long it stands there, in milliseconds.</param>
/// <param name="Hops">Whether it is in the air.</param>
/// <param name="Home">Whether it stands at the end.</param>
internal readonly record struct KodaPlace(double X, double Y, double Waits, bool Hops, bool Home);

/// <summary>Koda goes to the next letter, or the next key, when the step of the one it stands on is done.</summary>
internal static class KodaPath
{
    /// <summary>How long a hop takes.</summary>
    internal const double HopMs = 240;

    /// <summary>How long a landing takes to settle.</summary>
    internal const double LandMs = 100;

    private const double Top = 28, Floor = 142, High = 40;
    private static readonly double[] Letters = [64, 178, 280, 357, 457, 532];

    /// <summary>When Koda has landed next to the word.</summary>
    /// <param name="ends">When the steps end.</param>
    /// <returns>The time in milliseconds.</returns>
    internal static double LandsAt(IReadOnlyList<double> ends)
    {
        double at = double.NegativeInfinity;
        foreach (double end in ends) at = Math.Max(at, end) + HopMs;
        return at + LandMs;
    }

    /// <summary>Where Koda is on the letters.</summary>
    /// <param name="now">The time in milliseconds.</param>
    /// <param name="from">When it came to stand on the A.</param>
    /// <param name="ends">When each step ends, or null while it runs.</param>
    /// <param name="still">Whether nothing moves.</param>
    /// <returns>The place.</returns>
    internal static KodaPlace OnLetters(double now, double from, IReadOnlyList<double?> ends, bool still) =>
        On(now, from, ends, still, Letters, Top, Floor, High);

    /// <summary>Where Koda is on five keys.</summary>
    /// <param name="now">The time in milliseconds.</param>
    /// <param name="from">When it came to stand on the first key.</param>
    /// <param name="ends">When each step ends, or null while it runs.</param>
    /// <returns>The place: X is the number of the key, with a part of it during a hop; Y is how high it is.</returns>
    internal static KodaPlace OnKeys(double now, double from, IReadOnlyList<double?> ends) => On(now, from, [.. ends.Take(4)], false, [0, 1, 2, 3, 4], 0, 0, 34);

    private static KodaPlace On(double now, double from, IReadOnlyList<double?> ends, bool still, double[] places, double top, double floor, double high)
    {
        double stood = from;
        for (int i = 0; i < ends.Count; i++)
        {
            double goes = ends[i] is { } end ? Math.Max(stood, end) : double.PositiveInfinity;
            if (now < goes) return new(places[i], top, now - stood, false, false);
            double hop = still ? 0 : HopMs, part = still ? 1 : (now - goes) / hop;
            if (part < 1)
            {
                double fall = i == ends.Count - 1 ? (floor - top) * part : 0;
                return new(places[i] + ((places[i + 1] - places[i]) * part), top + fall - (Math.Sin(part * Math.PI) * high), 0, true, false);
            }

            stood = goes + hop;
        }

        return new(places[^1], floor, now - stood, false, true);
    }
}
