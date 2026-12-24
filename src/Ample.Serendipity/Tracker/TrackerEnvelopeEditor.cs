using System.Collections.Immutable;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;
using Ample.Tracker;

namespace Ample.Serendipity.Tracker;

/// <summary>An envelope as a line of points over ticks: a double click adds a point, a drag moves one, Delete takes it away. The loop, the sustain part and the place that sounds
/// are drawn over it.</summary>
public sealed class TrackerEnvelopeEditor : FrameworkElement
{
    private const double Near = 7, Top = 6, Bottom = 16;
    private TrackerEnvelope envelope = TrackerEnvelope.None;
    private int low, high = 64;
    private int at = -1;
    private bool dragging;
    private EnvelopePoint dragged;
    private double playing = -1;

    /// <summary>Initializes a new instance of the <see cref="TrackerEnvelopeEditor"/> class.</summary>
    public TrackerEnvelopeEditor()
    {
        Height = 170;
        Focusable = true;
        ClipToBounds = true;
        Margin = new Thickness(0, 0, 0, 4);
        AutomationProperties.SetName(this, "Envelope");
        AutomationProperties.SetHelpText(this, "Page Up and Page Down choose a point, the arrows move it, Insert adds one behind it, Delete takes it away.");
    }

    /// <summary>Raised with what a gesture does: add, move or delete, the point, its tick and its value.</summary>
    public event Action<string, int, int, int>? Edited;

    /// <summary>Raised when another point is chosen.</summary>
    public event Action? Chosen;

    /// <summary>Gets the chosen point, or -1.</summary>
    public int Current => at;

    /// <summary>Shows an envelope; one that is being dragged stays.</summary>
    /// <param name="next">The envelope.</param>
    /// <param name="lowest">The lowest value.</param>
    /// <param name="highest">The highest value.</param>
    public void Show(TrackerEnvelope next, int lowest, int highest)
    {
        ArgumentNullException.ThrowIfNull(next);
        if (dragging || (ReferenceEquals(next, envelope) && low == lowest)) return;
        (envelope, low, high) = (next, lowest, highest);
        if (at >= next.Points.Length) at = next.Points.Length - 1;
        Tell();
    }

    /// <summary>Shows where the envelope is now.</summary>
    /// <param name="tick">The tick, or -1 for nowhere.</param>
    public void Play(double tick)
    {
        if (Math.Abs(tick - playing) < 0.01) return;
        playing = tick;
        InvalidateVisual();
    }

    /// <summary>The value of an envelope at a tick.</summary>
    /// <param name="points">The points.</param>
    /// <param name="tick">The tick.</param>
    /// <returns>A value between its neighbours.</returns>
    public static int ValueAt(ImmutableArray<EnvelopePoint> points, int tick)
    {
        if (points.IsDefaultOrEmpty) return 0;
        for (int i = 1; i < points.Length; i++)
        {
            if (tick > points[i].Tick) continue;
            EnvelopePoint a = points[i - 1], b = points[i];
            return a.Value + ((b.Value - a.Value) * Math.Max(0, tick - a.Tick) / Math.Max(1, b.Tick - a.Tick));
        }

        return points[^1].Value;
    }

    /// <summary>Where the envelope is after some ticks with the key down: it stays in the sustain part, or goes round its loop.</summary>
    /// <param name="e">The envelope.</param>
    /// <param name="ticks">The ticks since the note.</param>
    /// <returns>The tick in the envelope.</returns>
    public static double PlaceAt(TrackerEnvelope e, double ticks)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (e.Points.IsDefaultOrEmpty) return -1;
        if ((e.Sustain ?? e.Loop) is { } round && round.End < e.Points.Length)
        {
            int from = e.Points[round.Start].Tick, to = e.Points[round.End].Tick;
            if (ticks > to) return from + (to > from ? (ticks - from) % (to - from) : 0);
        }

