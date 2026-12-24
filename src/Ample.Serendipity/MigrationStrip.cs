using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>
/// The strip of the migration dialog: the song over its length in bars in a recessed well, its waveform once the full analysis made one, the bars where the old
/// and the new sound differ lit by how much (known after the full analysis, or for the range an A/B played), and the range of the A/B. A drag sets the range
/// (at most 32 bars); a click on a lit bar picks its run of differing bars.
/// </summary>
public sealed class MigrationStrip : FrameworkElement
{
    private static readonly Brush FallbackAudible = StaticFrozen.Of(new SolidColorBrush(Color.FromRgb(0xF4, 0x87, 0x71)));
    private static readonly Brush FallbackQuiet = StaticFrozen.Of(new SolidColorBrush(Color.FromRgb(0xFF, 0xB3, 0x2E)));
    private static readonly Brush FallbackMuted = StaticFrozen.Of(new SolidColorBrush(Color.FromRgb(0x9D, 0x9D, 0x9D)));
    private static readonly Brush FallbackAccent = StaticFrozen.Of(new SolidColorBrush(Color.FromRgb(0x00, 0x7A, 0xCC)));

    private int anchor;
    private bool moved;

    /// <summary>Initializes a new instance of the <see cref="MigrationStrip"/> class.</summary>
    public MigrationStrip()
    {
        Height = 64;
        Cursor = Cursors.IBeam;
        Focusable = false;
        ToolTip = "Drag to choose the bars of the A/B (at most 32). Click a lit part to choose it.";
    }

    /// <summary>Raised when a drag or a click set a new range.</summary>
    public event Action<int, int>? RangeChanged;

    /// <summary>Gets or sets the bars of the song.</summary>
    public int Bars { get; set; } = 1;

    /// <summary>Gets the first bar of the range.</summary>
    public int From { get; private set; } = 1;

    /// <summary>Gets the last bar of the range.</summary>
    public int To { get; private set; } = 1;

    /// <summary>Gets or sets the waveform (peaks over the song), or null before the full analysis.</summary>
    public float[]? Peaks { get; set; }

    /// <summary>Gets the peak of the difference per bar in dBFS, null where nothing was compared (bar 1 first).</summary>
    public double?[] Known { get; private set; } = [];

    /// <summary>Sets the range without a drag (from the bar boxes).</summary>
    /// <param name="from">The first bar.</param>
    /// <param name="to">The last bar.</param>
    public void SetRange(int from, int to)
    {
        From = Math.Clamp(from, 1, Math.Max(1, Bars));
        To = Math.Clamp(to, From, Math.Max(1, Bars));
        InvalidateVisual();
    }

    /// <summary>Records the peak of the difference for bars from <paramref name="firstBar"/> on.</summary>
    /// <param name="peakPerBar">The peak per bar in dBFS.</param>
    /// <param name="firstBar">The bar of the first value.</param>
    public void Mark(IReadOnlyList<double> peakPerBar, int firstBar)
    {
        ArgumentNullException.ThrowIfNull(peakPerBar);
        if (Known.Length < Bars) Known = [.. Known, .. new double?[Bars - Known.Length]];
        for (int i = 0; i < peakPerBar.Count; i++)
        {
            int bar = firstBar + i - 1;
            if (bar >= 0 && bar < Known.Length) Known[bar] = peakPerBar[i];
        }

        InvalidateVisual();
    }

    /// <summary>A click on a bar: a lit bar picks its run, any other bar a range of one bar.</summary>
    /// <param name="bar">The bar (from 1).</param>
    public void Click(int bar)
    {
        (From, To) = MigrationSoundInfo.RunAt(Known, bar) ?? MigrationSoundInfo.Drag(bar, bar, Bars);
        InvalidateVisual();
        RangeChanged?.Invoke(From, To);
    }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        double w = ActualWidth, h = ActualHeight, bar = (w - 4) / Math.Max(1, Bars);
        Skin.DrawInset(drawingContext, new Rect(0, 0, w, h));
        drawingContext.PushClip(new RectangleGeometry(new Rect(2, 2, w - 4, h - 4), 4, 4));
        for (int i = 0; i < Known.Length && i < Bars; i++)
        {
            if (Known[i] is not { } peak) continue;
            DifferenceLevel level = MigrationSoundInfo.Level(peak);
            int start = i;   // one rectangle per run of one level, so no seams between the bars
            while (i + 1 < Known.Length && i + 1 < Bars && Known[i + 1] is { } next && MigrationSoundInfo.Level(next) == level) i++;
            Rect run = new(2 + (start * bar), 2, Math.Max(1, (i - start + 1) * bar), h - 4);
            if (level == DifferenceLevel.None)
            {
                drawingContext.PushOpacity(0.7);   // the same: a quiet line, not the colour of the range
                drawingContext.DrawRectangle(Theme("Muted", FallbackMuted), null, new Rect(run.X, h - 5, run.Width, 2));
                drawingContext.Pop();
                continue;
            }

            drawingContext.PushOpacity(level switch { DifferenceLevel.Audible => 0.55, DifferenceLevel.Quiet => 0.4, _ => 0.25 });
            Brush fill = level switch
            {
                DifferenceLevel.Audible => Theme("Error", FallbackAudible),
                DifferenceLevel.Quiet => Theme("Warning", FallbackQuiet),
                _ => Theme("Muted", FallbackMuted),
            };
            drawingContext.DrawRectangle(fill, null, run);
            drawingContext.Pop();
        }

        if (Peaks is { Length: > 0 } peaks)
        {
            double column = (w - 4) / peaks.Length;
            Brush wave = Theme("Text", FallbackMuted);
            drawingContext.PushOpacity(0.55);
            for (int i = 0; i < peaks.Length; i++)
            {
                double half = Math.Max(0.5, peaks[i] * (h - 14) / 2);
                drawingContext.DrawRectangle(wave, null, new Rect(2 + (i * column), (h / 2) - half, Math.Max(1, column), 2 * half));
            }

            drawingContext.Pop();
        }

        Brush accent = Theme("Accent", FallbackAccent);
        Rect range = new(2 + ((From - 1) * bar), 2.5, (To - From + 1) * bar, h - 5);
        drawingContext.PushOpacity(0.22);
        drawingContext.DrawRectangle(accent, null, range);
        drawingContext.Pop();
        drawingContext.DrawRoundedRectangle(null, new Pen(accent, 1.5), range, 2, 2);
        drawingContext.Pop();
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        anchor = BarAt(e.GetPosition(this).X);
        moved = false;
        CaptureMouse();
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (!IsMouseCaptured) return;
        int bar = BarAt(e.GetPosition(this).X);
        if (bar == anchor && !moved) return;
        moved = true;
        (From, To) = MigrationSoundInfo.Drag(anchor, bar, Bars);
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (!IsMouseCaptured) return;
        ReleaseMouseCapture();
        if (!moved) Click(anchor);
        else RangeChanged?.Invoke(From, To);
    }

    private int BarAt(double x) => Math.Clamp((int)((x - 2) / Math.Max(1, ActualWidth - 4) * Math.Max(1, Bars)) + 1, 1, Math.Max(1, Bars));

    private Brush Theme(string key, Brush fallback) => TryFindResource(key) as Brush ?? fallback;
}
