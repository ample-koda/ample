using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Ample.Stairway.Performance;

/// <summary>One stretch of the song on the stage: its name, where it lies in the song (0 to 1) and whether it is the one that plays.</summary>
/// <param name="Name">The name.</param>
/// <param name="From">Where it starts, 0 to 1.</param>
/// <param name="To">Where it ends, 0 to 1.</param>
/// <param name="Current">Whether it plays now.</param>
public readonly record struct StageSection(string Name, double From, double To, bool Current);

/// <summary>What the stage shows (PF8): one value made by the Perform screen from the state of the set, so the stage reads and never changes anything.</summary>
public sealed record StageState
{
    /// <summary>Gets the song name on the top line.</summary>
    public string Title { get; init; } = string.Empty;

    /// <summary>Gets the scene that plays, in big letters.</summary>
    public string Scene { get; init; } = string.Empty;

    /// <summary>Gets the name of what plays on deck A.</summary>
    public string DeckA { get; init; } = "—";

    /// <summary>Gets the line under it (the lanes).</summary>
    public string DeckADetail { get; init; } = string.Empty;

    /// <summary>Gets the line at the foot of deck A: what comes next.</summary>
    public string NextOnA { get; init; } = string.Empty;

    /// <summary>Gets the name of what comes in on deck B.</summary>
    public string DeckB { get; init; } = "—";

    /// <summary>Gets the line under it.</summary>
    public string DeckBDetail { get; init; } = string.Empty;

    /// <summary>Gets the line at the foot of deck B (queued, comes in on bar N).</summary>
    public string QueuedB { get; init; } = string.Empty;

    /// <summary>Gets the clock, <c>17.3</c>.</summary>
    public string Clock { get; init; } = "1.1";

    /// <summary>Gets the line under the clock (BAR . BEAT . BPM).</summary>
    public string ClockNote { get; init; } = string.Empty;

    /// <summary>Gets the kick of the beat, 0 to 1 (the scene name, the ring and the glow breathe with it).</summary>
    public double Pulse { get; init; }

    /// <summary>Gets the flash of a drop, 0 to 1.</summary>
    public double Flash { get; init; }

    /// <summary>Gets the beat dots.</summary>
    public IReadOnlyList<bool> Dots { get; init; } = [];

    /// <summary>Gets the bars to go to the next thing that comes in (0 when nothing is queued).</summary>
    public int BarsToGo { get; init; }

    /// <summary>Gets the line about what comes in: <c>HOOK DROPS ON BAR 19</c>, or empty.</summary>
    public string Drop { get; init; } = string.Empty;

    /// <summary>Gets the crossfader, 0 only A and 1 only B.</summary>
    public double Crossfader { get; init; } = 0.5;

    /// <summary>Gets the recent peaks of deck A (the scrolling waveform), newest last, each 0 to 1.</summary>
    public IReadOnlyList<float> WaveA { get; init; } = [];

    /// <summary>Gets the recent peaks of deck B.</summary>
    public IReadOnlyList<float> WaveB { get; init; } = [];

    /// <summary>Gets the sections of the song.</summary>
    public IReadOnlyList<StageSection> Sections { get; init; } = [];

    /// <summary>Gets how far the song has played, 0 to 1.</summary>
    public double Progress { get; init; }

    /// <summary>Gets the master level, left and right, 0 to 1.</summary>
    public (double Left, double Right) Level { get; init; }
}

