using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The waveform of the sampler editor: the peaks of the file of the block with the markers of the played part and of the loop. A marker is dragged with the mouse;
/// the song is written when the button is let go (never per move). The peaks are read off the UI thread by the window; this view only draws them.
/// </summary>
public sealed class SamplerWaveView : FrameworkElement
{
    private const double MarkerGrab = 6;
    private static readonly Typeface Face = new("Segoe UI");
    private WavePeaks? peaks;
    private string message = "Loading";
    private IReadOnlyList<SamplerMarker> markers = [];
    private SamplerMarker? dragging;
    private double dragMs;
    private double beside, grabbedAt;
    private Geometry? wave;
    private double waveWidth;
    private (int Pitch, double From, double To)? held;   // the part that is heard while the button is down

    /// <summary>Initializes a new instance of the <see cref="SamplerWaveView"/> class.</summary>
    public SamplerWaveView()
    {
        Height = 150;
        MinWidth = 300;
        Focusable = false;
        Cursor = Cursors.Arrow;
        System.Windows.Automation.AutomationProperties.SetName(this, "Waveform of the sample");
    }

    /// <summary>Gets or sets what is done with a moved marker: the option path and its new text.</summary>
    public Action<string, string>? Commit { get; set; }

    /// <summary>Gets or sets what gives the part of the file under a place in milliseconds and its key, or null where a click plays nothing.</summary>
    internal Func<double, (int Pitch, double From, double To)?>? PartAt { get; set; }

    /// <summary>Gets the length of the file in milliseconds, or null while it is not read.</summary>
    internal double? FileMs => peaks is { } read ? read.Seconds * 1000 : null;

    /// <summary>Gets or sets what plays a key.</summary>
    internal Action<int>? Strike { get; set; }

    /// <summary>Gets or sets what lets go of a key.</summary>
    internal Action<int>? LetGo { get; set; }

    /// <summary>Sets the peaks of the file (null with a reason when there is none to show).</summary>
    /// <param name="newPeaks">The peaks, or null.</param>
    /// <param name="reason">Why there is no waveform.</param>
    public void SetPeaks(WavePeaks? newPeaks, string reason)
    {
        peaks = newPeaks;
        message = reason;
        wave = null;
        InvalidateVisual();
    }

    /// <summary>Sets the block whose markers are drawn.</summary>
    /// <param name="block">The block, or null.</param>
    public void SetBlock(BlockNode? block)
    {
        markers = block is null || peaks is null ? [] : SamplerMarkers.Of(block, peaks.Seconds * 1000);
        InvalidateVisual();
    }

    /// <inheritdoc />
    protected override void OnRender(DrawingContext dc)
    {
        Brush text = (Brush)(TryFindResource("Muted") ?? Brushes.Gray);
        ScreenPaint.Screen(dc, RenderSize, 8, 4);   // popped at the end
        dc.DrawLine(ScreenPaint.Major, new Point(0, Math.Round(ActualHeight / 2) + 0.5), new Point(ActualWidth, Math.Round(ActualHeight / 2) + 0.5));
        if (peaks is not { Columns: > 0 })
        {
            FormattedText none = new(message, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Face, 12, text, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(none, new Point((ActualWidth - none.Width) / 2, (ActualHeight - none.Height) / 2));
            dc.Pop();
            return;
        }

        if (wave is null || Math.Abs(waveWidth - ActualWidth) > 0.5) wave = BuildWave(peaks, ActualWidth, ActualHeight);
        waveWidth = ActualWidth;
        dc.DrawGeometry(null, ScreenPaint.Trace, wave);
        double fileMs = peaks.Seconds * 1000;
        if (held is { } part)
        {
            double left = SamplerMarkers.X(part.From, fileMs, ActualWidth), right = SamplerMarkers.X(part.To, fileMs, ActualWidth);
            dc.DrawRectangle(HeldFill, null, new Rect(left, 0, Math.Max(1, right - left), ActualHeight));
        }

        foreach (SamplerMarker m in markers)
        {
            double ms = ReferenceEquals(m, dragging) ? dragMs : m.Ms;
            double x = SamplerMarkers.X(ms, fileMs, ActualWidth);
            Brush color = ColorOf(m.Path);
            dc.DrawLine(new Pen(color, 2), new Point(x, 0), new Point(x, ActualHeight));
            FormattedText label = new(m.Label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Face, 11, color, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(label, new Point(Math.Min(x + 3, Math.Max(0, ActualWidth - label.Width - 2)), 2));
        }

        dc.Pop();
    }

    /// <inheritdoc />
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (peaks is null) return;
        double x = e.GetPosition(this).X, fileMs = peaks.Seconds * 1000;
        if (dragging is not null)
        {
            // the marker keeps the distance it was grabbed at
            dragMs = x == grabbedAt ? dragging.Ms : Math.Clamp(SamplerMarkers.Ms(x, fileMs, ActualWidth) - beside, 0, fileMs);
            InvalidateVisual();
            return;
        }

        Cursor = Grab(x, fileMs) is not null ? Cursors.SizeWE : PartAt?.Invoke(SamplerMarkers.Ms(x, fileMs, ActualWidth)) is null ? Cursors.Arrow : Cursors.Hand;
    }

    /// <inheritdoc />
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (peaks is null) return;
        double x = e.GetPosition(this).X;
        if (Grab(x, peaks.Seconds * 1000) is not { } hit)
        {
            if (Press(x)) CaptureMouse();
            return;
        }

        dragging = hit;
        dragMs = hit.Ms;
        beside = SamplerMarkers.Ms(x, peaks.Seconds * 1000, ActualWidth) - hit.Ms;
        grabbedAt = x;
        CaptureMouse();
    }

