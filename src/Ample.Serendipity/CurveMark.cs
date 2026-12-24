using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>
/// The small wave on a control whose value follows a curve (issues 31, 48); a click on it opens the curve. It is drawn over the control, so every knob and fader with the menu of
/// <see cref="ControlMenu"/> has it without a place of its own. A panel is made again after a change of the song, so it is asked for when the control is shown.
/// </summary>
internal sealed class CurveMark : Adorner
{
    private const double Side = 16;
    private readonly Action open;

    private CurveMark(FrameworkElement on, Action open)
        : base(on)
    {
        this.open = open;
        IsClipEnabled = true;   // it scrolls away with its control
        Cursor = Cursors.Hand;
        ToolTip = "Follows a curve: click to edit it";
    }

    /// <summary>Puts the wave on a control while it follows a curve.</summary>
    /// <param name="on">The control.</param>
    /// <param name="follows">Says whether it follows one.</param>
    /// <param name="open">Opens the curve.</param>
    public static void Attach(FrameworkElement on, Func<bool> follows, Action open)
    {
        CurveMark? mark = null;
        void Show()
        {
            if (mark is not null || !follows() || AdornerLayer.GetAdornerLayer(on) is not { } layer) return;
            mark = new CurveMark(on, open);
            layer.Add(mark);
        }

        on.Loaded += (_, _) => Show();
        on.Unloaded += (_, _) =>
        {
            if (mark is null) return;
            (VisualTreeHelper.GetParent(mark) as AdornerLayer)?.Remove(mark);
            mark = null;
        };
    }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        double left = Math.Max(0, AdornedElement.RenderSize.Width - Side);
        drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(left, 0, Side, 12));   // the place a click counts
        StreamGeometry wave = new();
        using (StreamGeometryContext line = wave.Open())
        {
            line.BeginFigure(new Point(left + 2, 6), false, false);
            line.BezierTo(new Point(left + 5, -2), new Point(left + 6, 2), new Point(left + 8, 6), true, false);
            line.BezierTo(new Point(left + 10, 10), new Point(left + 11, 14), new Point(left + 14, 6), true, false);
        }

        Brush accent = (AdornedElement as FrameworkElement)?.TryFindResource("Accent") as Brush ?? Brushes.DeepSkyBlue;
        drawingContext.DrawGeometry(null, new Pen(accent, 1.6), wave);
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        e.Handled = true;
        open();
    }
}
