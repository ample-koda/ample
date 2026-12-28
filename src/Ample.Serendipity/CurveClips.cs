using Ample.Language;

namespace Ample.Serendipity;

/// <summary>The stretch of a curve that a clip on the tracks shows.</summary>
/// <param name="Parameter">The parameter that follows the curve (<c>cutoff</c>, <c>filter1.cutoff</c>).</param>
/// <param name="First">Its first point.</param>
/// <param name="Last">Its last point.</param>
/// <param name="Curve">All points of the curve, as the song writes them.</param>
/// <param name="Range">The range of the values.</param>
/// <param name="Shift">How many bars the first bar of the curve lies after bar 1 of the song.</param>
internal sealed record CurvePart(string Parameter, int First, int Last, string Curve, AutoRange Range, double Shift);

/// <summary>
/// A curve of a parameter as clips on the tracks: a clip for each stretch in which the value moves, nothing where it stands still. The song has one curve
/// (<c>auto(...)</c>); a clip that is moved, copied or deleted changes its points. Pure, without WPF.
/// </summary>
internal static class CurveClips
{
    private const double Close = 1, Gap = 0.001;

    /// <summary>The name a curve has in the view block, for its track.</summary>
    /// <param name="block">The block.</param>
    /// <param name="parameter">The parameter.</param>
    /// <returns>The name (<c>bass.cutoff</c>).</returns>
    public static string Key(string block, string parameter) => block + "." + parameter;

    /// <summary>The clips of all curves of a song, each curve on one track: its own, or one without other clips.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="view">Its view block.</param>
    /// <param name="others">The clips that are there already.</param>
    /// <returns>The clips.</returns>
    public static IReadOnlyList<TrackClip> Of(AmpleDocument doc, SpecData spec, ViewData view, IReadOnlyList<TrackClip> others)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(others);
        List<PlaylistDetail> curves = [];
        foreach (BlockNode node in doc.Blocks)
        {
            BlockNode seen = CurveCalls.Seen(node, doc);
            if (!seen.Parameters.Concat(seen.Sections.SelectMany(s => s.Parameters)).Any(p => AutomationModel.IsAutomation(p.Value))) continue;
            curves.AddRange(PlaylistDetailRows.For(doc, node.Name, null, null, spec).Where(d => d.Kind == PlaylistDetailKind.Curve));
        }

        HashSet<int> used = [.. others.Select(c => c.Track), .. view.Places.Select(p => p.Track),
            .. view.Tracks.Keys.Select(k => int.Parse(k, System.Globalization.CultureInfo.InvariantCulture))];
        int next = others.Select(c => c.Track).DefaultIfEmpty(0).Max() + 1;
        List<TrackClip> clips = [];
        foreach (PlaylistDetail curve in curves)
        {
            string key = Key(curve.Block, curve.Parameter);
            int track = ViewTracks.TrackOf(view.Places, key, 1) ?? 0;
            if (track == 0)
            {
                while (next < ViewTracks.Last && used.Contains(next)) next++;
                track = next;
                used.Add(track);
            }

            double shift = curve.Start - 1 + curve.Late;
            string text = AutomationModel.Format(curve.Points);
            clips.AddRange(Pieces(curve.Points).Select((p, i) => new TrackClip(track, curve.Block, i, curve.Block, p.At + shift, p.Span, curve.Label)
            {
                Curve = new CurvePart(curve.Parameter, p.First, p.Last, text, curve.Range!, shift),
                Fine = true,
                Origin = curve.Start,
            }));
        }

