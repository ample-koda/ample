using System.Globalization;

namespace Ample.Stairway.Performance;

/// <summary>What a pad is doing, as the screen shows it (PF1).</summary>
public enum PadKind
{
    /// <summary>It can be launched.</summary>
    Idle,

    /// <summary>It is heard: filled, with a glow and a lap ring.</summary>
    Playing,

    /// <summary>It comes in on a frame that has not been heard: a dashed outline and a countdown in bars.</summary>
    Queued,

    /// <summary>Its sound is not made yet, or a part of it plays silent until its take lands.</summary>
    Render,

    /// <summary>It cannot play (its sound could not be made).</summary>
    Cannot,
}

/// <summary>What a pad says: the state, the badge (the truth of Fuse and Pulse), the lap and the countdown. A pure value, so it is tested without a window.</summary>
/// <param name="Kind">What the pad is doing.</param>
/// <param name="Badge">The badge: <c>LIVE</c> (a live branch), <c>TAKE</c> (a built take), <c>RENDER</c> (waits for its sound), or empty.</param>
/// <param name="Lap">The part of the clip that has played, 0 to 1, or 0 when it does not play.</param>
/// <param name="LapNumber">Which lap of the clip it is on (1 for the first), or 0.</param>
/// <param name="BarsToGo">The bars until it comes in (a queued pad), or 0.</param>
/// <param name="Detail">One line under the caption: <c>lap 3/4</c>, <c>next bar</c>, <c>RENDER</c>, or the reason it cannot play.</param>
public sealed record PadView(PadKind Kind, string Badge, double Lap, int LapNumber, int BarsToGo, string Detail)
{
    /// <summary>Gets the view of a pad that is idle.</summary>
    public static PadView Idle { get; } = new(PadKind.Idle, string.Empty, 0, 0, 0, string.Empty);
}

/// <summary>The pad state of a set: one function that turns what the engine and the set know into what the pad shows.</summary>
public static class PadViews
{
    /// <summary>The view of a pad.</summary>
    /// <param name="status">What the launch model says.</param>
    /// <param name="whyNot">Why the clip cannot play, or null.</param>
    /// <param name="ready">Whether its sound is made.</param>
    /// <param name="waits">Whether a part of it plays silent until its take lands.</param>
    /// <param name="live">Whether its sound is a live branch (Pulse) rather than a take.</param>
    /// <param name="frame">The frame of the set that is heard now.</param>
    /// <param name="startedAt">The frame the clip started on, when it plays.</param>
    /// <param name="queuedAt">The frame it comes in on, when it is queued.</param>
    /// <param name="length">The frames of one lap of the clip (0 when it has no length).</param>
    /// <param name="framesPerBar">The frames of one bar.</param>
    /// <returns>The view.</returns>
    public static PadView Of(
        ClipStatus status, string? whyNot, bool ready, bool waits, bool live, long frame, long? startedAt, long? queuedAt, long length, long framesPerBar)
    {
        if (whyNot is not null) return new PadView(PadKind.Cannot, string.Empty, 0, 0, 0, whyNot);
        if (!ready || status == ClipStatus.Pending) return new PadView(PadKind.Render, "RENDER", 0, 0, 0, "RENDER");
        string badge = waits ? "RENDER" : live ? "LIVE" : "TAKE";
        switch (status)
        {
            case ClipStatus.Queued:
                int bars = queuedAt is { } at && framesPerBar > 0 ? (int)Math.Max(1, (at - frame + framesPerBar - 1) / framesPerBar) : 1;
                return new PadView(PadKind.Queued, badge, 0, 0, bars, bars == 1 ? "next bar" : $"in {bars.ToString(CultureInfo.InvariantCulture)} bars");
            case ClipStatus.Playing:
                if (length <= 0 || startedAt is not { } start) return new PadView(PadKind.Playing, badge, 0, 1, 0, "playing");
                long played = Math.Max(0, frame - start);
                int lap = (int)(played / length) + 1;
                double fraction = (played % length) / (double)length;
                int quarters = (int)Math.Floor(fraction * 4);
                return new PadView(PadKind.Playing, badge, fraction, lap, 0, $"lap {(quarters + 1).ToString(CultureInfo.InvariantCulture)}/4");
            default:
                return new PadView(PadKind.Idle, badge, 0, 0, 0, string.Empty);
        }
    }
}

/// <summary>The clock of a set as the transport strip shows it: bar and beat, the beat dots, the beat of the bar (PF3).</summary>
public static class PerformanceClock
{
    /// <summary>The bar and the beat of a frame, both counted from 1.</summary>
    /// <param name="frame">The frame of the set.</param>
    /// <param name="grid">The grid (the frames of a bar and the beats of a bar).</param>
    /// <returns>The bar and the beat.</returns>
    public static (int Bar, int Beat) BarBeat(long frame, LaunchGrid grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        double beats = grid.BeatOf(Math.Max(0, frame));
        int perBar = Math.Max(1, (int)Math.Ceiling(grid.BeatsPerBar));
        int whole = (int)Math.Floor(beats + 1e-9);
        return ((whole / perBar) + 1, (whole % perBar) + 1);
    }

    /// <summary>The clock as text: <c>17.3</c>.</summary>
    /// <param name="frame">The frame.</param>
    /// <param name="grid">The grid.</param>
    /// <returns>The text.</returns>
    public static string Text(long frame, LaunchGrid grid)
    {
        (int bar, int beat) = BarBeat(frame, grid);
        return bar.ToString(CultureInfo.InvariantCulture) + "." + beat.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>The beats of a bar as dots: the one that sounds now is lit (the downbeat in pink, the others in cyan).</summary>
    /// <param name="frame">The frame.</param>
    /// <param name="grid">The grid.</param>
    /// <returns>One flag per beat of the bar; true for the beat that is on.</returns>
    public static IReadOnlyList<bool> Dots(long frame, LaunchGrid grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        int perBar = Math.Max(1, (int)Math.Ceiling(grid.BeatsPerBar));
        int on = BarBeat(frame, grid).Beat;
        return [.. Enumerable.Range(1, perBar).Select(b => b == on)];
    }

    /// <summary>The bars until a frame, counted up (a frame in the bar that is heard is 0 bars to go only when it is the next bar line; one bar later is 1).</summary>
    /// <param name="now">The frame that is heard.</param>
    /// <param name="at">The frame that comes.</param>
    /// <param name="grid">The grid.</param>
    /// <returns>The whole bars still to go (at least 0).</returns>
    public static int BarsToGo(long now, long at, LaunchGrid grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        if (at <= now) return 0;
        return (int)((at - now + grid.FramesPerBar - 1) / grid.FramesPerBar);
    }

    /// <summary>The master level in dB of a peak (a number of the engine integers, 32768 is full scale); at most 0 and at least -60.</summary>
    /// <param name="peak">The peak.</param>
    /// <returns>The level.</returns>
    public static double Db(int peak) => peak <= 0 ? -60 : Math.Clamp(20 * Math.Log10(peak / 32768.0), -60, 0);

    /// <summary>The share of a meter bar that is lit for a level (0 for -60 dB, 1 for 0 dB).</summary>
    /// <param name="db">The level.</param>
    /// <returns>0 to 1.</returns>
    public static double Fill(double db) => Math.Clamp((db + 60) / 60, 0, 1);
}