    /// <inheritdoc />
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (held is not null) ReleaseMouseCapture();
        Release();
        if (dragging is null) return;
        SamplerMarker moved = dragging;
        dragging = null;
        ReleaseMouseCapture();
        if (dragMs == moved.Ms) return;   // nothing moved
        (string path, string text) = SamplerMarkers.Write(moved.Path, dragMs, markers);
        InvalidateVisual();
        Commit?.Invoke(path, text);
    }

    /// <inheritdoc />
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        Release();   // no note goes on without a button that ends it
    }

    /// <summary>Plays the part under a place, until <see cref="Release"/>.</summary>
    /// <param name="x">The place.</param>
    /// <returns>Whether something plays.</returns>
    internal bool Press(double x)
    {
        Release();
        if (peaks is null || PartAt?.Invoke(SamplerMarkers.Ms(x, peaks.Seconds * 1000, ActualWidth)) is not { } part) return false;
        held = part;
        Strike?.Invoke(part.Pitch);
        InvalidateVisual();
        return true;
    }

    /// <summary>Lets go of the part that plays.</summary>
    internal void Release()
    {
        if (held is not { } part) return;
        held = null;
        LetGo?.Invoke(part.Pitch);
        InvalidateVisual();
    }

    private static readonly Brush HeldFill = Frozen(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF));

    private static SolidColorBrush Frozen(Color color)
    {
        SolidColorBrush brush = new(color);
        brush.Freeze();
        return brush;
    }

    private static Brush ColorOf(string path) =>
        path.StartsWith("loop", StringComparison.Ordinal) ? Brushes.DeepSkyBlue
        : path.StartsWith("slice", StringComparison.Ordinal) ? Brushes.Gold
        : path == "play.start" ? Brushes.LimeGreen : Brushes.OrangeRed;

    private SamplerMarker? Grab(double x, double fileMs)
    {
        double Distance(SamplerMarker m) => Math.Abs(SamplerMarkers.X(m.Ms, fileMs, ActualWidth) - x);
        return markers.Where(m => !m.Fixed && Distance(m) <= MarkerGrab).OrderBy(Distance).FirstOrDefault();
    }

    private static Geometry BuildWave(WavePeaks p, double width, double height)
    {
        StreamGeometry g = new();
        using (StreamGeometryContext c = g.Open())
        {
            double mid = height / 2;
            int columns = Math.Max(1, (int)width);
            for (int x = 0; x < columns; x++)
            {
                int from = (int)((long)x * p.Columns / columns), to = Math.Max(from + 1, (int)((long)(x + 1) * p.Columns / columns));
                float lo = 0, hi = 0;
                for (int i = from; i < Math.Min(to, p.Columns); i++)
                {
                    lo = Math.Min(lo, p.Min[i]);
                    hi = Math.Max(hi, p.Max[i]);
                }

                c.BeginFigure(new Point(x + 0.5, mid - (hi * mid)), false, false);
                c.LineTo(new Point(x + 0.5, mid - (lo * mid) + 0.5), true, false);
            }
        }

        g.Freeze();
        return g;
    }
}