        return clips;
    }

    /// <summary>The stretches of a curve in which the value moves. A value that is set once at the start is no stretch, unless there is nothing else.</summary>
    /// <param name="points">The points.</param>
    /// <returns>The first and the last point of each, its first bar and its length.</returns>
    public static IReadOnlyList<(int First, int Last, double At, double Span)> Pieces(IReadOnlyList<AutoPoint> points)
    {
        ArgumentNullException.ThrowIfNull(points);
        if (points.Count == 0) return [];
        if (points.All(p => p.Value == points[0].Value)) return [(0, points.Count - 1, points[0].Bar, Math.Max(Close, points[^1].Bar - points[0].Bar))];
        List<(int First, int Last)> found = [];
        int first = 0;
        for (int i = 1; i <= points.Count; i++)
        {
            if (i < points.Count && !Still(points, i)) continue;
            found.Add((first, i - 1));
            first = i;
        }

        if (found.Count > 1 && found[0].First == found[0].Last) found.RemoveAt(0);
        return [.. found.Select(f => (f.First, f.Last, points[f.First].Bar, Math.Max(points[f.Last].Bar - points[f.First].Bar, Room(points, f.Last))))];
    }

    /// <summary>Moves or stretches a clip: its points go to the new bars, the others stay.</summary>
    /// <param name="points">All points.</param>
    /// <param name="first">The first point of the clip.</param>
    /// <param name="last">The last one.</param>
    /// <param name="by">How many bars it goes to the right.</param>
    /// <param name="size">How much longer it gets: 1 is as long as it was.</param>
    /// <returns>The points, or null when there is another clip in the way.</returns>
    public static IReadOnlyList<AutoPoint>? Moved(IReadOnlyList<AutoPoint> points, int first, int last, double by, double size = 1)
    {
        ArgumentNullException.ThrowIfNull(points);
        double from = points[first].Bar;
        List<AutoPoint> next = [.. points.Select((p, i) => i < first || i > last ? p : p with { Bar = Math.Round(from + by + ((p.Bar - from) * size), 3) })];
        if (next[first].Bar < 1 || (first > 0 && next[first].Bar < next[first - 1].Bar + Gap)) return null;
        if (last + 1 < next.Count && next[last].Bar > next[last + 1].Bar - Gap) return null;
        for (int i = first + 1; i <= last; i++) if (next[i].Bar < next[i - 1].Bar + Gap) return null;
        // what stood still before the clip still does
        if (first > 0 && points[first - 1].Value == points[first].Value) return next;
        return first > 0 && Still(points, first) ? WithHold(next, first - 1) : next;
    }

    /// <summary>Puts a clip in another place too; what is there goes.</summary>
    /// <param name="points">All points.</param>
    /// <param name="first">The first point of the clip.</param>
    /// <param name="last">The last one.</param>
    /// <param name="at">The bar of the copy, on the bars of the curve.</param>
    /// <returns>The points.</returns>
    public static IReadOnlyList<AutoPoint> Copied(IReadOnlyList<AutoPoint> points, int first, int last, double at)
    {
        ArgumentNullException.ThrowIfNull(points);
        double end = at + points[last].Bar - points[first].Bar;
        List<AutoPoint> next = [.. points.Where(p => p.Bar < at - Gap)];
        if (next.Count > 0 && next[^1].Value != points[first].Value) next = [.. WithHold(next, next.Count - 1)];
        next.AddRange(points.Skip(first).Take(last - first + 1).Select(p => p with { Bar = Math.Round(p.Bar - points[first].Bar + at, 3) }));
        next = [.. WithHold(next, next.Count - 1)];
        next.AddRange(points.Where(p => p.Bar > end + Gap));
        return next;
    }

    /// <summary>Takes a clip away: the value before it holds until the next one.</summary>
    /// <param name="points">All points.</param>
    /// <param name="first">The first point of the clip.</param>
    /// <param name="last">The last one.</param>
    /// <returns>The points, or null when nothing would be left.</returns>
    public static IReadOnlyList<AutoPoint>? Without(IReadOnlyList<AutoPoint> points, int first, int last)
    {
        ArgumentNullException.ThrowIfNull(points);
        List<AutoPoint> left = [.. points.Where((_, i) => i < first || i > last)];
        if (left.Count == 0) return null;
        return first > 0 && last + 1 < points.Count ? WithHold(left, first - 1) : left;
    }

    // the stretch before a point stands still and is long enough to part two clips
    private static bool Still(IReadOnlyList<AutoPoint> points, int i) =>
        points[i].Bar - points[i - 1].Bar >= Close && (points[i].Value == points[i - 1].Value || points[i - 1].Shape == "hold");

    // a value that is only set is drawn for a bar, or up to the next clip
    private static double Room(IReadOnlyList<AutoPoint> points, int last) => last + 1 < points.Count ? Math.Min(Close, points[last + 1].Bar - points[last].Bar) : Close;

    private static IReadOnlyList<AutoPoint> WithHold(IReadOnlyList<AutoPoint> points, int index) => [.. points.Select((p, i) => i == index ? p with { Shape = "hold" } : p)];
}