/// <summary>
/// The stage view (PF8, mockup <c>v2-stage.png</c>): chromeless and read-only, for the audience and a camera. The scene in big gradient letters, deck A now playing, deck B coming in,
/// the bar.beat clock, the countdown ring, the line about what drops, the beat dots, the crossfader, the sections with the song's progress and the master meter. A window of its own
/// (owner default): F11 makes it fullscreen, and it is dragged to a second monitor like any window; Esc leaves fullscreen, then closes it.
/// </summary>
public sealed class StageWindow : Window
{
    private readonly TextBlock title = new() { FontSize = 14, Foreground = PerformancePalette.Muted, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 0) };
    private readonly TextBlock scene = new() { FontSize = 72, FontWeight = FontWeights.ExtraBold, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock nameA = new() { FontSize = 48, FontWeight = FontWeights.ExtraBold, Foreground = PerformancePalette.Text, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock detailA = new() { FontSize = 18, Foreground = PerformancePalette.Muted, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock footA = new() { FontSize = 22, FontWeight = FontWeights.Bold, Foreground = PerformancePalette.Cyan, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock nameB = new() { FontSize = 48, FontWeight = FontWeights.ExtraBold, Foreground = PerformancePalette.Text, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock detailB = new() { FontSize = 18, Foreground = PerformancePalette.Muted, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock footB = new() { FontSize = 22, FontWeight = FontWeights.Bold, Foreground = PerformancePalette.Amber, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock clock = new()
    {
        FontSize = 96,
        FontWeight = FontWeights.ExtraBold,
        Foreground = PerformancePalette.Cyan,
        FontFamily = new FontFamily("Consolas"),
        HorizontalAlignment = HorizontalAlignment.Center
    };
    private readonly TextBlock clockNote = new() { FontSize = 15, Foreground = PerformancePalette.Muted, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock drop = new()
    {
        FontSize = 26,
        FontWeight = FontWeights.ExtraBold,
        Foreground = PerformancePalette.Amber,
        HorizontalAlignment = HorizontalAlignment.Center,
        Margin = new Thickness(0, 10, 0, 6)
    };
    private readonly BeatDotsView dots = new() { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 8) };
    private readonly WaveView waveA = new(0xFF4FB8);
    private readonly WaveView waveB = new(0x2DE2FF);
    private readonly CountdownRing ring = new() { Width = 230, Height = 230, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly FaderView fader = new() { Height = 30, Margin = new Thickness(40, 8, 40, 0) };
    private readonly SectionsView sections = new() { Height = 44 };
    private readonly StageMeterView meter = new() { Height = 16 };
    private readonly Border flash = new() { Background = PerformancePalette.Solid(0xFF4FB8, 255), Opacity = 0, IsHitTestVisible = false };
    private readonly ScaleTransform sceneScale = new(1, 1);
    private readonly ScaleTransform ringScale = new(1, 1);
    private readonly RadialGradientBrush glow = new(Color.FromRgb(0x2A, 0x10, 0x4C), Color.FromRgb(0x0C, 0x06, 0x18)) { Center = new Point(0.5, 0.4), RadiusX = 0.9, RadiusY = 0.9 };
    private WindowState lastState = WindowState.Normal;

    /// <summary>Initializes a new instance of the <see cref="StageWindow"/> class.</summary>
    public StageWindow()
    {
        Title = "Stage";
        Width = 1600;
        Height = 900;
        MinWidth = 800;
        MinHeight = 450;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.CanResizeWithGrip;
        Background = glow;
        scene.RenderTransform = sceneScale;
        scene.RenderTransformOrigin = new Point(0.5, 0.5);
        ring.RenderTransform = ringScale;
        ring.RenderTransformOrigin = new Point(0.5, 0.5);
        Foreground = PerformancePalette.Text;
        FontFamily = new FontFamily("Segoe UI");
        AutomationProperties.SetName(this, "Stage");
        AutomationProperties.SetAutomationId(clock, "StageClock");
        AutomationProperties.SetAutomationId(scene, "StageScene");
        scene.Foreground = new LinearGradientBrush(Color.FromRgb(0x9A, 0x6F, 0xE0), Color.FromRgb(0xE8, 0xA0, 0xD8), 0);
        MouseLeftButtonDown += (_, e) =>
        {
            if (WindowState == WindowState.Normal && e.ButtonState == MouseButtonState.Pressed) DragMove();   // dragged to a second monitor like any window
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F11) ToggleFullscreen();
            else if (e.Key == Key.Escape) EscapePressed();
            else return;
            e.Handled = true;
        };
        Content = MakeContent();
    }

    /// <summary>Gets whether the stage fills the screen.</summary>
    public bool IsFullscreen => WindowState == WindowState.Maximized;

    /// <summary>Switches fullscreen on and off (F11).</summary>
    public void ToggleFullscreen()
    {
        if (WindowState == WindowState.Maximized)
        {
            WindowState = lastState;
            ResizeMode = ResizeMode.CanResizeWithGrip;
        }
        else
        {
            lastState = WindowState;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
        }
    }

    /// <summary>Esc: leaves fullscreen first, then closes the stage.</summary>
    public void EscapePressed()
    {
        if (IsFullscreen) ToggleFullscreen();
        else Close();
    }

    /// <summary>Shows a state.</summary>
    /// <param name="state">What the stage shows.</param>
    public void Show(StageState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        title.Text = (state.Title.Length == 0 ? "AMPLE" : state.Title.ToUpperInvariant()) + "  ·  LIVE ON AMPLE";
        scene.Text = state.Scene.ToUpperInvariant();
        nameA.Text = state.DeckA.ToUpperInvariant();
        detailA.Text = state.DeckADetail;
        footA.Text = state.NextOnA;
        nameB.Text = state.DeckB.ToUpperInvariant();
        detailB.Text = state.DeckBDetail;
        footB.Text = state.QueuedB;
        clock.Text = state.Clock;
        clockNote.Text = state.ClockNote;
        drop.Text = state.Drop;
        dots.Show(state.Dots);
        ring.Show(state.BarsToGo);
        waveA.Show(state.WaveA);
        waveB.Show(state.WaveB);
        fader.Show(state.Crossfader);
        sections.Show(state.Sections, state.Progress);
        meter.Show(state.Level.Left, state.Level.Right);
        double p = Math.Clamp(state.Pulse, 0, 1);
        sceneScale.ScaleX = sceneScale.ScaleY = 1 + (0.07 * p);
        ringScale.ScaleX = ringScale.ScaleY = 1 + (0.05 * p);
        glow.RadiusX = glow.RadiusY = 0.9 + (0.18 * p);
        flash.Opacity = 0.45 * Math.Clamp(state.Flash, 0, 1);
    }

    private UIElement MakeContent()
    {
        Grid root = new() { Margin = new Thickness(40, 0, 40, 24) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(scene, 1);
        Grid body = new();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        UIElement deckA = Deck("DECK A · NOW PLAYING", 0xFF4FB8, false, nameA, detailA, waveA, footA);
        UIElement deckB = Deck("DECK B · COMING IN", 0x2DE2FF, true, nameB, detailB, waveB, footB);
        Grid.SetColumn(deckB, 2);
        StackPanel middle = new() { VerticalAlignment = VerticalAlignment.Center };
        middle.Children.Add(clock);
        middle.Children.Add(clockNote);
        middle.Children.Add(new Border { Height = 12 });
        middle.Children.Add(ring);
        middle.Children.Add(drop);
        middle.Children.Add(dots);
        middle.Children.Add(fader);
        middle.Children.Add(new TextBlock
        {
            Text = "A                 CROSSFADER                 B",
            FontSize = 11,
            Foreground = PerformancePalette.Muted,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 4, 0, 0)
        });
        Grid.SetColumn(middle, 1);
        body.Children.Add(deckA);
        body.Children.Add(middle);
        body.Children.Add(deckB);
        Grid.SetRow(body, 2);
        StackPanel foot = new() { Margin = new Thickness(0, 12, 0, 0) };
        foot.Children.Add(new TextBlock { Text = "SONG", FontSize = 11, Foreground = PerformancePalette.Muted, Margin = new Thickness(0, 0, 0, 2) });
        foot.Children.Add(sections);
        foot.Children.Add(new TextBlock { Text = "MASTER", FontSize = 11, Foreground = PerformancePalette.Muted, Margin = new Thickness(0, 10, 0, 2) });
        foot.Children.Add(meter);
        Grid.SetRow(foot, 3);
        StackPanel head = new();
        head.Children.Add(title);
        root.Children.Add(head);
        root.Children.Add(scene);
        root.Children.Add(body);
        root.Children.Add(foot);
        Grid.SetRowSpan(flash, 4);
        root.Children.Add(flash);   // the flash of a drop lies over everything and lets the clicks through
        return root;
    }

    private static Border Deck(string caption, uint color, bool dashed, TextBlock name, TextBlock detail, WaveView wave, TextBlock foot)
    {
        StackPanel inner = new() { Margin = new Thickness(28, 22, 28, 22) };
        inner.Children.Add(new TextBlock { Text = caption, FontSize = 13, Foreground = PerformancePalette.Solid(color) });
        inner.Children.Add(name);
        inner.Children.Add(detail);
        wave.Height = 190;
        wave.Margin = new Thickness(0, 22, 0, 22);
        inner.Children.Add(wave);
        inner.Children.Add(foot);
        Grid frame = new();
        System.Windows.Shapes.Rectangle edge = new() { RadiusX = 22, RadiusY = 22, Stroke = PerformancePalette.Solid(color), StrokeThickness = 2.5, IsHitTestVisible = false };
        if (dashed) edge.StrokeDashArray = [5, 3];
        foreach (System.Windows.Shapes.Rectangle ring in PerformanceGlow.Rings(color, 22, !dashed)) frame.Children.Add(ring);
        frame.Children.Add(edge);
        frame.Children.Add(inner);
        return new Border
        {
            CornerRadius = new CornerRadius(22),
            Margin = new Thickness(0, 12, 0, 0),
            Background = PerformancePalette.Solid(color, 26),
            Child = frame,
        };
    }
}

/// <summary>A scrolling waveform made of the recent peaks of a deck (PF8): mirrored bars, the newest on the right, the playhead in the middle.</summary>
public sealed class WaveView(uint color) : FrameworkElement
{
    private IReadOnlyList<float> peaks = [];

    /// <summary>Shows the peaks.</summary>
    /// <param name="recent">The recent peaks, newest last.</param>
    public void Show(IReadOnlyList<float> recent)
    {
        peaks = recent;
        InvalidateVisual();
    }

    /// <inheritdoc />
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 20 || h < 10) return;
        Color c = Color.FromRgb((byte)(color >> 16), (byte)(color >> 8), (byte)color);
        double step = 6, mid = h / 2;
        int count = (int)(w / step);
        for (int i = 0; i < count; i++)
        {
            int at = peaks.Count - count + i;
            float p = at >= 0 && at < peaks.Count ? Math.Clamp(peaks[at], 0, 1) : 0;
            double half = Math.Max(2, p * (h / 2 - 4));
            double fade = 0.35 + (0.65 * i / Math.Max(1, count - 1));
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb((byte)(255 * fade), c.R, c.G, c.B)), null, new Rect(i * step, mid - half, step - 2, half * 2), 1.5, 1.5);
        }

        dc.DrawLine(new Pen(Brushes.White, 1.5), new Point(w * 0.55, 0), new Point(w * 0.55, h));
    }
}

/// <summary>The countdown ring of the stage (PF8): the bars to go in the middle and a ring that is full at 4 bars to go and empties towards the bar it comes in on.</summary>
public sealed class CountdownRing : FrameworkElement
{
    private int bars;

    /// <summary>Shows the bars to go.</summary>
    /// <param name="barsToGo">The bars (0 shows a quiet ring).</param>
    public void Show(int barsToGo)
    {
        if (barsToGo == bars) return;
        bars = barsToGo;
        InvalidateVisual();
    }

    /// <summary>The part of the ring that is lit for the bars to go (full at 4 or more).</summary>
    /// <param name="barsToGo">The bars.</param>
    /// <returns>0 to 1.</returns>
    public static double Fill(int barsToGo) => Math.Clamp(barsToGo / 4.0, 0, 1);

    /// <inheritdoc />
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight, r = Math.Min(w, h) / 2 - 12;
        Point middle = new(w / 2, h / 2);
        dc.DrawEllipse(Brushes.Transparent, new Pen(PerformancePalette.Solid(0xFFFFFF, 30), 14), middle, r, r);
        double fraction = Fill(bars);
        if (fraction > 0.001)
        {
            double angle = Math.Min(fraction, 0.9999) * 2 * Math.PI;
            Point start = new(middle.X, middle.Y - r), end = new(middle.X + (r * Math.Sin(angle)), middle.Y - (r * Math.Cos(angle)));
            StreamGeometry arc = new();
            using (StreamGeometryContext g = arc.Open())
            {
                g.BeginFigure(start, false, false);
                g.ArcTo(end, new Size(r, r), 0, angle > Math.PI, SweepDirection.Clockwise, true, false);
            }

            arc.Freeze();
            dc.DrawGeometry(null, new Pen(PerformancePalette.Amber, 14) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, arc);
        }

        FormattedText number = new(bars > 0 ? bars.ToString(CultureInfo.InvariantCulture) : "—", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.ExtraBold, FontStretches.Normal), 84, PerformancePalette.Text, 1.25);
        dc.DrawText(number, new Point(middle.X - (number.Width / 2), middle.Y - 58));
        FormattedText label = new(bars == 1 ? "BAR TO GO" : "BARS TO GO", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 13, PerformancePalette.Amber, 1.25);
        dc.DrawText(label, new Point(middle.X - (label.Width / 2), middle.Y + 38));
    }
}

