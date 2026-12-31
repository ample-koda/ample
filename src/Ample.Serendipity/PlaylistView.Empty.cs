using System.Windows;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>
/// The bars of a clip in which no note begins, because what gives its notes has no clip there (<see cref="PlaylistClip.Silent"/>). Their fill is faded and they have no notes. The head and
/// the edge of the clip go on over them, so it stays one clip, and the rest of it keeps its colour, so it is not a clip that is off.
/// </summary>
public sealed partial class PlaylistView
{
    private static readonly Brush EmptyVeil = Frozen(StudioTheme.Argb(0xB8, 0x1E, 0x1E, 0x1E));

    // the empty bars of a clip where it is drawn: they go along with a clip that is moved
    private IEnumerable<(double Start, double Length, PlaylistSilence Of)> EmptyBars(PlaylistClip clip)
    {
        if (clip.Silent.Count == 0 || SilenceOf(clip) is not null) yield break;   // a clip without any note says so itself
        (double at, double length) = Placement(clip);
        double moved = dragging is { Mode: DragMode.Move, Copy: false } d && d.Block == clip.Block && d.Index == clip.Index ? at - clip.Start : 0;
        foreach (PlaylistSilence silence in clip.Silent)
        {
            double start = Math.Max(at, silence.At + moved), end = Math.Min(at + length, silence.At + silence.Length + moved);
            if (end > start) yield return (start, end - start, silence);
        }
    }

    // where they are on the screen: inside the edge of the clip and under its head
    private List<Rect> EmptyPlaces(PlaylistClip clip, Rect box)
    {
        List<Rect> places = [];
        double top = Math.Min(box.Top + (StudioMaterials.On ? StudioSizes.ClipHead : 4), box.Bottom - 4);
        foreach ((double start, double length, _) in EmptyBars(clip))
        {
            double left = Math.Max(box.Left + 1.5, BarX(start - 1)), right = Math.Min(box.Right - 1.5, BarX(start - 1 + length));
            if (right > left) places.Add(new Rect(left, top, right - left, box.Bottom - 1.5 - top));
        }

        return places;
    }

    // the part of a clip that has notes
    private static CombinedGeometry WithNotes(Rect box, List<Rect> empty)
    {
        GeometryGroup without = new();
        foreach (Rect place in empty) without.Children.Add(new RectangleGeometry(place));
        return new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(box), without);
    }

    /// <summary>Gets what the tooltip says over the empty bars of a clip, or null elsewhere.</summary>
    /// <param name="at">The place of the mouse.</param>
    /// <returns>The text, or null.</returns>
    internal string? EmptyTip(Point at)
    {
        if (ClipAt(at) is not { } hit) return null;
        double bar = BarAt(at.X) + 1;
        foreach ((double start, double length, PlaylistSilence silence) in EmptyBars(hit.Clip))
        {
            if (bar >= start && bar < start + length) return $"No notes: {string.Join(", ", silence.By)} {(silence.By.Count == 1 ? "has" : "have")} no clip here";
        }

        return null;
    }
}
