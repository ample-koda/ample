using System.Windows;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>The state of one block in the row under the time.</summary>
public enum BlockCell
{
    /// <summary>Not built yet.</summary>
    Pending,

    /// <summary>Built.</summary>
    Built,

    /// <summary>Building now (it blinks).</summary>
    Building,
}

/// <summary>A pie (pacman) that fills with the progress of a small build.</summary>
public sealed class PieMark : FrameworkElement
{
    private double fill;

    /// <summary>Gets or sets how full the pie is (0..1).</summary>
    public double Fill
    {
        get => fill;
        set
        {
            double v = Math.Clamp(value, 0, 1);
            if (v == fill) return;
            fill = v;
            InvalidateVisual();
        }
    }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext dc)
    {
        Brush color = (Brush)(TryFindResource("BarInfoBuild") ?? Brushes.Orange);
        double r = Math.Min(ActualWidth, ActualHeight) / 2;
        Point c = new(ActualWidth / 2, ActualHeight / 2);
        Pen ring = new(color, 1);
        dc.DrawEllipse(null, ring, c, r - 0.5, r - 0.5);
        if (fill <= 0) return;
        if (fill >= 1)
        {
            dc.DrawEllipse(color, null, c, r - 0.5, r - 0.5);
            return;
        }

        double angle = (fill * 2 * Math.PI) - (Math.PI / 2);
        Point end = new(c.X + ((r - 0.5) * Math.Cos(angle)), c.Y + ((r - 0.5) * Math.Sin(angle)));
        StreamGeometry slice = new();
        using (StreamGeometryContext ctx = slice.Open())
        {
            ctx.BeginFigure(c, true, true);
            ctx.LineTo(new Point(c.X, c.Y - (r - 0.5)), false, false);
            ctx.ArcTo(end, new Size(r - 0.5, r - 0.5), 0, fill > 0.5, SweepDirection.Clockwise, false, false);
        }

        slice.Freeze();
        dc.DrawGeometry(color, null, slice);
    }
}

/// <summary>One 3 px segment per block: grey not built, amber built, amber blinking building now.</summary>
public sealed class BlockSegments : FrameworkElement
{
    private BlockCell[] cells = [];
    private bool lit = true;

    /// <summary>Sets the cells; a redraw only when something changed.</summary>
    /// <param name="next">The state of each block.</param>
    public void Set(IReadOnlyList<BlockCell> next)
    {
        if (next.Count == cells.Length && Enumerable.Range(0, cells.Length).All(i => cells[i] == next[i])) return;
        cells = [.. next];
        InvalidateVisual();
    }

    /// <summary>Gets whether a cell blinks (the host runs a clock only then).</summary>
    public bool Blinks => cells.Contains(BlockCell.Building);

    /// <summary>Sets the blink phase.</summary>
    /// <param name="on">Whether the blinking cells are lit.</param>
    public void Blink(bool on)
    {
        if (lit == on) return;
        lit = on;
        if (Blinks) InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext dc)
    {
        if (cells.Length == 0 || ActualWidth <= 0) return;
        Brush amber = (Brush)(TryFindResource("BarInfoBuild") ?? Brushes.Orange), grey = (Brush)(TryFindResource("BarMuted") ?? Brushes.Gray);
        double gap = cells.Length > 1 ? Math.Min(2, (ActualWidth / cells.Length) * 0.25) : 0;
        double w = (ActualWidth - (gap * (cells.Length - 1))) / cells.Length;
        for (int i = 0; i < cells.Length; i++)
        {
            Brush b = cells[i] == BlockCell.Pending ? grey : amber;
            double opacity = cells[i] == BlockCell.Pending ? 0.45 : cells[i] == BlockCell.Building && !lit ? 0.3 : 1;
            dc.PushOpacity(opacity);
            dc.DrawRectangle(b, null, new Rect(i * (w + gap), 0, Math.Max(1, w), ActualHeight));
            dc.Pop();
        }
    }
}
