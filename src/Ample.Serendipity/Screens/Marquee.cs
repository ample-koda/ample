namespace Ample.Serendipity.Screens;

/// <summary>
/// The way of a text that is too wide for its place: it stands still at its start, goes left until its end is seen, stands still, and goes back. Only the time says
/// where it is, so every screen shows the same and nothing has to run for it. The twin of web/lib/marquee.mjs.
/// </summary>
public static class Marquee
{
    /// <summary>How long a new text stands still first, in milliseconds.</summary>
    public const int StartMs = 2000;

    /// <summary>How long its end is shown.</summary>
    public const int EndMs = 1000;

    /// <summary>How long its start is shown when it came back.</summary>
    public const int AgainMs = 3000;

    /// <summary>The time of a pixel to the left: 20 pixels a second, one for each frame of a screen (<see cref="FramePump.MostPerSecond"/>), so the steps are even.</summary>
    public const int StepMs = 50;

    /// <summary>The time of a pixel on the way back: 40 pixels a second.</summary>
    public const int BackMs = 25;

    /// <summary>Where the text is.</summary>
    /// <param name="over">The pixels it is too wide.</param>
    /// <param name="elapsed">How long it is shown, in milliseconds.</param>
    /// <returns>The pixels it went to the left, and after how many milliseconds that changes; -1 for never.</returns>
    public static (int Offset, int Next) At(int over, long elapsed)
    {
        if (over <= 0) return (0, -1);
        long t = elapsed - StartMs, there = (long)over * StepMs, back = (long)over * BackMs;
        if (t < 0) return (0, (int)Math.Min(-t, StartMs));
        t %= there + EndMs + back + AgainMs;
        if (t < there) return ((int)(t / StepMs), (int)(StepMs - (t % StepMs)));
        t -= there;
        if (t < EndMs) return (over, (int)(EndMs - t));
        t -= EndMs;
        if (t < back) return (over - (int)(t / BackMs), (int)(BackMs - (t % BackMs)));
        return (0, (int)(AgainMs - (t - back)));
    }

    /// <summary>How long it takes until the whole text was seen once.</summary>
    /// <param name="over">The pixels it is too wide.</param>
    /// <returns>The milliseconds; 0 for a text that fits.</returns>
    public static long FirstPassMs(int over) => over <= 0 ? 0 : StartMs + ((long)over * StepMs) + EndMs;
}
