using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Ample.Serendipity;

/// <summary>
/// The patterns view of a drums block (a guitar has the Patterns panel, <see cref="StrumPanel"/>; the web's
/// <c>web/app/patternview.js</c> and <c>section-timeline.js</c>): the step editor of Properties in a window of its own, wide enough for
/// long grids, with the patterns, the sections of the song as a timeline, the voices and their lanes. It follows the song: every change
/// (here, in Properties or in the text) draws it again.
/// </summary>
public sealed class PatternsViewWindow : Window
{
    private readonly SongDocument song;
    private readonly string block;
    private readonly Border host = new();
    private readonly SectionTimeline timeline = new();
    private ChannelRackView? rack;
    private string shown = DrumPatternSet.Main;
    private int barSteps = 16;
    private bool looping, waiting;
    private bool arrange;   // the sections of the song shown under the bar of the rack

    /// <summary>Initializes a new instance of the <see cref="PatternsViewWindow"/> class.</summary>
    /// <param name="song">The song.</param>
    /// <param name="block">The drums block; a guitar has the Patterns panel (<see cref="StrumPanel"/>).</param>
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
        void Checked(IReadOnlyList<Ample.Language.Diagnostic> problems) => Draw();
        song.Checked += Checked;   // a change is seen at once in the rack itself, and drawn again when the song was read
        song.ReadBack += Draw;
        song.HeardMoved += ShowPlace;
        song.LoopShown += ShowPlace;   // a loop that could not start moves nothing
        Closed += (_, _) =>
        {
            song.Checked -= Checked;
            song.ReadBack -= Draw;
            song.HeardMoved -= ShowPlace;
            song.LoopShown -= ShowPlace;
        };
        timeline.SectionChosen += name =>
        {
            song.ChoosePattern(block, name);
            Draw();
        };
        Loaded += (_, _) => Draw();
    }

    // the line of the sound in the rack, and the button that says what plays
    private void ShowPlace()
    {
        if (looping != (song.LoopingBlock == block)) Draw();
        rack?.ShowPlace(song.PlaceIn(block, shown, Math.Max(1, rack.Steps / barSteps)) * barSteps);
    }

    private void Commit(Action<IReadOnlyList<(string Name, string Value)>> write, IReadOnlyList<(string Name, string Value)> changes)
    {
        long before = song.Revision;
        write(changes);
        if (song.Revision == before) Draw();   // refused, or nothing to change: what the song has comes back
    }

    /// <summary>Draws the window from the song as it was read last.</summary>
    internal void Draw()
    {
        if (rack is { Dragging: true })
        {
            waiting = true;   // a button is down on a step: the rack stays until it comes up
            return;
        }

        waiting = false;
        rack = null;
        looping = song.LoopingBlock == block;
        if (song.StepContext(block) is not { Drums: true } made)
        {
            host.Child = new TextBlock { Text = $"{block} is not a drums block of the song any more.", Margin = new Thickness(12) };
            return;
        }

        barSteps = Math.Max(1, made.Context.Width);
        StepEditorContext context = made.Context with
        {
            Commit = changes => Commit(made.Context.Commit, changes),
            Loop = () =>
            {
                song.RequestPatternLoop(block);
                Draw();
            },
            LoopTip = "Loop this pattern; changes play next loop",
            Made = view =>
            {
                rack = view;
                view.DragEnded += () => { if (waiting) Draw(); };
            },
        };
        host.Child = StepEditors.Rack(context, Draw, arrange, () =>
        {
            arrange = !arrange;
            Draw();
        });
        (IReadOnlyList<PatternSection> sections, _) = DrumPatternSet.ParseSong(made.Context.Value("song"));
        string now = StepEditors.ChosenPattern(made.Context.Key);
        timeline.Show(sections, now, made.Bars);
        if (now != shown)
        {
            shown = now;
            song.TellPatternShown(block);
        }

        ShowPlace();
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
