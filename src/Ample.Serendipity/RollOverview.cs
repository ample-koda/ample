using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>
/// A thin bar over the grid of a piano roll: the whole clip with its notes and a frame for what the roll shows. Drag the frame to scroll, drag one of its edges to zoom.
/// It sits over the grid, so its left end is where the grid starts.
/// </summary>
internal sealed class RollOverview : FrameworkElement
{
    /// <summary>The height of the bar.</summary>
    public const double BarHeight = 16;

    private const double EdgeGrab = 5;

    private static readonly Brush Back = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x1B, 0x1B, 0x1C)));
    private static readonly Brush KeysBack = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x25, 0x25, 0x26)));
    private static readonly Brush NoteInk = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x5C, 0xB8, 0xFF)));
    private static readonly Brush FrameFill = Frozen(new SolidColorBrush(StudioTheme.Argb(0x28, 0xE0, 0xF0, 0xFF)));
    private static readonly Pen FramePen = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0xE0, 0xF0, 0xFF)), 1));
    private static readonly Pen Edge = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x3F, 0x3F, 0x46)), 1));

    private readonly PianoRollView roll;
    private Part dragging = Part.None;
    private double grab, rightAtPress, leftAtPress;
    private bool redrawing;

    private enum Part { None, Frame, Left, Right }

    /// <summary>Initializes a new instance of the <see cref="RollOverview"/> class.</summary>
    /// <param name="roll">The roll it follows.</param>
    public RollOverview(PianoRollView roll)
    {
        this.roll = roll;
        Height = BarHeight;
        ClipToBounds = true;
        Focusable = false;
        ToolTip = "The whole clip. Drag the frame to scroll, drag its edges to zoom.";
        AutomationProperties.SetName(this, "Overview of the clip");
        AutomationProperties.SetAutomationId(this, "RollOverview");
        Loaded += (_, _) =>
        {
            roll.Rendered -= Redraw;
            roll.Rendered += Redraw;
        };
        Unloaded += (_, _) => roll.Rendered -= Redraw;
    }

    private double Left => Math.Min(roll.GridLeftEdge, ActualWidth);

    private double BarWidth => Math.Max(0, ActualWidth - Left);

    /// <summary>The frame of what the roll shows, in the pixels of this bar.</summary>
    internal (double X, double Width) FrameNow => RollGesture.Frame(roll.ViewFirstBeat, roll.ViewBeats, roll.OverviewBeats, BarWidth);

    private void Redraw()
    {
        if (redrawing) return;
        redrawing = true;
        try
        {
            InvalidateVisual();
        }
        finally
        {
            redrawing = false;
        }
    }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight, left = Left;
        dc.DrawRectangle(KeysBack, null, new Rect(0, 0, left, h));
        dc.DrawRectangle(Back, null, new Rect(left, 0, BarWidth, h));
        dc.DrawLine(Edge, new Point(0, h - 0.5), new Point(w, h - 0.5));
        double total = roll.OverviewBeats;
        if (BarWidth <= 0 || total <= 0) return;
        IReadOnlyList<ToolNote> notes = roll.AllNotes;
        if (notes.Count > 0)
        {
            int low = notes.Min(n => n.Pitch), high = notes.Max(n => n.Pitch);
            double rows = Math.Max(1, high - low + 1), room = Math.Max(1, h - 5);
            foreach (ToolNote n in notes)
            {
                double x = left + (n.Start / total * BarWidth), nw = Math.Max(1.5, n.Length / total * BarWidth);
                double y = 2 + ((high - n.Pitch) / rows * room);
                dc.DrawRectangle(NoteInk, null, new Rect(x, y, nw, Math.Max(1.5, room / rows)));
            }
        }

        (double fx, double fw) = FrameNow;
        dc.DrawRectangle(FrameFill, FramePen, new Rect(left + fx + 0.5, 0.5, Math.Max(1, fw - 1), Math.Max(1, h - 2)));
    }

    private Part PartAt(double x, double fx, double fw)
    {
        if (Math.Abs(x - fx) <= EdgeGrab && fw > 2 * EdgeGrab) return Part.Left;
        if (Math.Abs(x - (fx + fw)) <= EdgeGrab && fw > 2 * EdgeGrab) return Part.Right;
        return x >= fx && x <= fx + fw ? Part.Frame : Part.None;
    }

    /// <summary>Presses at an x of the bar (the mouse handler and the tests do this).</summary>
    /// <param name="x">The x in the bar.</param>
    internal void Press(double x)
    {
        double rel = x - Left, total = roll.OverviewBeats;
        if (BarWidth <= 0 || total <= 0) return;
        (double fx, double fw) = FrameNow;
        dragging = PartAt(rel, fx, fw);
        if (dragging == Part.None)
        {
            roll.ScrollToBeat(RollGesture.ScrollAt(rel, roll.ViewBeats, total, BarWidth));
            (fx, fw) = FrameNow;
            dragging = Part.Frame;
        }

        grab = rel - fx;
        leftAtPress = fx;
        rightAtPress = fx + fw;
    }

    /// <summary>Drags to an x of the bar.</summary>
    /// <param name="x">The x in the bar.</param>
    internal void DragTo(double x)
    {
        double rel = Math.Clamp(x - Left, 0, BarWidth), total = roll.OverviewBeats;
        if (dragging == Part.None || BarWidth <= 0 || total <= 0) return;
        switch (dragging)
        {
            case Part.Frame:
                roll.ScrollToBeat(Math.Max(0, rel - grab) / BarWidth * total);
                break;
            case Part.Left:
                (double first, double beats) = RollGesture.ViewOfFrame(Math.Min(rel, rightAtPress - 4), rightAtPress, total, BarWidth);
                roll.SetView(first, beats);
                break;
            case Part.Right:
                (double from, double count) = RollGesture.ViewOfFrame(leftAtPress, Math.Max(rel, leftAtPress + 4), total, BarWidth);
                roll.SetView(from, count);
                break;
        }
    }

    /// <summary>Lets go.</summary>
    internal void Release() => dragging = Part.None;

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Press(e.GetPosition(this).X);
        CaptureMouse();
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        double x = e.GetPosition(this).X;
        if (dragging != Part.None)
        {
            DragTo(x);
            return;
        }

        (double fx, double fw) = FrameNow;
        Part over = PartAt(x - Left, fx, fw);
        Cursor = over is Part.Left or Part.Right ? Cursors.SizeWE : over == Part.Frame ? Cursors.Hand : null;
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        Release();
        if (IsMouseCaptured) ReleaseMouseCapture();
        e.Handled = true;
    }

    private static T Frozen<T>(T freezable)
        where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }
}
