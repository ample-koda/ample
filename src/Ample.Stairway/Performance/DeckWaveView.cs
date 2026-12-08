using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Ample.Stairway.Performance;

/// <summary>
/// The waveform of a deck with its beat grid (PF20): the level of what the deck played, placed by its own song frame, a thin line on every beat and a
/// strong one with the bar number on every downbeat, the song's sections as marks on top, and the playhead in the middle. The window shows a few bars before
/// and after the playhead, so two decks stacked show whether their downbeats line up. Drawn by itself (one element, frozen pens and brushes made once).
/// </summary>
public sealed class DeckWaveView : FrameworkElement
{
    private const int Most = 4096;   // the level points it keeps
    private readonly long[] frames = new long[Most];
    private readonly float[] levels = new float[Most];
    private readonly Brush wave;
    private readonly Pen beat;
    private readonly Pen downbeat;
    private readonly Pen playhead;
    private readonly Pen section;
    private readonly Typeface face = new("Segoe UI");
    private int count;
    private int next;
    private LaunchGrid? grid;
    private long now;
    private IReadOnlyList<(string Name, int Bar)> sections = [];
    private double barsShown = 8;
    private readonly Dictionary<int, FormattedText> barLabels = [];   // PF22: a label is made once per bar number, not on every frame
    private readonly Dictionary<string, FormattedText> sectionLabels = [];
    private double dpi = 1.0;

    /// <summary>Initializes a new instance of the <see cref="DeckWaveView"/> class.</summary>
    /// <param name="color">The deck's colour, 0xRRGGBB.</param>
    public DeckWaveView(uint color)
    {
        Color c = Color.FromRgb((byte)(color >> 16), (byte)(color >> 8), (byte)color);
        wave = Frozen(new SolidColorBrush(Color.FromArgb(200, c.R, c.G, c.B)));
        beat = Frozen(new Pen(Frozen(new SolidColorBrush(Color.FromArgb(70, 255, 255, 255))), 1));
        downbeat = Frozen(new Pen(Frozen(new SolidColorBrush(Color.FromArgb(190, 255, 255, 255))), 1.5));
        playhead = Frozen(new Pen(Brushes.White, 2));
        section = Frozen(new Pen(Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0xB0, 0x2E))), 2));
        Height = 80;
    }

    /// <summary>Gets or sets how many bars the window shows (the zoom).</summary>
    public double BarsShown
    {
        get => barsShown;
        set => barsShown = Math.Clamp(double.IsFinite(value) ? value : 8, 1, 64);
    }

    /// <summary>Adds the level the deck played at a frame of its song (call it on every tick).</summary>
    /// <param name="songFrame">The frame of the song that is heard.</param>
    /// <param name="level">Its level, 0 to 1.</param>
    public void Push(long songFrame, float level)
    {
        if (count > 0 && songFrame < frames[(next - 1 + Most) % Most]) count = 0;   // a jump back or a new song: start again
        frames[next] = songFrame;
        levels[next] = float.IsFinite(level) ? Math.Clamp(level, 0, 1) : 0;
        next = (next + 1) % Most;
        count = Math.Min(Most, count + 1);
    }

    /// <summary>Shows the deck at a moment.</summary>
    /// <param name="launchGrid">The bars and beats of its song.</param>
    /// <param name="songFrame">The frame that is heard (the playhead).</param>
    /// <param name="marks">The song's sections, by their first bar.</param>
    public void Show(LaunchGrid? launchGrid, long songFrame, IReadOnlyList<(string Name, int Bar)> marks)
    {
        grid = launchGrid;
        now = songFrame;
        sections = marks ?? [];
        InvalidateVisual();
    }

    /// <summary>Forgets the levels (another song on the deck).</summary>
    public void Clear()
    {
        count = 0;
        next = 0;
        InvalidateVisual();
    }

    /// <inheritdoc />
    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        double w = ActualWidth, h = ActualHeight;
        if (w < 20 || h < 10 || grid is not { } g || g.FramesPerBar <= 0) return;
        double scale = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (scale != dpi)
        {
            dpi = scale;
            barLabels.Clear();
            sectionLabels.Clear();
        }

        double span = barsShown * g.FramesPerBar, from = now - (span / 2), mid = h / 2;
        double X(double frame) => (frame - from) / span * w;

        // the level, one column a point, placed by its frame
        for (int k = 0; k < count; k++)
        {
            int i = (next - count + k + Most) % Most;
            double x = X(frames[i]);
            if (x < 0 || x > w) continue;
            double half = Math.Max(1, levels[i] * (mid - 4));
            drawingContext.DrawRectangle(wave, null, new Rect(x, mid - half, 2, half * 2));
        }

        // the beat grid: every beat thin, every downbeat strong with its bar number
        double perBeat = g.FramesPerBar / Math.Max(1, g.BeatsPerBar);
        foreach (GridLine line in BandWaveform.Grid((long)Math.Max(0, from), (long)(from + span), 0, perBeat, (int)Math.Round(g.BeatsPerBar)))
        {
            double x = X(line.Frame);
            drawingContext.DrawLine(line.Downbeat ? downbeat : beat, new Point(x, 0), new Point(x, h));
            if (!line.Downbeat) continue;
            if (!barLabels.TryGetValue(line.Bar, out FormattedText? label))
            {
                if (barLabels.Count > 512) barLabels.Clear();
                barLabels[line.Bar] = label = new(line.Bar.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, 9, Brushes.White, dpi);
            }

            drawingContext.DrawText(label, new Point(x + 2, 1));
        }

        // the sections: an amber mark and its name at its first bar
        foreach ((string name, int bar) in sections)
        {
            double x = X((bar - 1) * (double)g.FramesPerBar);
            if (x < 0 || x > w) continue;
            drawingContext.DrawLine(section, new Point(x, h - 12), new Point(x, h));
            if (!sectionLabels.TryGetValue(name, out FormattedText? label))
            {
                if (sectionLabels.Count > 128) sectionLabels.Clear();
                sectionLabels[name] = label = new(name, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, 10, section.Brush, dpi);
            }

            drawingContext.DrawText(label, new Point(x + 3, h - 14));
        }

        drawingContext.DrawLine(playhead, new Point(w / 2, 0), new Point(w / 2, h));
    }

    private static T Frozen<T>(T freezable)
        where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }
}
