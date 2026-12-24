using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;
using Ample.Tracker;

namespace Ample.Serendipity.Tracker;

/// <summary>The wave of a sample with its two loops and its cue points. The wheel zooms, Shift and the wheel scroll, a drag selects, a handle is dragged; in draw mode a drag
/// writes the wave.</summary>
public sealed class TrackerSampleWave : FrameworkElement
{
    private const double Near = 6;
    private TrackerSample? sample;
    private TrackerWaveModel view = TrackerWaveModel.Whole(0, 1);
    private StreamGeometry? wave;
    private double waveWidth;
    private (bool Sustain, TrackerLoopHandle Handle)? held;
    private (int Start, int End) loop;       // the loop while it is dragged
    private int? anchor;
    private (int From, int To) range;
    private Dictionary<int, int>? drawn;     // the values that a drag wrote, by frame
    private int lastDrawn;
    private int moved;                       // which handle the keys move: 0 start, 1 end, 2 sustain start, 3 sustain end

    /// <summary>Initializes a new instance of the <see cref="TrackerSampleWave"/> class.</summary>
    public TrackerSampleWave()
    {
        Height = 150;
        Focusable = true;
        ClipToBounds = true;
        Margin = new Thickness(0, 0, 0, 4);
        AutomationProperties.SetName(this, "Wave");
        AutomationProperties.SetHelpText(this, "Shift with an arrow selects; Ctrl with an arrow moves the loop end that Page Up and Page Down choose; plus and minus zoom.");
    }

    /// <summary>Raised when a loop has a new place: whether it is the sustain loop, its first frame and the frame behind it.</summary>
    public event Action<bool, int, int>? Looped;

    /// <summary>Raised when values were drawn: the first frame and the values.</summary>
    public event Action<int, IReadOnlyList<int>>? Drew;

    /// <summary>Raised when another part is selected.</summary>
    public event Action? Selected;

    /// <summary>Gets or sets whether a drag draws.</summary>
    public bool Drawing { get; set; }

    /// <summary>Gets the selected part; 0 and 0 for none.</summary>
    public (int From, int To) Range => range;

    /// <summary>Shows a sample. The place stays while the sample keeps its length, and nothing is drawn anew under a hand.</summary>
    /// <param name="next">The sample.</param>
    public void Show(TrackerSample? next)
    {
        if (ReferenceEquals(next, sample) || held is not null || drawn is not null) return;
        bool other = next is null || sample is null || next.Frames != sample.Frames;
        sample = next;
        wave = null;
        if (other)
        {
            view = TrackerWaveModel.Whole(next?.Frames ?? 0, Math.Max(1, ActualWidth));
            range = default;
            Selected?.Invoke();
        }

        InvalidateVisual();
    }

    /// <summary>Shows the whole sample, or the loop from near.</summary>
    /// <param name="onLoop">The loop.</param>
    public void Look(bool onLoop)
    {
        if (sample is null) return;
        view = onLoop && (sample.Sustain ?? sample.Loop) is { } l ? view.Show(l.Start, l.End) : TrackerWaveModel.Whole(sample.Frames, Math.Max(1, ActualWidth));
        Again();
    }

    /// <summary>Zooms around the middle.</summary>
    /// <param name="factor">Below 1 is closer.</param>
    public void Zoom(double factor)
    {
        view = view.Zoom(factor, ActualWidth / 2);
        Again();
    }