        return Math.Min(ticks, e.Points[^1].Tick);
    }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new DrawnViewPeer(this, nameof(TrackerEnvelopeEditor));

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext dc)
    {
        ArgumentNullException.ThrowIfNull(dc);
        TrackerColors c = TrackerColors.For(this);
        dc.DrawRectangle(c.Back, null, new Rect(RenderSize));
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        FormattedText Label(string text) => new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 10, c.Muted, dpi);
        int length = Length, step = new[] { 1, 2, 4, 8, 16, 32, 64, 128, 256, 512, 1024, 2048, 4096, 8192, 16384 }.First(s => s * PerTick >= 34 || s == 16384);
        for (int t = 0; t <= length; t += step)
        {
            double x = XOf(t);
            dc.DrawLine(c.Line, new Point(x, Top), new Point(x, ActualHeight - Bottom));
            dc.DrawText(Label(t.ToString(CultureInfo.InvariantCulture)), new Point(x + 2, ActualHeight - Bottom + 1));
        }

        if (low < 0) dc.DrawLine(c.Line, new Point(0, YOf(0)), new Point(ActualWidth, YOf(0)));
        ImmutableArray<EnvelopePoint> points = Points;
        if (points.IsDefaultOrEmpty)
        {
            dc.DrawText(Label("No points. A double click adds one."), new Point(8, Top + 4));
            return;
        }

        Part(envelope.Loop, "loop", Top, c.Effect);
        Part(envelope.Sustain, "sustain", Top + 12, c.Volume);
        Pen line = new(envelope.On ? c.Instrument : c.Muted, 2);
        for (int i = 1; i < points.Length; i++) dc.DrawLine(line, At(points[i - 1]), At(points[i]));
        dc.DrawLine(new Pen(c.Muted, 1), At(points[^1]), new Point(ActualWidth, YOf(points[^1].Value)));
        for (int i = 0; i < points.Length; i++)
        {
            Point p = At(points[i]);
            dc.DrawRectangle(i == at ? c.Text : c.Instrument, i == at ? c.Cursor : null, new Rect(p.X - 4, p.Y - 4, 8, 8));
            if (envelope.ReleaseNode == i) dc.DrawText(Label("release"), new Point(p.X + 5, p.Y - 14));
        }

        if (playing >= 0) dc.DrawLine(new Pen(c.Text, 1.5), new Point(XOf(playing), Top), new Point(XOf(playing), ActualHeight - Bottom));

        Point At(EnvelopePoint p) => new(XOf(p.Tick), YOf(p.Value));

        void Part(EnvelopeRange? range, string name, double y, Brush color)
        {
            if (range is not { } r || r.End >= points.Length) return;
            double a = XOf(points[r.Start].Tick), b = XOf(points[r.End].Tick);
            dc.DrawRectangle(color, null, new Rect(a, y, Math.Max(2, b - a), 2));
            dc.DrawText(Label(name), new Point(b + 3, y - 5));
        }
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        Focus();
        Point mouse = e.GetPosition(this);
        int hit = HitAt(mouse);
        if (e.ClickCount == 2 && hit < 0)
        {
            Edited?.Invoke("add", 0, TickAt(mouse.X), ValueOf(mouse.Y));
        }
        else if (hit >= 0)
        {
            at = hit;
            dragged = envelope.Points[hit];
            dragging = CaptureMouse();
            Tell();
        }

        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        Point mouse = e.GetPosition(this);
        Cursor = dragging || HitAt(mouse) >= 0 ? Cursors.SizeAll : Cursors.Cross;
        if (!dragging) return;
        dragged = TrackerWaveModel.DragPoint(envelope.Points, at, TickAt(mouse.X), ValueOf(mouse.Y), low, high);
        Tell();
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!dragging) return;
        bool changed = dragged != envelope.Points[at];
        (int point, EnvelopePoint p) = (at, dragged);
        ReleaseMouseCapture();
        if (changed) Edited?.Invoke("move", point, p.Tick, p.Value);
    }

    /// <inheritdoc/>
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        dragging = false;
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        ImmutableArray<EnvelopePoint> points = envelope.Points;
        int by = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 8 : 1;
        switch (e.Key)
        {
            case Key.PageDown or Key.PageUp when points.Length > 0:
                at = Math.Clamp(at + (e.Key == Key.PageDown ? 1 : -1), 0, points.Length - 1);
                Tell();
                break;
            case Key.Left or Key.Right or Key.Up or Key.Down when at >= 0 && at < points.Length:
                EnvelopePoint p = TrackerWaveModel.DragPoint(
                    points, at, points[at].Tick + (e.Key == Key.Left ? -by : e.Key == Key.Right ? by : 0), points[at].Value + (e.Key == Key.Down ? -by : e.Key == Key.Up ? by : 0), low, high);
                if (p != points[at]) Edited?.Invoke("move", at, p.Tick, p.Value);
                break;
            case Key.Delete when at > 0 && at < points.Length: Edited?.Invoke("delete", at, 0, 0); break;
            case Key.Insert:
                if (at < 0 && points.Length > 0) at = 0;   // no point is chosen yet: the new one goes behind the first
                int from = at >= 0 && at < points.Length ? points[at].Tick : 0, to = at + 1 < points.Length ? points[at + 1].Tick : from + 16;
                if (points.Length == 0) Edited?.Invoke("add", 0, 0, high);
                else if (to - from > 1) Edited?.Invoke("add", 0, (from + to) / 2, ValueAt(points, (from + to) / 2));
                break;
            default: return;
        }

        e.Handled = true;
    }

    // the points as they are drawn: the one in the hand where the hand is
    private ImmutableArray<EnvelopePoint> Points => dragging && at >= 0 && at < envelope.Points.Length ? envelope.Points.SetItem(at, dragged) : envelope.Points;

    private int Length => Math.Max(16, envelope.Points.IsDefaultOrEmpty ? 16 : envelope.Points[^1].Tick + Math.Max(4, envelope.Points[^1].Tick / 8));

    private double PerTick => Math.Max(0.001, (ActualWidth - 8) / Length);

    private double XOf(double tick) => 4 + (tick * PerTick);

    private double YOf(int value) => Top + ((high - value) / (double)(high - low) * Math.Max(1, ActualHeight - Top - Bottom));

    private int TickAt(double x) => (int)Math.Clamp(Math.Round((x - 4) / PerTick), 0, 65535);

    private int ValueOf(double y) => (int)Math.Clamp(Math.Round(high - ((y - Top) / Math.Max(1, ActualHeight - Top - Bottom) * (high - low))), low, high);

    private int HitAt(Point mouse)
    {
        for (int i = envelope.Points.Length - 1; i >= 0; i--)
        {
            if (Math.Abs(XOf(envelope.Points[i].Tick) - mouse.X) <= Near && Math.Abs(YOf(envelope.Points[i].Value) - mouse.Y) <= Near) return i;
        }

        return -1;
    }

    private void Tell()
    {
        ImmutableArray<EnvelopePoint> points = Points;
        AutomationProperties.SetItemStatus(this, at >= 0 && at < points.Length
            ? string.Create(CultureInfo.InvariantCulture, $"Point {at + 1} of {points.Length}: tick {points[at].Tick}, value {points[at].Value}") : $"{points.Length} points");
        Chosen?.Invoke();
        InvalidateVisual();
    }
}
