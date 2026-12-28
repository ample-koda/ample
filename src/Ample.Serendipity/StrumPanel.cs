using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity;

/// <summary>
/// The Patterns panel, beside the mixer under the song: the strum of the chosen guitar as big steps. A stroke is chosen above and put with a click or a drag; the sections stand over the
/// steps when the song has them. It covers nothing, and it writes the same text as the step editor in Properties. A change shows at once, before the song is read again.
/// </summary>
internal sealed class StrumPanel : UserControl, IStudioPanel
{
    private readonly StrumGrid grid = new();
    private readonly StrumSections sections = new();
    private readonly DockPanel bar = new() { LastChildFill = true };
    private readonly WrapPanel strokes = new();
    private readonly TextBlock place = new() { Text = "1.1.1" }, line = new(), problem = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
    private readonly TextBlock none = new() { Margin = new Thickness(12), TextWrapping = TextWrapping.Wrap };
    private readonly Button reset = new() { Content = "Start again", HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(10, 3, 10, 3) };
    private readonly StrumGlass glass;
    private readonly ScrollViewer steps, song;
    private readonly DockPanel foot = new() { Margin = new Thickness(0, 8, 0, 0) };
    private readonly DockPanel plate = new() { Margin = new Thickness(20, 9, 20, 9) };
    private readonly DockPanel all = new() { Margin = new Thickness(10, 8, 10, 8) };
    private StepEditorContext? context;
    private StrumModel? model;
    private Color? colour;
    private bool open, waiting, looping, low, narrow;
    private long wrote = -1;   // the revision of the last own change: the song that is read before it does not take it away

    /// <summary>Initializes a new instance of the <see cref="StrumPanel"/> class.</summary>
    public StrumPanel()
    {
        SetResourceReference(BackgroundProperty, "Back");
        SetResourceReference(ForegroundProperty, "Text");
        none.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        problem.Foreground = StrumLook.Ink;
        AutomationProperties.SetName(this, "Patterns panel");
        AutomationProperties.SetHelpText(place, "Place in the pattern");   // its name is what it shows
        AutomationProperties.SetName(reset, "Start the strum again");
        glass = new StrumGlass(place) { MinWidth = 66, Margin = new Thickness(0, 2, 6, 2), ToolTip = "Bar, beat and step of the pattern" };
        steps = new RoomScroll(grid.Fit) { Content = grid, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        song = new RoomScroll(room => sections.Fit(room.Width, low))
        {
            Content = sections,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
            Margin = new Thickness(0, 0, 0, 8),
        };
        grid.Write = bars => Write(model!.With(bars));
        grid.DragEnded += () => { if (waiting) Read(); };
        sections.Chosen += name => Choose(model!.Patterns.Any(p => p.Name == name) ? name : DrumPatternSet.Main);
        reset.Click += (_, _) => Write(model!.With([StepPatterns.Full(StrumModel.Usual, model.Width)]));
        foreach ((char letter, string word) in StrumModel.Strokes) strokes.Children.Add(StrokeKey(letter, word));

        foreach (UIElement part in (UIElement[])[strokes, song, problem, reset])
        {
            DockPanel.SetDock(part, Dock.Top);
            plate.Children.Add(part);
        }

        strokes.Margin = new Thickness(0, 0, 0, 5);
        plate.Children.Add(steps);
        TextBlock says = new() { Text = "strum", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 10, 0), Foreground = StrumLook.Dim };
        foot.Children.Add(says);
        foot.Children.Add(new StrumGlass(line) { ToolTip = "What the song says for this guitar" });
        bar.Margin = new Thickness(0, 0, 0, 8);
        DockPanel.SetDock(bar, Dock.Top);
        DockPanel.SetDock(foot, Dock.Bottom);
        all.Children.Add(bar);
        all.Children.Add(foot);
        all.Children.Add(new StrumPlate { Child = plate });
        SizeChanged += (_, e) => Fit(e.NewSize);
        ShowNone();
        Content = none;
    }

    /// <summary>Gets the song.</summary>
    public SongDocument? Song { get; private set; }

    /// <summary>Gets the guitar that is shown, or null.</summary>
    public string? Block { get; private set; }

    /// <summary>Gets the steps.</summary>
    internal StrumGrid Grid => grid;

    /// <summary>Gets the sections.</summary>
    internal StrumSections Sections => sections;

    /// <summary>Gets the line with the text of the song.</summary>
    internal string Line => line.Text;

    /// <summary>Gets the place as it is shown.</summary>
    internal string Place => place.Text;

