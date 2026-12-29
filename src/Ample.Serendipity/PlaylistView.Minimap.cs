using System.Windows;
using System.Windows.Media;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The minimap of the Playlist (plan/native-studio-gaps.md L1.4), as the web's: the sections, one thin band for each line and the bars that are shown. It stands at the
/// bottom of the view while the song is wider than the view; a click or a drag moves the view.
/// </summary>
public sealed partial class PlaylistView
{
    private bool minimapDrag;

    // the strip of the minimap, or null while there is nowhere to move to or the view is too small for it
    private Rect? MinimapRect()
    {
        if (StudioMaterials.On) return null;   // the sections stand at the top there, and a scroll bar moves the bars (IBarScroll)
        double width = ActualWidth - HeaderWidth, height = ActualHeight;
        return width >= 120 && height > RulerHeight + 100 && MinimapMath.Shown(width, barWidth, axis.Measures(layout.SongBars), scrollBars)
            ? new Rect(HeaderWidth, height - MinimapMath.Height, width, MinimapMath.Height)
            : null;
    }

    private void DrawMinimap(DrawingContext dc, double w)
    {
        if (MinimapRect() is not { } map) return;
        int bars = Math.Max(1, layout.SongBars);
        double measures = axis.Measures(bars), k = map.Width / measures;
        double At(double bar0) => axis.Measures(bar0) * k;
        dc.PushClip(new RectangleGeometry(map));
        dc.DrawRectangle(Back, null, map);
        for (int i = 0; i < sections.Count; i++)
        {
            SongSection s = sections[i];
            Rect band = new(map.X + At(s.At - 1), map.Y, Math.Max(0, At(s.Last) - At(s.At - 1)), map.Height);
            dc.DrawRectangle(SectionFills[i % SectionFills.Length], null, band);
        }

        double rowHeight = Math.Clamp((map.Height - 4) / Math.Max(1, layout.Lines.Count), 1, 4);
        for (int i = 0; i < layout.Lines.Count && 2 + (i * rowHeight) < map.Height; i++)
        {
            foreach (var clip in layout.Lines[i].Clips)
            {
                Rect band = new(map.X + At(clip.At - 1), map.Y + 2 + (i * rowHeight), Math.Max(1, At(clip.At - 1 + clip.Length) - At(clip.At - 1)), Math.Max(1, rowHeight - 0.5));
                dc.DrawRectangle(Accent, null, band);
            }
        }

        (double left, double size) = MinimapMath.Window(map.Width, barWidth, measures, scrollBars);
        dc.DrawRectangle(null, SelectedPen, new Rect(map.X + left + 0.75, map.Y + 0.75, Math.Max(1, size - 1.5), map.Height - 1.5));
        dc.DrawLine(Divider, new Point(map.X, map.Y + 0.5), new Point(w, map.Y + 0.5));
        dc.Pop();
    }

    private bool MinimapDown(Point at)
    {
        if (MinimapRect() is not { } map || !map.Contains(at)) return false;
        minimapDrag = true;
        CaptureMouse();
        MinimapGo(at);
        return true;
    }

    private bool MinimapDrag(Point at)
    {
        if (minimapDrag) MinimapGo(at);
        return minimapDrag;
    }

    private bool MinimapUp()
    {
        if (!minimapDrag) return false;
        minimapDrag = false;
        ReleaseMouseCapture();
        return true;
    }

    private void MinimapGo(Point at)
    {
        double width = Math.Max(1, ActualWidth - HeaderWidth);
        scrollBars = MinimapMath.ScrollFor(at.X - HeaderWidth, width, barWidth, axis.Measures(Math.Max(1, layout.SongBars)));
        ClampScroll();
        InvalidateVisual();
    }
}
