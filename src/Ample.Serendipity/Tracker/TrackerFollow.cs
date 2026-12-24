using Ample.Tracker;

namespace Ample.Serendipity.Tracker;

/// <summary>Which row is heard, from the rows of <c>TrackerTimeline</c> and a frame of the block. The twin of <c>web/lib/tracker-host/follow.mjs</c>.</summary>
public static class TrackerFollow
{
    /// <summary>The number of the row that is heard at a frame.</summary>
    /// <param name="rows">The rows, by frame.</param>
    /// <param name="frame">The frame since the block began.</param>
    /// <returns>The index, or -1 before the first row.</returns>
    public static int IndexAt(IReadOnlyList<TrackerRowTime> rows, long frame)
    {
        ArgumentNullException.ThrowIfNull(rows);
        int low = 0, high = rows.Count;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (rows[middle].Frame <= frame) low = middle + 1;
            else high = middle;
        }

        return low - 1;
    }

    /// <summary>How long a row lasts; the last one as its speed and tempo say.</summary>
    /// <param name="rows">The rows.</param>
    /// <param name="index">The row.</param>
    /// <param name="rate">Frames per second.</param>
    /// <returns>The frames.</returns>
    public static long LengthOf(IReadOnlyList<TrackerRowTime> rows, int index, int rate)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (index + 1 < rows.Count) return rows[index + 1].Frame - rows[index].Frame;
        TrackerRowTime row = rows[index];
        return row.TempoTenThousandths <= 0 ? 0 : (long)rate * 25000 / row.TempoTenThousandths * row.Speed;
    }

    /// <summary>The ticks that have gone by since the row began.</summary>
    /// <param name="rows">The rows.</param>
    /// <param name="index">The row that is heard.</param>
    /// <param name="frame">The frame.</param>
    /// <param name="rate">Frames per second.</param>
    /// <returns>0 to one less than the speed.</returns>
    public static int TicksLate(IReadOnlyList<TrackerRowTime> rows, int index, long frame, int rate)
    {
        long length = LengthOf(rows, index, rate);
        int speed = Math.Max(1, rows[index].Speed);
        return length <= 0 ? 0 : (int)Math.Clamp((frame - rows[index].Frame) * speed / length, 0, speed - 1);
    }

    /// <summary>The first time that a place of the order list is heard.</summary>
    /// <param name="rows">The rows.</param>
    /// <param name="order">The order.</param>
    /// <param name="row">The row of its pattern.</param>
    /// <returns>The frame, or -1 when the song never comes there.</returns>
    public static long FrameOf(IReadOnlyList<TrackerRowTime> rows, int order, int row)
    {
        ArgumentNullException.ThrowIfNull(rows);
        foreach (TrackerRowTime time in rows) if (time.Order == order && time.Row == row) return time.Frame;
        return -1;
    }

    /// <summary>When a cell of a pattern is heard next: at once, at the next pass, or not any more.</summary>
    /// <param name="rows">The rows.</param>
    /// <param name="frame">What is heard now.</param>
    /// <param name="pattern">The pattern.</param>
    /// <param name="row">The row.</param>
    /// <returns>The frame, or -1.</returns>
    public static long NextFrame(IReadOnlyList<TrackerRowTime> rows, long frame, int pattern, int row)
    {
        for (int i = Math.Max(0, IndexAt(rows, frame) + 1); i < rows.Count; i++) if (rows[i].Pattern == pattern && rows[i].Row == row) return rows[i].Frame;
        return -1;
    }
}
