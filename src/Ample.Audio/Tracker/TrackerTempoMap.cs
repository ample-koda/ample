using System.Collections.Immutable;
using Ample.Language;
using Ample.Tracker;

namespace Ample.Audio.Tracker;

/// <summary>
/// The later tempos of the song for a tracker with <c>tempo song</c>. The module begins at the tempo of the bar where the block starts, and these points say where each place
/// of that steady time is played: a point at every bar line up to the last change (many in a bar whose tempo moves), and the last tempo after it.
/// </summary>
internal static class TrackerTempoMap
{
    private const int StepsInARamp = 128;

    /// <summary>The points of a clock.</summary>
    /// <param name="song">The clock of the song from the first bar of the block, or null.</param>
    /// <returns>The points; none when the tempo stays what it is where the block starts.</returns>
    public static ImmutableArray<TrackerTempoPoint> Of(SongClock? song)
    {
        if (song is null || song.SteadyFrom <= 0) return [];
        double quarter = song.FramesPerQuarterAt(0);
        ImmutableArray<TrackerTempoPoint>.Builder points = ImmutableArray.CreateBuilder<TrackerTempoPoint>();
        points.Add(new TrackerTempoPoint(0, 0));
        void Add(long frame)
        {
            TrackerTempoPoint next = new((long)Math.Round(song.QuartersAt(frame) * quarter), frame);
            if (next.Steady > points[^1].Steady && next.Frame > points[^1].Frame) points.Add(next);
        }

        long start = 0;
        for (int bar = 1; start < song.SteadyFrom; bar++)
        {
            long end = song.BarStart(bar + 1), middle = (start + end) / 2;
            double half = (song.QuartersAt(start) + song.QuartersAt(end)) / 2;
            bool moves = Math.Abs(song.QuartersAt(middle) - half) * quarter > 0.6;   // more than the half frame of a bar with an odd length
            for (int i = 1; moves && i < StepsInARamp; i++) Add(start + ((end - start) * i / StepsInARamp));
            Add(end);
            start = end;
        }

        // the last tempo goes on: a stretch long enough that its slope is exact over hours, and not longer than the core takes
        double slowest = Math.Max(1, song.FramesPerQuarterAt(start) / quarter);
        Add(start + (long)Math.Min(1 << 24, (1 << 26) * Math.Min(1, 1 / slowest)));
        return points.ToImmutable();
    }

    /// <summary>The notes of the first placement at another place of the song: every one keeps its beat.</summary>
    /// <param name="notes">The notes, in frames of the first placement.</param>
    /// <param name="from">The clock of the first placement.</param>
    /// <param name="to">The clock of the other one.</param>
    /// <returns>The notes, in frames of the other one.</returns>
    public static ImmutableArray<TrackerOutsideNote> Moved(ImmutableArray<TrackerOutsideNote> notes, SongClock from, SongClock to)
    {
        if (notes.IsDefaultOrEmpty) return notes;
        (ImmutableArray<TrackerTempoPoint> a, ImmutableArray<TrackerTempoPoint> b) = (Of(from), Of(to));
        double tempo = to.FramesPerQuarterAt(0) / from.FramesPerQuarterAt(0);
        // places that fall on one frame keep the order the core asks for: a release before a note
        return [.. notes.Select(n => n with { Frame = At(b, Steady(a, n.Frame) * tempo) }).OrderBy(n => n.Frame).ThenBy(n => n.Channel).ThenBy(n => n.Off ? 0 : 1)];

        static double Steady(ImmutableArray<TrackerTempoPoint> points, long frame) =>
            Between(points, frame, static p => p.Frame, static p => p.Steady);
        static long At(ImmutableArray<TrackerTempoPoint> points, double steady) =>
            (long)Math.Round(Between(points, steady, static p => p.Steady, static p => p.Frame));
    }

    /// <summary>How far the notes of the first placement are needed when each placement begins the module again: as many beats as the one with the most has.</summary>
    /// <param name="song">The clock of the song from the first placement.</param>
    /// <param name="places">The placements.</param>
    /// <returns>The frames, on the time of the first placement.</returns>
    public static long Reach(SongClock? song, TrackerPlaces places)
    {
        if (song is null || song.SteadyFrom <= 0 || places.Parts.Count < 2) return places.Longest;
        double quarters = places.Parts.Max(p => song.QuartersAt(p.End) - song.QuartersAt(p.Start));
        return (long)Math.Ceiling(Between(Of(song), quarters * song.FramesPerQuarterAt(0), static p => p.Steady, static p => p.Frame));
    }

    // a place of one of the two times in the other; behind the last point its slope goes on
    private static double Between(ImmutableArray<TrackerTempoPoint> points, double at, Func<TrackerTempoPoint, long> x, Func<TrackerTempoPoint, long> y)
    {
        if (points.IsEmpty) return at;
        int low = 0, high = points.Length - 2;
        while (low < high)
        {
            int middle = (low + high + 1) / 2;
            if (x(points[middle]) <= at) low = middle;
            else high = middle - 1;
        }

        (TrackerTempoPoint a, TrackerTempoPoint b) = (points[low], points[low + 1]);
        return y(a) + ((at - x(a)) * (y(b) - y(a)) / (x(b) - x(a)));
    }

    /// <summary>The map as a player reads it that begins later.</summary>
    /// <param name="points">The points.</param>
    /// <param name="frame">The frame where it begins.</param>
    /// <returns>The points from there.</returns>
    public static ImmutableArray<TrackerTempoPoint> From(ImmutableArray<TrackerTempoPoint> points, long frame)
    {
        if (points.IsDefaultOrEmpty || frame <= 0) return points;
        int low = 0;
        while (low < points.Length - 2 && points[low + 1].Frame <= frame) low++;
        (TrackerTempoPoint a, TrackerTempoPoint b) = (points[low], points[low + 1]);
        long steady = a.Steady + (long)Math.Round((frame - a.Frame) * (double)(b.Steady - a.Steady) / (b.Frame - a.Frame));
        // the first point must not lie after the start: past the last one it stays far enough before it by itself
        return [.. points.Skip(low).Select(p => new TrackerTempoPoint(p.Steady - steady, p.Frame - frame))];
    }
}
