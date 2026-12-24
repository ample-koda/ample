using System.Windows;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>The layers under the notes (issue 70): the rows of the scale a little lighter, and the notes of other clips in grey. They never change a note and take no edit.</summary>
public sealed partial class PianoRollView
{
    private static readonly Brush ScaleRow = Frozen(new SolidColorBrush(StudioTheme.Argb(0x1F, 0xB0, 0x8C, 0xFF)));   // 12 percent
    private static readonly Brush ScaleDot = Frozen(new SolidColorBrush(StudioTheme.Rgb(0xB0, 0x8C, 0xFF)));
    private static readonly Brush GhostFill = Frozen(new SolidColorBrush(StudioTheme.Argb(0x50, 0x80, 0x80, 0x86)));
    private static readonly Pen GhostPen = Frozen(new Pen(new SolidColorBrush(StudioTheme.Argb(0x90, 0xA8, 0xA8, 0xB0)), 1));

    private IReadOnlyList<GhostNote> ghosts = [];
    private RollScale? scale;

    /// <summary>Raised with a clip when a grey note is double-clicked; true when the first click had drawn a note, which the host takes back.</summary>
    public event Action<string, bool>? GhostOpened;

    /// <summary>Raised when the key for the notes of other clips is pressed (Alt+V).</summary>
    public event Action? GhostsToggled;

    /// <summary>Gets or sets the notes of other clips that are drawn behind these; empty for none.</summary>
    public IReadOnlyList<GhostNote> Ghosts
    {
        get => ghosts;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (ReferenceEquals(ghosts, value) || (ghosts.Count == 0 && value.Count == 0)) return;
            ghosts = value;
            InvalidateVisual();
        }
    }

    /// <summary>Gets or sets the scale whose rows are lighter, or null.</summary>
    public RollScale? Scale
    {
        get => scale;
        set
        {
            if (scale == value) return;
            scale = value;
            InvalidateVisual();
        }
    }

    private void DrawScaleRow(DrawingContext dc, int pitch, double y, double w)
    {
        if (scale?.Has(pitch) == true) dc.DrawRectangle(ScaleRow, null, new Rect(GridLeft, y, Math.Max(0, w - GridLeft), RowHeight));
    }

    private void DrawScaleRoot(DrawingContext dc, int pitch, double y)
    {
        if (scale?.IsRoot(pitch) == true) dc.DrawEllipse(ScaleDot, null, new Point(6, y + (RowHeight / 2)), 2.5, 2.5);
    }

    private void DrawGhosts(DrawingContext dc, double w, double bottom)
    {
        foreach (GhostNote ghost in ghosts)
        {
            Rect r = GhostRect(ghost);
            if (r.Right < GridLeft || r.Left > w || r.Bottom < GridTop || r.Top > bottom) continue;
            dc.DrawRectangle(GhostFill, GhostPen, r);
        }
    }

    private Rect GhostRect(GhostNote ghost) =>
        new(XOf(ghost.Start), YOf(ghost.Pitch) + 1, Math.Max(3, (ghost.Length * pixelsPerBeat) - 1), RowHeight - 3);

    private GhostNote? GhostAt(Point at)
    {
        foreach (GhostNote ghost in ghosts)
        {
            if (GhostRect(ghost).Contains(at)) return ghost;
        }

        return null;
    }

    // a double click on a grey note opens its clip; the note that the first of the two clicks drew over it is not wanted
    private bool OpenGhost(Point at)
    {
        if (at.X < GridLeft || at.Y < GridTop || at.Y >= GridBottom || GhostAt(at) is not { } ghost) return false;
        EditNote? own = HitNote(at);
        bool justDrawn = own is not null && drawn is not null && own.Start == drawn.Start && own.Pitch == drawn.Pitch;
        if (own is not null && !justDrawn) return false;   // the notes of the clip itself come first
        drawn = null;
        GhostOpened?.Invoke(ghost.Clip, justDrawn);
        return true;
    }
}
