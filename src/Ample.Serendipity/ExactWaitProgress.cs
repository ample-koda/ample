using System.Globalization;

namespace Ample.Serendipity;

/// <summary>
/// What the waiting window of <c>pulse.mode exact</c> shows. With enough counted work the bar follows it and the time left comes from the recent rate; otherwise the
/// bar fills as if the wait took as long as last time (else 30 s). It never reaches the end before there is sound.
/// </summary>
internal sealed class ExactWaitProgress(TimeSpan? lastTime)
{
    internal const long EnoughToCount = 200;      // block-bars: less is over before a rate says anything
    internal const double Most = 0.95;
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(15), Enough = TimeSpan.FromSeconds(8);
    private readonly TimeSpan expected = lastTime is { TotalSeconds: >= 5 } known ? known : TimeSpan.FromSeconds(30);
    private readonly Queue<(TimeSpan At, long Left)> seen = new();
    private long total;
    private double shown;

    /// <summary>The bar (null: it only moves, with no end) and the line under it.</summary>
    internal (double? Fraction, string Text) Update(TimeSpan waited, long? remaining)
    {
        if (remaining is { } left)
        {
            if (total == 0 && left >= EnoughToCount) total = left;
            if (total > 0)
            {
                total = Math.Max(total, left);
                seen.Enqueue((waited, left));
                while (seen.Count > 2 && waited - seen.Peek().At > Window) seen.Dequeue();
            }
        }

        string sofar = "Waiting " + Said(waited) + ".";
        if (total > 0)
        {
            long now = seen.Last().Left;
            if (now == 0) return (null, "Almost there: making the first bars. " + sofar);
            shown = Math.Max(shown, Most * (total - now) / total);
            (TimeSpan at, long then) = seen.Peek();
            double rate = waited - at >= Enough ? (then - now) / (waited - at).TotalSeconds : 0;
            return (shown, rate > 0 ? "About " + Rounded(TimeSpan.FromSeconds(now / rate)) + " left." : sofar);
        }

        if (waited >= expected) return (null, "This is taking a bit longer. " + sofar);
        shown = Math.Max(shown, Most * (waited / expected));
        return (shown, sofar);
    }

    private static string Said(TimeSpan time) => time.TotalSeconds < 90
        ? string.Create(CultureInfo.InvariantCulture, $"{(int)time.TotalSeconds} seconds")
        : string.Create(CultureInfo.InvariantCulture, $"{(int)time.TotalMinutes} min {time.Seconds} s");

    // coarse on purpose: the rate is not that good
    private static string Rounded(TimeSpan left)
    {
        if (left.TotalSeconds <= 10) return "10 seconds";
        if (left.TotalSeconds <= 90) return string.Create(CultureInfo.InvariantCulture, $"{(int)Math.Ceiling(left.TotalSeconds / 10) * 10} seconds");
        return string.Create(CultureInfo.InvariantCulture, $"{(int)Math.Round(left.TotalMinutes)} minutes");
    }
}
