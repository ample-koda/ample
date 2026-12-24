using Ample.Language;

namespace Ample.Serendipity;

/// <summary>Where a knob stood at a place of the song while it was recorded.</summary>
/// <param name="Bar">The place, 1 is the start of the song.</param>
/// <param name="Value">What the knob showed, in the unit of the parameter.</param>
public readonly record struct KnobMove(double Bar, double Value);

/// <summary>
/// The movement of a knob during a recording, made into the points of one <c>auto(...)</c> curve (issue 68; the design is plan/nectar/handover/knob-curves.md). Twin of
/// <c>web/lib/knob-curve.mjs</c>; the shared cases are spec-tests/twins/knob-curve.json. Pure.
/// </summary>
public static class KnobCurve
{
    /// <summary>How far the drawn line may be from what was played, as a part of the range of the knob.</summary>
    public const double Tolerance = 0.005;

    /// <summary>The most points of a bar: more makes the text of the song unreadable, so the tolerance grows until it fits.</summary>
    public const int PerBar = 8;

    private const double Rest = 0.05, Step = 0.01;   // bars: a knob that rested longer than Rest stays where it was until Step before it moves again

    /// <summary>The moves of the last lap of a loop in which the knob was turned: a place before the one ahead of it starts a new lap.</summary>
    /// <param name="moves">The moves in the order they came.</param>
    /// <returns>The moves of that lap.</returns>
    public static IReadOnlyList<KnobMove> LastLap(IReadOnlyList<KnobMove> moves)
    {
        ArgumentNullException.ThrowIfNull(moves);
        int from = 0;
        for (int i = 1; i < moves.Count; i++)
        {
            if (moves[i].Bar < moves[i - 1].Bar - 1e-6) from = i;
        }

        return [.. moves.Skip(from)];
    }

    /// <summary>The points of what was turned.</summary>
    /// <param name="moves">The moves in the order they came.</param>
    /// <param name="range">The range of the parameter.</param>
    /// <returns>The points.</returns>
    public static IReadOnlyList<AutoPoint> Movement(IReadOnlyList<KnobMove> moves, AutoRange range) => Thin(Played(LastLap(moves)), range);

    /// <summary>The fewest points that follow a movement: values inside the range, at most <see cref="PerBar"/> to a bar.</summary>
    /// <param name="points">The movement, in order of place.</param>
    /// <param name="range">The range.</param>
    /// <returns>The points.</returns>
    public static IReadOnlyList<AutoPoint> Thin(IReadOnlyList<KnobMove> points, AutoRange range)
    {
        ArgumentNullException.ThrowIfNull(points);
        ArgumentNullException.ThrowIfNull(range);
        if (points.Count == 0) return [];
        int most = Math.Max(2, (int)Math.Ceiling(points[^1].Bar - points[0].Bar) * PerBar);
        double tolerance = Tolerance;
        List<KnobMove> kept = Needed(points, range, tolerance);
        while (kept.Count > most && tolerance < 1)
        {
            tolerance *= 1.5;
            kept = Needed(points, range, tolerance);
        }

        return [.. kept.Select(p => new AutoPoint(p.Bar, AutomationModel.Rounded(p.Value, range)))];
    }