    /// <summary>Shows a guitar of a song. Without a guitar the panel keeps the one it has while its song is in front.</summary>
    /// <param name="of">The song, or null.</param>
    /// <param name="block">The chosen block, or null.</param>
    public void Hold(SongDocument? of, string? block)
    {
        bool guitar = IsGuitar(of, block);
        if (ReferenceEquals(of, Song) && (!guitar || block == Block)) return;
        grid.CancelDrag();
        Listen(false);
        (Song, Block) = (of, guitar ? block : null);
        wrote = -1;
        Listen(open);
        Read();
    }

    /// <inheritdoc/>
    void IStudioPanel.Opened()
    {
        if (open) return;
        open = true;
        Listen(true);
        Read();
    }

    /// <inheritdoc/>
    void IStudioPanel.Closed()
    {
        open = false;
        grid.CancelDrag();
        Listen(false);
    }

    // a low panel gives its room to the steps: no line with the text (the source has it), sections with their names alone; a narrow one has narrower keys in its bar
    private void Fit(Size size)
    {
        bool thin = size.Width < 880;
        low = size.Height < 250;
        foot.Visibility = low ? Visibility.Collapsed : Visibility.Visible;
        plate.Margin = low ? new Thickness(20, 4, 20, 3) : new Thickness(20, 9, 20, 9);
        all.Margin = low ? new Thickness(10, 2, 10, 2) : new Thickness(10, 8, 10, 8);
        bar.Margin = new Thickness(0, 0, 0, low ? 3 : 8);
        song.Margin = new Thickness(0, 0, 0, low ? 3 : 8);
        song.InvalidateMeasure();
        if (thin == narrow) return;
        narrow = thin;
        if (model is not null) Draw(model);
    }

    private static bool IsGuitar(SongDocument? of, string? block) => block is not null && of?.Parsed?.Blocks.Any(b => b.Name == block && b.Type == "guitar") == true;

    private void Listen(bool on)
    {
        if (Song is not { } now) return;
        now.Checked -= SongRead;
        now.ReadBack -= Read;
        now.HeardMoved -= ShowPlace;
        now.LoopShown -= ShowPlace;
        now.PatternShown -= PatternShown;
        if (!on) return;
        now.Checked += SongRead;
        now.ReadBack += Read;
        now.HeardMoved += ShowPlace;
        now.LoopShown += ShowPlace;
        now.PatternShown += PatternShown;
    }

    private void SongRead(IReadOnlyList<Ample.Language.Diagnostic> problems) => Read();

    private void PatternShown(string block)
    {
        if (block == Block && !choosing) Read();
    }

    private bool choosing;

    /// <summary>Shows the guitar as the song says it now.</summary>
    internal void Read()
    {
        if (grid.Dragging)
        {
            waiting = true;   // a button is down on a step: the steps stay until it comes up
            return;
        }

        waiting = false;
        if (Song is { } now && now.ParsedRevision < wrote) return;   // the song that was read is the one of before the last change here
        if (Song is null || Block is null || Song.StepContext(Block) is not { Drums: false } made)
        {
            (context, model) = (null, null);
            ShowNone();
            if (!ReferenceEquals(Content, none)) Content = none;
            return;
        }

        context = made.Context;
        colour = StudioMaterials.On ? Song.GroupColours.OfBlock(Block) : null;
        Draw(StrumModel.Of(context));
        if (!ReferenceEquals(Content, all)) Content = all;
    }

    private void ShowNone() => none.Text = Song is null ? "Open a song to see its patterns." : "Choose a guitar in the song: its strum is here. The patterns of drums are in the Channel rack.";

    private void Draw(StrumModel next)
    {
        string? held = IsKeyboardFocusWithin && Keyboard.FocusedElement is DependencyObject focused ? AutomationProperties.GetName(focused) : null;
        model = next;
        bool free = Song is { IsReadOnly: false };
        looping = Song?.LoopingBlock == Block;
        DrawBar(next, free);
        IReadOnlyList<string> offered = DrumPatternSet.SectionNames(next.Patterns, false);
        sections.Show(next, colour, free
            ? index => StepEditors.SectionMenu(() => Window.GetWindow(this), index, next.Sections, next.Patterns, offered, WriteSet) : null);
        song.Visibility = sections.Visibility;
        List<string> wrong = [.. DrumPatternSet.Check(next.Patterns, next.Sections)];
        if (next.Problem is { } why) wrong.Insert(0, $"The strum cannot be shown: {why}.");
        problem.Text = string.Join(Environment.NewLine, wrong);
        problem.Visibility = wrong.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        reset.Visibility = next.Problem is not null && free ? Visibility.Visible : Visibility.Collapsed;
        steps.Visibility = strokes.Visibility = next.Problem is null ? Visibility.Visible : Visibility.Collapsed;
        if (next.Problem is null) grid.Show(next.Bars, next.Width, next.Beats, colour, free);
        foreach (UIElement key in strokes.Children) key.IsEnabled = free;
        line.Text = next.Line;
        ShowPlace();
        // the parts were made again: the keyboard goes back to the one that had it
        if (held is { Length: > 0 } && !IsKeyboardFocusWithin) Find(this, held)?.Focus();
    }