/// <summary>The crossfader of the stage (read-only): a line from pink to cyan and a white knob.</summary>
public sealed class FaderView : FrameworkElement
{
    private double place = 0.5;

    /// <summary>Shows the place of the fader.</summary>
    /// <param name="position">0 only A, 1 only B.</param>
    public void Show(double position)
    {
        place = Math.Clamp(position, 0, 1);
        InvalidateVisual();
    }

    /// <inheritdoc />
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, y = ActualHeight / 2;
        LinearGradientBrush line = new(Color.FromRgb(0xFF, 0x4F, 0xB8), Color.FromRgb(0x2D, 0xE2, 0xFF), 0);
        dc.DrawRoundedRectangle(line, null, new Rect(0, y - 4, w, 8), 4, 4);
        dc.DrawEllipse(Brushes.White, null, new Point(8 + (place * (w - 16)), y), 12, 12);
    }
}

/// <summary>The sections of the song as the stage shows them (PF8): a bar cut into the sections, the part that has played filled, the section that plays brighter, the names above.</summary>
public sealed class SectionsView : FrameworkElement
{
    private IReadOnlyList<StageSection> list = [];
    private double progress;

    /// <summary>Shows the sections.</summary>
    /// <param name="sections">The sections.</param>
    /// <param name="played">How far the song has played, 0 to 1.</param>
    public void Show(IReadOnlyList<StageSection> sections, double played)
    {
        list = sections;
        progress = Math.Clamp(played, 0, 1);
        InvalidateVisual();
    }