    /// <summary>Selects a part.</summary>
    /// <param name="from">The first frame.</param>
    /// <param name="to">The frame behind it.</param>
    public void Select(int from, int to)
    {
        int most = sample?.Frames ?? 0;
        range = (Math.Clamp(Math.Min(from, to), 0, most), Math.Clamp(Math.Max(from, to), 0, most));
        if (range.From == range.To) range = default;
        AutomationProperties.SetItemStatus(this, range == default ? "Nothing selected" : string.Create(CultureInfo.InvariantCulture, $"Frames {range.From} to {range.To} selected"));
        Selected?.Invoke();
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new DrawnViewPeer(this, nameof(TrackerSampleWave));

    /// <inheritdoc/>
    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        bool whole = view.PerPixel * view.Width >= view.Frames - 1;
        view = whole ? TrackerWaveModel.Whole(view.Frames, Math.Max(1, ActualWidth)) : (view with { Width = Math.Max(1, ActualWidth) }).From(view.First);
        Again();
    }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext dc)
    {
        ArgumentNullException.ThrowIfNull(dc);
        TrackerColors c = TrackerColors.For(this);
        double h = ActualHeight;
        dc.DrawRectangle(c.Back, null, new Rect(RenderSize));
        dc.DrawLine(c.Line, new Point(0, h / 2), new Point(ActualWidth, h / 2));
        if (sample is not { Frames: > 0 } s) return;
        if (range != default) dc.DrawRectangle(c.Selection, null, Between(range.From, range.To, 0, h));
        if (wave is null || Math.Abs(waveWidth - ActualWidth) > 0.5) wave = Build(s);
        waveWidth = ActualWidth;
        dc.DrawGeometry(null, new Pen(c.Instrument, 1), wave);
        DrawLoop(dc, c, held is { Sustain: false } ? loop : s.Loop is { } a ? (a.Start, a.End) : null, "loop", 0, c.Effect);
        DrawLoop(dc, c, held is { Sustain: true } ? loop : s.Sustain is { } b ? (b.Start, b.End) : null, "sustain", h - 14, c.Volume);
        if (!s.Cues.IsDefault)
        {
            for (int i = 0; i < s.Cues.Length; i++)
            {
                double x = view.XOf(s.Cues[i]);
                if (x < 0 || x > ActualWidth) continue;
                dc.DrawLine(c.Filled, new Point(x, 14), new Point(x, h - 14));
                dc.DrawText(Label((i + 1).ToString(CultureInfo.InvariantCulture), c.Text), new Point(x + 2, 14));
            }
        }

        if (drawn is not null) foreach ((int frame, int value) in drawn) dc.DrawRectangle(c.Error, null, new Rect(view.XOf(frame) - 1, YOf(value) - 1, 3, 3));
    }

    /// <inheritdoc/>
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) view = view.From(view.First - (e.Delta / 120.0 * view.Width * view.PerPixel / 8));
        else view = view.Zoom(e.Delta > 0 ? 0.7 : 1 / 0.7, e.GetPosition(this).X);
        Again();
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        Focus();
        if (sample is not { Frames: > 0 } s || !CaptureMouse()) return;
        Point at = e.GetPosition(this);
        if (Drawing && s.Opl is null)
        {
            drawn = [];
            lastDrawn = Math.Min(view.FrameAt(at.X), s.Frames - 1);
            DrawTo(at);
        }
        else if (HandleAt(at) is { } handle)
        {
            held = handle;
            TrackerLoop l = (handle.Sustain ? s.Sustain : s.Loop)!.Value;
            loop = (l.Start, l.End);
        }
        else
        {
            anchor = view.FrameAt(at.X);
            Select(anchor.Value, anchor.Value);
        }

        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        Point at = e.GetPosition(this);
        if (drawn is not null)
        {
            DrawTo(at);
        }
        else if (held is { } h && sample is { } s)
        {
            int frame = view.FrameAt(at.X);
            // the wave is joined where it goes through zero; Alt gives every frame
            if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) frame = TrackerWaveModel.SnapToZero(s.Data.Span, s.Channels, frame, (int)Math.Max(1, view.PerPixel * Near));
            loop = view.Drag(loop.Start, loop.End, h.Handle, frame);
            InvalidateVisual();
        }
        else if (anchor is { } from)
        {
            Select(from, view.FrameAt(at.X));
        }
        else
        {
            Cursor = Drawing ? Cursors.Pen : HandleAt(at) is not null ? Cursors.SizeWE : Cursors.IBeam;
        }
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        (bool Sustain, TrackerLoopHandle Handle)? h = held;
        Dictionary<int, int>? values = drawn;
        (int start, int end) = loop;
        if (h is not null && sample is { } s && (h.Value.Sustain ? s.Sustain : s.Loop) is { } was && (was.Start != start || was.End != end)) Looped?.Invoke(h.Value.Sustain, start, end);
        if (values is { Count: > 0 })
        {
            int first = values.Keys.Min();
            Drew?.Invoke(first, [.. Enumerable.Range(first, values.Count).Select(f => values.GetValueOrDefault(f))]);
        }

        ReleaseMouseCapture();
    }

    /// <inheritdoc/>
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        held = null;
        drawn = null;
        anchor = null;
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (sample is not { Frames: > 0 } s) return;
        int by = e.Key switch { Key.Left => -1, Key.Right => 1, _ => 0 } * (int)Math.Max(1, view.PerPixel);
        ModifierKeys mods = Keyboard.Modifiers;
        if (by != 0 && mods.HasFlag(ModifierKeys.Control))
        {
            bool sustain = moved >= 2;
            if ((sustain ? s.Sustain : s.Loop) is not { } l) return;
            (int start, int end) = view.Drag(l.Start, l.End, moved % 2 == 0 ? TrackerLoopHandle.Start : TrackerLoopHandle.End, (moved % 2 == 0 ? l.Start : l.End) + by);
            Looped?.Invoke(sustain, start, end);
        }
        else if (by != 0 && mods.HasFlag(ModifierKeys.Shift))
        {
            int from = range == default ? view.FrameAt(0) : range.From;
            Select(from, (range == default ? from : range.To) + by);
        }
        else if (by != 0)
        {
            view = view.From(view.First + (by * 20));
            Again();
        }
        else if (e.Key is Key.PageUp or Key.PageDown)
        {
            moved = (moved + (e.Key == Key.PageDown ? 1 : 3)) % 4;
            AutomationProperties.SetItemStatus(this, new[] { "Loop start", "Loop end", "Sustain start", "Sustain end" }[moved]);
        }
        else if (e.Key is Key.OemPlus or Key.Add)
        {
            Zoom(0.7);
        }
        else if (e.Key is Key.OemMinus or Key.Subtract)
        {
            Zoom(1 / 0.7);
        }
        else if (e.Key == Key.A && mods == ModifierKeys.Control)
        {
            Select(0, s.Frames);
        }
        else
        {
            return;
        }

        e.Handled = true;
    }

    private void Again()
    {
        wave = null;
        InvalidateVisual();
    }

    private FormattedText Label(string text, Brush color) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 10, color, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private double YOf(int value) => (ActualHeight / 2) - (value / (double)Full * ((ActualHeight / 2) - 2));

    // a sample of 8 bits holds -128 to 127
    private int Full => sample is { Encoding: SampleEncoding.Pcm8 } ? 128 : 32768;

    private Rect Between(int from, int to, double y, double height)
    {
        double a = Math.Clamp(view.XOf(from), 0, ActualWidth), b = Math.Clamp(view.XOf(to), 0, ActualWidth);
        return new Rect(a, y, Math.Max(0, b - a), Math.Max(0, height));
    }

    private void DrawLoop(DrawingContext dc, TrackerColors c, (int Start, int End)? at, string name, double y, Brush color)
    {
        if (at is not { } l) return;
        dc.DrawRectangle(color, null, Between(l.Start, l.End, y + 12, 2));
        Pen pen = new(color, 2);
        foreach ((int frame, string label) in new[] { (l.Start, name), (l.End, string.Empty) })
        {
            double x = view.XOf(frame);
            if (x < -1 || x > ActualWidth + 1) continue;
            dc.DrawLine(pen, new Point(x, 0), new Point(x, ActualHeight));
            if (label.Length > 0) dc.DrawText(Label(label, c.Text), new Point(x + 3, y));
        }
    }

    // the sustain loop is looked at first: where both stand on one place its handles are in the lower half
    private (bool Sustain, TrackerLoopHandle Handle)? HandleAt(Point at)
    {
        if (sample is null) return null;
        bool low = at.Y > ActualHeight / 2;
        foreach (bool sustain in new[] { low, !low })
        {
            if ((sustain ? sample.Sustain : sample.Loop) is not { } l) continue;
            if (Math.Abs(view.XOf(l.Start) - at.X) <= Near) return (sustain, TrackerLoopHandle.Start);
            if (Math.Abs(view.XOf(l.End) - at.X) <= Near) return (sustain, TrackerLoopHandle.End);
        }

        return null;
    }

    // every frame between two places of the mouse gets a value
    private void DrawTo(Point at)
    {
        int frame = Math.Clamp(view.FrameAt(at.X), 0, Math.Max(0, sample!.Frames - 1)), value = (int)Math.Clamp(((ActualHeight / 2) - at.Y) / ((ActualHeight / 2) - 2) * Full, -Full, Full - 1);
        Dictionary<int, int> now = drawn!;
        int before = now.GetValueOrDefault(lastDrawn, value), length = frame - lastDrawn;
        for (int i = 0; i <= Math.Abs(length); i++) now[lastDrawn + (Math.Sign(length) * i)] = length == 0 ? value : before + ((value - before) * i / Math.Abs(length));
        lastDrawn = frame;
        InvalidateVisual();
    }

    private StreamGeometry Build(TrackerSample s)
    {
        StreamGeometry g = new();
        ReadOnlySpan<short> data = s.Data.Span;
        using (StreamGeometryContext pen = g.Open())
        {
            if (view.PerPixel < 1)
            {
                // from near: a line from frame to frame, the left side
                int first = Math.Max(0, (int)view.First), last = Math.Min(s.Frames - 1, view.FrameAt(ActualWidth) + 1);
                pen.BeginFigure(new Point(view.XOf(first), YOf(data[first * s.Channels])), false, false);
                for (int f = first + 1; f <= last; f++) pen.LineTo(new Point(view.XOf(f), YOf(data[f * s.Channels])), true, false);
            }
            else
            {
                for (int x = 0; x < (int)ActualWidth; x++)
                {
                    int from = Math.Min(view.FrameAt(x), s.Frames - 1), to = Math.Clamp(view.FrameAt(x + 1), from + 1, s.Frames), step = Math.Max(1, (to - from) / 256);
                    int low = short.MaxValue, high = short.MinValue;
                    for (int f = from; f < to; f += step)
                    {
                        for (int side = 0; side < s.Channels; side++)
                        {
                            int v = data[(f * s.Channels) + side];
                            low = Math.Min(low, v);
                            high = Math.Max(high, v);
                        }
                    }

                    pen.BeginFigure(new Point(x + 0.5, YOf(high)), false, false);
                    pen.LineTo(new Point(x + 0.5, YOf(low) + 1), true, false);
                }
            }
        }

        g.Freeze();
        return g;
    }
}
