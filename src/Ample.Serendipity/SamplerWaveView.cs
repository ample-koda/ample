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
    private Geometry? wave;
    private double waveWidth;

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
            dragMs = SamplerMarkers.Ms(x, fileMs, ActualWidth);
            InvalidateVisual();
            return;
        }

        Cursor = Grab(x, fileMs) is null ? Cursors.Arrow : Cursors.SizeWE;
    }

    /// <inheritdoc />
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (peaks is null || Grab(e.GetPosition(this).X, peaks.Seconds * 1000) is not { } hit) return;
        dragging = hit;
        dragMs = hit.Ms;
        CaptureMouse();
    }

    /// <inheritdoc />
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (dragging is null) return;
        SamplerMarker moved = dragging;
        dragging = null;
        ReleaseMouseCapture();
        (string path, string text) = SamplerMarkers.Write(moved.Path, dragMs, markers);
        InvalidateVisual();
        Commit?.Invoke(path, text);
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