    /// <inheritdoc />
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, top = 20, h = 14;
        dc.DrawRoundedRectangle(PerformancePalette.Solid(0xFFFFFF, 24), null, new Rect(0, top, w, h), 7, 7);
        dc.DrawRoundedRectangle(new LinearGradientBrush(Color.FromRgb(0x9A, 0x6F, 0xE0), Color.FromRgb(0xFF, 0x4F, 0xB8), 0), null, new Rect(0, top, w * progress, h), 7, 7);
        foreach (StageSection s in list)
        {
            double x = w * s.From;
            if (s.From > 0) dc.DrawLine(new Pen(PerformancePalette.Back, 2), new Point(x, top), new Point(x, top + h));
            FormattedText name = new(s.Name.ToUpperInvariant(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 11, s.Current ? PerformancePalette.Text
                : PerformancePalette.Muted, 1.25);
            dc.DrawText(name, new Point(x + 2, 0));
        }
    }
}

/// <summary>The master meter of the stage: a long bar of segments (lime, amber, pink) for the louder of the two sides.</summary>
public sealed class StageMeterView : FrameworkElement
{
    /// <summary>The number of segments.</summary>
    public const int SegmentCount = 24;

    private double level;

    /// <summary>Shows the level.</summary>
    /// <param name="left">The left side, 0 to 1.</param>
    /// <param name="right">The right side, 0 to 1.</param>
    public void Show(double left, double right)
    {
        level = Math.Clamp(Math.Max(left, right), 0, 1);
        InvalidateVisual();
    }

    /// <inheritdoc />
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight, gap = 6, seg = (w - ((SegmentCount - 1) * gap)) / SegmentCount;
        for (int i = 0; i < SegmentCount; i++)
        {
            bool lit = (i + 1) / (double)SegmentCount <= level + 0.0001;
            Brush color = i >= SegmentCount * 0.9 ? PerformancePalette.Pink : i >= SegmentCount * 0.6 ? PerformancePalette.Amber : PerformancePalette.Lime;
            dc.DrawRoundedRectangle(lit ? color : PerformancePalette.Solid(0xFFFFFF, 26), null, new Rect(i * (seg + gap), 0, seg, h), 2, 2);
        }
    }
}