    /// <summary>A curve with a movement in it: only the stretch from its first to its last point changes.</summary>
    /// <param name="had">The points of the curve that was there, or null.</param>
    /// <param name="points">The movement (<see cref="Movement"/>).</param>
    /// <param name="range">The range.</param>
    /// <returns>The points of the new curve.</returns>
    public static IReadOnlyList<AutoPoint> Spliced(IReadOnlyList<AutoPoint>? had, IReadOnlyList<AutoPoint> points, AutoRange range)
    {
        ArgumentNullException.ThrowIfNull(points);
        ArgumentNullException.ThrowIfNull(range);
        if (points.Count == 0) return had ?? [];
        if (had is not { Count: > 0 }) return points;
        List<AutoPoint> list = [.. had.OrderBy(p => p.Bar)], result = [];
        double from = points[0].Bar, to = points[^1].Bar;
        double At(double bar) => WebRounding.HalfUp(AutomationModel.ValueAt(list, bar) ?? 0, range.Decimals);   // the old curve, as close as a point can hold
        for (int i = 0; i < list.Count && list[i].Bar < from; i++)
        {
            bool cut = i + 1 < list.Count && list[i + 1].Bar >= from;
            if (cut && list[i].Shape.Length > 0) result.AddRange(Cut(list, i, range, bar => bar < from));   // a shape in the segment the movement begins in is written out as far as it was heard
            else result.Add(cut ? list[i] with { Shape = string.Empty } : list[i]);
        }

        double lastBar = result.Count > 0 ? result[^1].Bar : 1;
        if (from - Step > lastBar) result.Add(new AutoPoint(Place(from - Step), At(from - Step)));
        else if (result.Count > 0) result[^1] = result[^1] with { Shape = string.Empty };
        result.AddRange(points);
        int next = list.FindIndex(p => p.Bar > to);
        if (next < 0 || list[next].Bar > to + Step) result.Add(new AutoPoint(Place(to + Step), At(to + Step)));
        if (next > 0 && list[next - 1].Shape.Length > 0) result.AddRange(Cut(list, next - 1, range, bar => bar > to + Step && bar < list[next].Bar));
        if (next >= 0) result.AddRange(list.Skip(next));
        return result;
    }

    // the points a shaped segment is written out as, those that a rule keeps, thinned
    private static IReadOnlyList<AutoPoint> Cut(IReadOnlyList<AutoPoint> list, int segment, AutoRange range, Func<double, bool> wanted) =>
        Thin([.. AutomationModel.SegmentPath(list, segment).Where(p => wanted(p.Bar)).Select(p => new KnobMove(Place(p.Bar), p.Value))], range);

    // the moves with one value per place, and the rests written out: between two movements the knob stood still, a straight line would have moved it
    private static List<KnobMove> Played(IReadOnlyList<KnobMove> moves)
    {
        List<KnobMove> at = [];
        foreach (KnobMove move in moves)
        {
            double here = Place(Math.Max(1, move.Bar));
            if (at.Count > 0 && at[^1].Bar == here)
            {
                at[^1] = move with { Bar = here };
                continue;
            }

            if (at.Count > 0 && here - at[^1].Bar > Rest) at.Add(new KnobMove(Place(here - Step), at[^1].Value));
            at.Add(move with { Bar = here });
        }

        return at;
    }

    // the points that are needed so that the straight lines between them stay inside the tolerance (Ramer, Douglas and Peucker), without recursion
    private static List<KnobMove> Needed(IReadOnlyList<KnobMove> points, AutoRange range, double tolerance)
    {
        if (points.Count <= 2) return [.. points];
        SortedSet<int> keep = [0, points.Count - 1];
        Stack<(int A, int B)> todo = new([(0, points.Count - 1)]);
        while (todo.TryPop(out (int A, int B) s))
        {
            (KnobMove a, KnobMove b) = (points[s.A], points[s.B]);
            double worst = tolerance;
            int at = -1;
            for (int i = s.A + 1; i < s.B; i++)
            {
                double part = (points[i].Bar - a.Bar) / (b.Bar - a.Bar);
                double away = Math.Abs(AutomationModel.PartOfValue(range, a.Value + ((b.Value - a.Value) * part)) - AutomationModel.PartOfValue(range, points[i].Value));
                if (away > worst)
                {
                    worst = away;
                    at = i;
                }
            }

            if (at < 0) continue;
            keep.Add(at);
            todo.Push((s.A, at));
            todo.Push((at, s.B));
        }

        return [.. keep.Select(i => points[i])];
    }

    private static double Place(double bar) => Math.Floor((bar * 10000) + 0.5) / 10000;
}
