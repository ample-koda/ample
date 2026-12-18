using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Ample.Serendipity;

/// <summary>
/// The patterns view of a drums or guitar block (plan/native-studio-gaps.md I2, the web's <c>web/app/patternview.js</c> and <c>section-timeline.js</c>): the step editor of
/// Properties in a window of its own, wide enough for long grids, with the patterns, the sections of the song as a timeline, the voices and their lanes. It follows the song:
/// every change (here, in Properties or in the text) draws it again.
/// </summary>
public sealed class PatternsViewWindow : Window
{
    private readonly SongDocument song;
    private readonly string block;
    private readonly Border host = new();
    private readonly SectionTimeline timeline = new();
    private readonly DispatcherTimer pause = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private bool arrange;   // the sections of the song shown under the bar of the rack

    /// <summary>Initializes a new instance of the <see cref="PatternsViewWindow"/> class.</summary>
    /// <param name="song">The song.</param>
    /// <param name="block">The drums or guitar block.</param>
    public PatternsViewWindow(SongDocument song, string block)
    {
        this.song = song ?? throw new ArgumentNullException(nameof(song));
        this.block = block;
        Title = "Patterns of " + block;
        Width = 980;
        Height = 460;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        AutomationProperties.SetName(this, "Patterns of " + block);
        DockPanel root = new();
        DockPanel.SetDock(timeline, Dock.Top);
        root.Children.Add(timeline);
        root.Children.Add(host);
        Content = root;
        pause.Tick += (_, _) =>
        {
            pause.Stop();
            Draw();
        };
        void Changed()
        {
            pause.Stop();
            pause.Start();   // the song is checked after a change; the view is drawn from the newest parse a moment later
        }

        song.TextChanged += Changed;
        Closed += (_, _) => song.TextChanged -= Changed;
        timeline.SectionChosen += name =>
        {
            song.ChoosePattern(block, name);
            Draw();
        };
        Loaded += (_, _) => Draw();
    }

    private void Draw()
    {
        if (song.StepContext(block) is not { } made)
        {
            host.Child = new TextBlock { Text = $"{block} is not a drums or guitar block of the song any more.", Margin = new Thickness(12) };
            return;
        }

        host.Child = made.Drums
            ? StepEditors.Rack(made.Context, Draw, arrange, () => { arrange = !arrange; Draw(); })
            : new ScrollViewer { Content = StepEditors.Strum(made.Context), HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        (IReadOnlyList<PatternSection> sections, _) = DrumPatternSet.ParseSong(made.Context.Value("song"));
        timeline.Show(sections, StepEditors.ChosenPattern(made.Context.Key), made.Bars);
    }
}

/// <summary>
/// The sections of the song of a drums block as a timeline over its bars (I2, the web's <c>section-timeline.js</c>): a band per section as wide as its bars, the chosen
/// pattern's bands lit, the bars after the song repeating it dimmed; a click on a band shows its pattern.
/// </summary>
public sealed class SectionTimeline : FrameworkElement
{
    private const double BarWidth = 22;
    private const double Lane = 26;
    private IReadOnlyList<PatternSection> sections = [];
    private string current = DrumPatternSet.Main;
    private int bars = 16;

    /// <summary>Initializes a new instance of the <see cref="SectionTimeline"/> class.</summary>
    public SectionTimeline()
    {
        Height = Lane + 14;
        Margin = new Thickness(12, 8, 12, 4);
        HorizontalAlignment = HorizontalAlignment.Left;
        AutomationProperties.SetName(this, "Section timeline");
    }

    /// <summary>Raised when a band is clicked: the pattern it plays.</summary>
    public event Action<string>? SectionChosen;

    /// <summary>Shows sections.</summary>
    /// <param name="list">The sections.</param>
    /// <param name="chosen">The pattern the grid shows.</param>
    /// <param name="blockBars">The bars of the block.</param>
    public void Show(IReadOnlyList<PatternSection> list, string chosen, int blockBars)
    {
        sections = list ?? [];
        current = chosen;
        bars = Math.Clamp(blockBars, 1, 512);
        Width = (bars * BarWidth) + 2;
        AutomationProperties.SetItemStatus(this, string.Join(", ", DrumPatternSet.Ranges(sections).Select(r => $"{r.Section.Name} bars {r.Start} to {r.Start + r.Section.Bars - 1}")));
        InvalidateVisual();
    }

    /// <summary>The section under a bar of the block (1 first), as the engine plays it (the song repeats), or null without sections.</summary>
    /// <param name="list">The sections.</param>
    /// <param name="bar">The bar.</param>
    public static string? NameAt(IReadOnlyList<PatternSection> list, int bar) =>
        list is null || list.Count == 0 ? null : DrumPatternSet.NameAtBar(list, bar - 1);

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonDown(System.Windows.Input.MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseLeftButtonDown(e);
        int bar = (int)Math.Floor(e.GetPosition(this).X / BarWidth) + 1;
        if (NameAt(sections, bar) is { } name) SectionChosen?.Invoke(name);
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnRender(System.Windows.Media.DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        double dpi = System.Windows.Media.VisualTreeHelper.GetDpi(this).PixelsPerDip;
        System.Windows.Media.Typeface face = new("Segoe UI");
        drawingContext.DrawRectangle(EffectPlot.Paint(0x25, 0x25, 0x26), null, new Rect(0, 0, ActualWidth, Lane));
        if (sections.Count == 0)
        {
            drawingContext.DrawText(new System.Windows.Media.FormattedText("No sections: the pattern plays on every bar.", System.Globalization.CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, face, 11, EffectPlot.Paint(0x9D, 0x9D, 0x9D), dpi), new Point(6, 6));
            return;
        }

        long total = sections.Sum(s => (long)s.Bars);
        for (long start = 0; start < bars; start += Math.Max(1, total))
        {
            foreach ((int _, PatternSection s, int at) in DrumPatternSet.Ranges(sections))
            {
                double x = (start + at - 1) * BarWidth;
                if (x >= bars * BarWidth) break;
                double w = Math.Min(s.Bars * BarWidth, (bars * BarWidth) - x);
                bool lit = s.Name == current;
                drawingContext.PushOpacity(start == 0 ? 1 : 0.45);   // the bars where the song repeats
                System.Windows.Media.Brush fill = lit ? EffectPlot.Paint(0x00, 0x7A, 0xCC) : EffectPlot.Paint(0x3A, 0x3A, 0x40);
                drawingContext.DrawRectangle(fill, new System.Windows.Media.Pen(EffectPlot.Paint(0x1E, 0x1E, 0x1E), 1), new Rect(x, 2, w, Lane - 4));
                drawingContext.PushClip(new System.Windows.Media.RectangleGeometry(new Rect(x, 2, w, Lane - 4)));
                drawingContext.DrawText(new System.Windows.Media.FormattedText(s.Name == DrumPatternSet.Main ? "main" : s.Name, System.Globalization.CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight, face, 11, EffectPlot.Paint(0xF1, 0xF1, 0xF1), dpi), new Point(x + 4, 6));
                drawingContext.Pop();
                drawingContext.Pop();
            }
        }

        for (int b = 0; b < bars; b += 4)
        {
            drawingContext.DrawText(new System.Windows.Media.FormattedText((b + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), System.Globalization.CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, face, 9, EffectPlot.Paint(0x9D, 0x9D, 0x9D), dpi), new Point(b * BarWidth, Lane + 1));
        }
    }
}