    private static UIElement? Find(DependencyObject root, string name)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is UIElement { Focusable: true, IsEnabled: true } found && AutomationProperties.GetName(child) == name) return found;
            if (Find(child, name) is { } below) return below;
        }

        return null;
    }

    // ---- the bar ----

    private Thickness Inside => new(narrow ? 5 : 10, 0, narrow ? 5 : 10, 0);

    private Thickness Beside => new(0, 2, narrow ? 3 : 6, 2);

    private void DrawBar(StrumModel now, bool free)
    {
        (glass.Parent as Panel)?.Children.Remove(glass);
        bar.Children.Clear();
        StackPanel right = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(right, Dock.Right);
        right.Children.Add(Key("Undo", "Undo", "Undo the last change of the song", free, () => Song?.Undo()));
        right.Children.Add(Key("+ bar", "Add a bar to the strum", "One more bar: the strum goes round its bars", free && now.Problem is null && now.Bars.Count < StrumModel.MostBars,
            () => Write(model!.With([.. model.Bars, model.Bars[^1]]))));
        right.Children.Add(Key("+ Section", "Add a section to the song", "Adds the pattern shown at the end of the song", free,
            () => WriteSet(model!.Patterns, DrumPatternSet.AddSection(model.Sections, model.Current, 1))));
        ((Button)right.Children[^1]).Margin = default;
        bar.Children.Add(right);

        WrapPanel left = new() { VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(Chip());
        ToggleButton loop = new()
        {
            Content = looping ? "■ Stop" : "▶ Loop",
            IsChecked = looping,
            Height = 28,
            MinWidth = narrow ? 64 : 74,
            Padding = Inside,
            Margin = Beside,
            ToolTip = "Loop this guitar; a change plays next loop",
        };
        EditorButtons.OwnKey(loop);
        AutomationProperties.SetName(loop, looping ? "Stop the loop of the guitar" : "Loop the guitar");
        loop.Click += (_, _) =>
        {
            context?.Loop?.Invoke();
            ShowLoop();
        };
        left.Children.Add(loop);
        left.Children.Add(glass);
        ComboBox chooser = StepEditors.PatternChooser(now.Patterns, now.Current, Choose);
        (chooser.ToolTip, chooser.Height, chooser.MinWidth, chooser.Margin) = ("The pattern the steps show", 28, narrow ? 96 : 130, Beside);
        left.Children.Add(chooser);
        foreach (Button act in StepEditors.PatternKeys(
            () => Window.GetWindow(this), context!.Key, now.Patterns, now.Sections, now.Current, new string('.', now.Width), () => now.Text, WriteSet))
        {
            Dress(act);
            act.IsEnabled &= free;
            left.Children.Add(act);
        }

        bar.Children.Add(left);
    }

    // the block as its clip in the lanes: its name on its colour, its type under it
    private Border Chip()
    {
        bool metal = StudioMaterials.On;
        StackPanel lines = new();
        lines.Children.Add(new TextBlock
        {
            Text = Block,
            Padding = new Thickness(7, 0, 7, 1),
            FontSize = 11.5,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Background = metal ? StudioMaterials.HeadFace(StrumLook.Of(colour)) : null,
            Foreground = metal ? StudioMaterials.DarkInkBrush : StrumLook.Ink,
        });
        lines.Children.Add(new TextBlock { Text = "guitar", Padding = new Thickness(7, 0, 7, 1), FontSize = 11.5, Foreground = StrumLook.Dim });
        Border chip = new() { Child = lines, Width = narrow ? 84 : 112, BorderThickness = new Thickness(metal ? 2 : 1), CornerRadius = new CornerRadius(3) };
        chip.Margin = new Thickness(0, 0, narrow ? 5 : 10, 0);
        chip.BorderBrush = metal ? StudioMaterials.LightInkBrush : StrumLook.Rim.Brush;
        chip.Background = metal ? StudioMaterials.QuietKey : StrumLook.WellBack;
        return chip;
    }

    private Button Key(string text, string name, string tip, bool enabled, Action run)
    {
        Button key = new() { Content = text, ToolTip = tip, IsEnabled = enabled };
        Dress(key);
        AutomationProperties.SetName(key, name);
        key.Click += (_, _) => run();
        return key;
    }

    private void Dress(Button key)
    {
        (key.Height, key.MinWidth, key.Padding, key.Margin) = (28, 0, Inside, Beside);
        key.FontWeight = FontWeights.Normal;
        EditorButtons.OwnKey(key);
    }

    private ToggleButton StrokeKey(char letter, string word)
    {
        StackPanel face = new() { Orientation = Orientation.Horizontal };
        face.Children.Add(new StrokeSign(letter));
        face.Children.Add(new TextBlock { Text = word, VerticalAlignment = VerticalAlignment.Center });
        ToggleButton key = new() { Content = face, Tag = letter, Height = 28, Padding = new Thickness(9, 0, 10, 0), Margin = new Thickness(0, 0, 4, 4), IsChecked = letter == grid.Brush };
        key.ToolTip = letter switch
        {
            'x' => "Damps the strings",
            '.' => "No stroke: what was struck rings on",
            'D' or 'U' => "A loud stroke",
            _ => "A soft stroke",
        } + ". Click the steps or drag over them.";
        EditorButtons.OwnKey(key);
        AutomationProperties.SetName(key, "Stroke " + word);
        key.Click += (_, _) => ChooseStroke(letter);
        return key;
    }

    /// <summary>Chooses the stroke a click puts.</summary>
    /// <param name="letter">The letter.</param>
    internal void ChooseStroke(char letter)
    {
        grid.Brush = letter;
        foreach (ToggleButton key in strokes.Children) key.IsChecked = (char)key.Tag == letter;
    }

    // ---- what changes ----

    private void Choose(string pattern)
    {
        if (Song is not { } now || Block is null || model is null || pattern == model.Current) return;
        now.ChoosePattern(Block, pattern);
        Draw(model with { Current = pattern });
        Tell();
    }

    private void Tell()
    {
        choosing = true;
        try { Song!.TellPatternShown(Block!); }
        finally { choosing = false; }
    }

    private void Write(StrumModel next) => Commit(next, next.Change);

    private void WriteSet(IReadOnlyList<NamedPattern> patterns, IReadOnlyList<PatternSection> list)
    {
        if (context is null || model is null) return;
        string chosen = StepEditors.ChosenPattern(context.Key), was = model.Current;   // New, Duplicate, Rename and Delete chose already
        Commit(
            model with { Patterns = patterns, Sections = list, Current = patterns.Any(p => p.Name == chosen) ? chosen : DrumPatternSet.Main },
            [("patterns", DrumPatternSet.FormatPatterns(patterns)), ("song", DrumPatternSet.FormatSong(list))]);
        if (model is { } shown && shown.Current != was) Tell();
    }

    private void Commit(StrumModel next, IReadOnlyList<(string Name, string Value)> changes)
    {
        if (Song is not { } now || context is null) return;
        long before = now.Revision;
        context.Commit(changes);
        if (now.Revision == before)
        {
            Read();   // refused, or nothing to change: what the song has comes back
            return;
        }

        wrote = now.Revision;
        Draw(next);
    }

    // ---- what sounds ----

    private void ShowLoop()
    {
        if (model is not null && looping != (Song?.LoopingBlock == Block)) Draw(model);
    }

    private void ShowPlace()
    {
        if (Song is null || Block is null || model is null || grid.Dragging) return;
        if (looping != (Song.LoopingBlock == Block))
        {
            Draw(model);   // which comes back here
            return;
        }

        int all = model.Bars.Count * model.Width;
        int step = model.Problem is null && Song.PlaceIn(Block, model.Current, model.Bars.Count) is { } at ? Math.Clamp((int)Math.Floor((at * model.Width) + 1e-6), 0, all - 1) : -1;
        grid.ShowHead(step);
        string text = model.PlaceOf(Math.Max(0, step));
        if (place.Text != text) place.Text = text;
    }

    // tells what is in it how much room there is before it is measured, so it fits in the same pass
    private sealed class RoomScroll(Action<Size> fit) : ScrollViewer
    {
        /// <inheritdoc/>
        protected override Size MeasureOverride(Size constraint)
        {
            if (double.IsFinite(constraint.Width)) fit(new Size(constraint.Width, double.IsFinite(constraint.Height) ? constraint.Height : 0));
            return base.MeasureOverride(constraint);
        }
    }
}
