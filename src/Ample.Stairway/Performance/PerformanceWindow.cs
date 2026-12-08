using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Ample.Language;

namespace Ample.Stairway.Performance;

/// <summary>What the Performance window needs from the main window.</summary>
/// <param name="SongName">The song's file name, for the title.</param>
/// <param name="Blocks">The blocks of the song that can be clips (name and type), in the order of the song.</param>
/// <param name="Mode">The play mode of the toolbar.</param>
/// <param name="MakeSet">Makes the set as it will play (the mode's branches), or null and why.</param>
/// <param name="Save">Keeps the set in the project; null when it was kept, else why not.</param>
/// <param name="Capture">Writes the captured parts into the song as one change (the parts and what the status says).</param>
public sealed record PerformanceHost(
    string SongName,
    IReadOnlyList<(string Name, string Type)> Blocks,
    PlayMode Mode,
    Func<PerformanceLayout, (PerformanceSet? Set, string? Why)> MakeSet,
    Func<PerformanceLayout, string?> Save,
    Action<IReadOnlyDictionary<string, IReadOnlyList<Part>>, string> Capture)
{
    /// <summary>Gets the look of the pads kept in the project (PF7), empty when there is none.</summary>
    public PerformanceStyle Style { get; init; } = PerformanceStyle.Empty;

    /// <summary>Gets what keeps the look of the pads (null when it was kept, else why not).</summary>
    public Func<PerformanceStyle, string?>? SaveStyle { get; init; }

    /// <summary>Gets what makes the Quick start plan for a shuffle number (PF5), or null when the song cannot be read.</summary>
    public Func<int, QuickPlan>? Quick { get; init; }

    /// <summary>Gets the project folder (a pad picture is read from inside it only).</summary>
    public string? ProjectRoot { get; init; }

    /// <summary>Gets the tempo of the song in beats a minute (for the transport strip), or 0 when it is not known.</summary>
    public double Tempo { get; init; }

    /// <summary>Gets what the song decks need (PF9), or null for no song decks.</summary>
    public DeckHost? Decks { get; init; }

    /// <summary>Gets the song as a deck shows it (its key, its sections), or null.</summary>
    public DeckSongInfo? SongInfo { get; init; }

    /// <summary>Gets how a DJ set is recorded and kept as a song (PF14), or null for none.</summary>
    public DjSetHost? DjSet { get; init; }
}

/// <summary>Where a DJ set is recorded and how it becomes a song (PF14).</summary>
/// <param name="Prepare">Makes the place of a new recording inside the project: the full path and the project path of a free wav file, or null and why.</param>
/// <param name="Finish">Keeps the song of a finished recording as a new song of the project (its text), and opens it.</param>
public sealed record DjSetHost(Func<(string? Full, string? Relative, string? Error)> Prepare, Action<string, string> Finish);

/// <summary>
/// The Perform screen (L3 and PF1 to PF7, plan/native-studio-performance-ux.md): lanes of clips as coloured columns of pads, scenes with F keys, a transport strip with the bar.beat
/// clock, the ribbon of the next bars, the master meter and the crossfader. Edit changes the set and the look of the pads; Play launches them (Enter makes every clip's sound and puts the set on
/// the output). Every launch lands on one frame of the set; there is no modal while it plays. Every control has a UI Automation name, so the UI tests drive it through patterns only.
/// </summary>
public sealed partial class PerformanceWindow : Window
{
    private readonly PerformanceHost host;
    private readonly StackPanel scenesColumn = new() { Margin = new Thickness(0, 0, 12, 0) };
    private readonly UniformGrid lanesRow = new() { Rows = 1 };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), Foreground = PerformancePalette.Muted };
    private readonly ComboBox launchOn = new() { Width = 100, Margin = new Thickness(6, 0, 12, 0) };
    private readonly Button enter = new() { Content = "Enter", Padding = new Thickness(16, 4, 16, 4), FontWeight = FontWeights.SemiBold };
    private readonly Button stopAll = new() { Content = "Stop all (Esc)", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(8, 0, 0, 0), IsEnabled = false };
    private readonly ToggleButton capture = new() { Content = "Capture", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(8, 0, 0, 0), IsEnabled = false };
    private readonly ToggleButton editPlay = new() { Content = "Edit", IsChecked = true, Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(8, 0, 0, 0) };
    private readonly Button quickStart = new() { Content = "⚡ Quick start", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(8, 0, 0, 0) };
    private readonly Button quickUndo = new() { Content = "Undo Quick start", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(8, 0, 0, 0), Visibility = Visibility.Collapsed };
    private readonly Slider crossfader = new() { Minimum = 0, Maximum = 1, Value = 0.5, Width = 260, Margin = new Thickness(6, 0, 6, 0) };
    private readonly TextBlock clock = new() { FontSize = 54, FontWeight = FontWeights.ExtraBold, Foreground = PerformancePalette.Cyan, Text = "1.1", FontFamily = new FontFamily("Consolas") };
    private readonly TextBlock clockNote = new() { Foreground = PerformancePalette.Muted, FontSize = 12 };
    private readonly BeatDotsView dots = new() { Margin = new Thickness(0, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
    private readonly RibbonView ribbon = new() { MinHeight = 110 };
    private readonly MasterMeterView meter = new() { Width = 120, Height = 96 };
    private readonly TextBlock meterNote = new() { Foreground = PerformancePalette.Muted, FontSize = 11 };
    private readonly TextBlock nowText = new() { TextWrapping = TextWrapping.Wrap, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = PerformancePalette.Cyan };
    private readonly TextBlock nextText = new() { TextWrapping = TextWrapping.Wrap, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = PerformancePalette.Amber };
    private readonly TextBlock deckText = new() { Foreground = PerformancePalette.Muted, FontSize = 11, Margin = new Thickness(0, 4, 0, 0) };
    private readonly TextBox newLane = new() { Width = 130, Margin = new Thickness(0, 0, 6, 0) };
    private readonly TextBox newScene = new() { Width = 130, Margin = new Thickness(0, 0, 6, 0) };
    private readonly StackPanel editBar = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
    private readonly UiFrameLoop timer = new();   // the screen refresh of the set runs in the frame loop (data at 24 Hz with a budget), not on a timer of its own
    private readonly RunRecorder recorder = new();
    private readonly Dictionary<string, PadButton> pads = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Border> sceneCards = new(StringComparer.Ordinal);
    private readonly Dictionary<string, System.Windows.Shapes.Rectangle> sceneDash = new(StringComparer.Ordinal);
    private readonly List<FrameworkElement> editOnly = [];
    private PerformanceLayout layout;
    private PerformanceStyle style;
    private PerformanceSet? set;
    private (string Lane, string Clip)? selected;
    private (PerformanceLayout Layout, PerformanceStyle Style)? undoQuick;
    private (string Scene, long At)? lastScene;
    private double levelLeft = -60;
    private double levelRight = -60;
    private double peakHold = -60;
    private (int Left, int Right) lastPeaks;

    /// <summary>Initializes a new instance of the <see cref="PerformanceWindow"/> class.</summary>
    /// <param name="layout">The set of the project.</param>
    /// <param name="host">What it needs from the main window.</param>
    public PerformanceWindow(PerformanceLayout layout, PerformanceHost host)
    {
        this.layout = layout ?? throw new ArgumentNullException(nameof(layout));
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        style = host.Style.Pruned(layout);
        Title = "Perform: " + host.SongName;
        Width = 1600;
        Height = 900;
        MinWidth = 900;
        MinHeight = 600;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = PerformancePalette.Back;
        Foreground = PerformancePalette.Text;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 12;
        AutomationProperties.SetName(this, "Performance");
        launchOn.Items.Add(new ComboBoxItem { Content = "Next bar" });
        launchOn.Items.Add(new ComboBoxItem { Content = "Next beat" });
        launchOn.SelectedIndex = 0;
        Named(launchOn, "Launch on");
        Named(enter, "Enter");
        Named(stopAll, "Stop all");
        Named(capture, "Capture");
        Named(editPlay, "Edit mode");
        Named(quickStart, "Quick start");
        Named(quickUndo, "Undo Quick start");
        Named(crossfader, "Crossfader");
        Named(newLane, "New lane name");
        Named(newScene, "New scene name");
        AutomationProperties.SetAutomationId(status, "PerformanceStatus");   // its text is what it says (a name would hide it)
        enter.Click += async (_, _) => await EnterOrLeaveAsync();
        stopAll.Click += (_, _) => StopAll();
        capture.Click += (_, _) => CaptureChanged();
        editPlay.Click += (_, _) => ApplyEditMode();
        quickStart.Click += (_, _) => QuickStartClicked();
        quickUndo.Click += (_, _) => UndoQuickStart();
        crossfader.ValueChanged += (_, e) => set?.SetCrossfade(e.NewValue);
        launchOn.SelectionChanged += (_, _) =>
        {
            if (set is not null) set.Engine.LaunchOn = launchOn.SelectedIndex == 1 ? Quantize.Beat : Quantize.Bar;
        };
        timer.OnData(Tick);
        Closed += (_, _) => Leave();
        PreviewKeyDown += OnKey;
        Content = MakeContent();
        StartMidi();
        Rebuild();
        ApplyEditMode();
        Say(ModeText(host.Mode));
    }

    /// <summary>What the window says about the mode: how a clip sounds in it.</summary>
    /// <param name="mode">The mode.</param>
    /// <returns>The text.</returns>
    public static string ModeText(PlayMode mode) => mode switch
    {
        PlayMode.Pulse => "Pulse: a launched clip plays at once, live where it can; a take that is missing plays silent and comes in when it lands.",
        PlayMode.Fuse => "Fuse: a launched clip plays its take; a take that is missing is built first and the clip comes in when it is ready.",
        _ => "Build: a launched clip plays its take; a take that is missing is built first and the clip comes in when it is ready.",
    };

    /// <summary>Gets whether the set plays (a test and the stage read it).</summary>
    public bool Playing => set is not null;

    /// <summary>Gets the set of the project as it is now.</summary>
    public PerformanceLayout Layout => layout;

    /// <summary>Gets the look of the pads as it is now.</summary>
    public new PerformanceStyle Style => style;

    private static Button HeaderButton(Button b)
    {
        b.Foreground = PerformancePalette.Text;
        b.Background = PerformancePalette.Chrome;
        b.BorderBrush = PerformancePalette.Line;
        return b;
    }

    private UIElement MakeContent()
    {
        foreach (Button b in new[] { enter, stopAll, quickStart, quickUndo }) HeaderButton(b);
        foreach (ToggleButton b in new[] { capture, editPlay })
        {
            b.Foreground = PerformancePalette.Text;
            b.Background = PerformancePalette.Chrome;
            b.BorderBrush = PerformancePalette.Line;
        }

        // the bar on top: the mode, the quantize chip, Edit/Play, Quick start, Capture, Stop all
        StackPanel top = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        top.Children.Add(enter);
        top.Children.Add(ModeChip("Fuse", host.Mode == PlayMode.Fuse, 0xFF7A1A, 0xD6228C, 0xFF9A3D));
        top.Children.Add(ModeChip("Pulse", host.Mode == PlayMode.Pulse, 0x1FE0C0, 0x0D6B6B, 0x2DE2FF));
        top.Children.Add(new TextBlock { Text = "Launch on", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0), Foreground = PerformancePalette.Muted });
        top.Children.Add(launchOn);
        top.Children.Add(editPlay);
        top.Children.Add(quickStart);
        top.Children.Add(quickUndo);
        top.Children.Add(capture);
        top.Children.Add(stopAll);
        AddDeckTabs(top);
        AddMidiButton(top);
        AddRecordSet(top);

        // the editing bar (Edit mode only): a lane, a scene, and the inspector of the chosen pad (Performance.Edit.cs)
        Button addLane = HeaderButton(new Button { Content = "Add lane", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 16, 0) });
        Button addScene = HeaderButton(new Button { Content = "Add scene", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 16, 0) });
        Named(addLane, "Add lane");
        Named(addScene, "Add scene");
        addLane.Click += (_, _) => Change(layout.AddLane(newLane.Text), () => newLane.Text = string.Empty);
        addScene.Click += (_, _) => Change(layout.AddScene(newScene.Text), () => newScene.Text = string.Empty);
        editBar.Children.Add(newLane);
        editBar.Children.Add(addLane);
        editBar.Children.Add(newScene);
        editBar.Children.Add(addScene);
        editBar.Children.Add(MakeInspector());

        // the pads: scenes on the left, the lanes as columns, NOW/NEXT and the master meter on the right
        ScrollViewer lanesScroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = lanesRow };
        StackPanel left = new() { Width = 150 };
        left.Children.Add(Caption("SCENES"));
        left.Children.Add(scenesColumn);
        StackPanel right = new() { Width = 230, Margin = new Thickness(14, 0, 0, 0) };
        right.Children.Add(Card(NowNext()));
        right.Children.Add(Card(MasterPanel()));
        DockPanel body = new();
        DockPanel.SetDock(left, Dock.Left);
        DockPanel.SetDock(right, Dock.Right);
        body.Children.Add(left);
        body.Children.Add(right);
        body.Children.Add(lanesScroll);

        // the strip at the bottom: the clock, the ribbon, the crossfader
        Grid strip = new() { Margin = new Thickness(0, 10, 0, 0), Height = 150 };
        strip.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(330) });
        strip.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        strip.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(260) });
        StackPanel clockBox = new() { Margin = new Thickness(0, 0, 12, 0) };
        clockBox.Children.Add(clock);
        clockBox.Children.Add(clockNote);
        clockBox.Children.Add(dots);
        AutomationProperties.SetAutomationId(clock, "PerformanceClock");
        Grid.SetColumn(ribbon, 1);
        StackPanel fader = new() { Margin = new Thickness(12, 0, 0, 0) };
        fader.Children.Add(Caption("CROSSFADER  A ↔ B"));
        fader.Children.Add(crossfader);
        fader.Children.Add(deckText);
        Grid.SetColumn(fader, 2);
        strip.Children.Add(clockBox);
        strip.Children.Add(ribbon);
        strip.Children.Add(fader);
        AutomationProperties.SetName(ribbon, "Ribbon of the next bars");

        DockPanel root = new() { Margin = new Thickness(16, 12, 16, 12) };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(editBar, Dock.Top);
        DockPanel.SetDock(status, Dock.Bottom);
        DockPanel.SetDock(strip, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(editBar);
        root.Children.Add(status);
        root.Children.Add(strip);
        root.Children.Add(body);
        return WithDecks(root);
    }

    // the mode chip of the mockup: a rounded glowing button, bright when it is the mode that plays and dim when it is not (the mode is chosen in the main toolbar)
    private static Border ModeChip(string name, bool on, uint inner, uint outer, uint edge)
    {
        RadialGradientBrush fill = new() { GradientOrigin = new Point(0.4, 0.6), Center = new Point(0.5, 0.5) };
        fill.GradientStops.Add(new GradientStop(Color.FromRgb((byte)(inner >> 16), (byte)(inner >> 8), (byte)inner), 0));
        fill.GradientStops.Add(new GradientStop(Color.FromRgb((byte)(outer >> 16), (byte)(outer >> 8), (byte)outer), 0.9));
        fill.Freeze();
        Border chip = new()
        {
            Width = 74,
            Height = 30,
            CornerRadius = new CornerRadius(15),
            Margin = new Thickness(10, 0, 0, 0),
            Background = on ? fill : PerformancePalette.Chrome,
            BorderBrush = on ? PerformancePalette.Solid(edge) : PerformancePalette.Line,
            BorderThickness = new Thickness(1),
            Opacity = on ? 1 : 0.55,
            Child = new TextBlock
            {
                Text = name,
                FontWeight = FontWeights.SemiBold,
                Foreground = PerformancePalette.Text,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            },
        };
        if (on) chip.Effect = PerformanceGlow.Of(edge, 16, 0.7);
        AutomationProperties.SetName(chip, "Mode " + name + (on ? " (on)" : string.Empty));
        return chip;
    }

    private static TextBlock Caption(string text) => new() { Text = text, FontSize = 11, Foreground = PerformancePalette.Muted, Margin = new Thickness(2, 0, 0, 6) };

    private static Border Card(UIElement child) => new()
    {
        Background = PerformancePalette.Panel,
        BorderBrush = PerformancePalette.Line,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(14, 12, 14, 12),
        Margin = new Thickness(0, 0, 0, 10),
        Child = child,
    };

    private UIElement NowNext()
    {
        StackPanel panel = new();
        panel.Children.Add(Caption("NOW"));
        panel.Children.Add(nowText);
        panel.Children.Add(new TextBlock { Text = "NEXT BAR", FontSize = 11, Foreground = PerformancePalette.Muted, Margin = new Thickness(2, 10, 0, 6) });
        panel.Children.Add(nextText);
        panel.Children.Add(deckText2);
        AutomationProperties.SetAutomationId(nowText, "PerformanceNow");
        AutomationProperties.SetAutomationId(nextText, "PerformanceNext");
        return panel;
    }

    private readonly TextBlock deckText2 = new() { Foreground = PerformancePalette.Muted, FontSize = 11, Margin = new Thickness(0, 6, 0, 0) };

    private UIElement MasterPanel()
    {
        StackPanel panel = new();
        panel.Children.Add(Caption("MASTER"));
        panel.Children.Add(meter);
        panel.Children.Add(meterNote);
        AutomationProperties.SetName(meter, "Master meter");
        return panel;
    }

    // the set changed while it does not play: kept in the project and drawn again
    private void Change((PerformanceLayout? Layout, string? Reason) result, Action? after = null)
    {
        if (result.Layout is not { } next)
        {
            Say(result.Reason ?? "That change was refused.");
            return;
        }

        Change(next);
        after?.Invoke();
    }

    private void Change(PerformanceLayout next)
    {
        if (set is not null)
        {
            Say("Leave the set to change its lanes, clips and scenes (moving a pad inside its lane, renaming and the look of a pad work while it plays).");
            return;
        }

        Keep(next, style);
    }

    // a change of the set and its look that is kept at once (owner default: cosmetic edits are stored at once)
    private void Keep(PerformanceLayout nextLayout, PerformanceStyle nextStyle)
    {
        layout = nextLayout;
        style = nextStyle.Pruned(nextLayout);
        MidiMap alive = midiMap.Pruned(layout);
        if (alive.Bindings.Count != midiMap.Bindings.Count)
        {
            midiMap = alive;
            SaveMidi();
        }

        string? why = adopted ? null : host.Save(layout);   // after song B took over the set is the set of another song: it is not kept as the project's
        if (!adopted && why is null && host.SaveStyle is { } saveStyle) why = saveStyle(style);
        if (why is not null) Say(why);
        if (selected is { } pick && layout.Lane(pick.Lane)?.Clips.All(c => c.Id != pick.Clip) != false) selected = null;
        Rebuild();
    }

    private void ApplyEditMode()
    {
        bool edit = editPlay.IsChecked == true;
        editPlay.Content = edit ? "Edit" : "Play";
        Visibility v = edit ? Visibility.Visible : Visibility.Collapsed;
        editBar.Visibility = v;
        foreach (FrameworkElement e in editOnly) e.Visibility = v;
    }

    private void Rebuild()
    {
        pads.Clear();
        sceneCards.Clear();
        sceneDash.Clear();
        editOnly.Clear();
        scenesColumn.Children.Clear();
        for (int i = 0; i < layout.Scenes.Count; i++) scenesColumn.Children.Add(SceneCard(layout.Scenes[i], i));
        lanesRow.Children.Clear();
        for (int i = 0; i < layout.Lanes.Count; i++) lanesRow.Children.Add(LaneColumn(layout.Lanes[i], i));
        RefreshInspector();
        ApplyEditMode();
        Paint();
    }

    private UIElement SceneCard(PerformanceScene scene, int index)
    {
        StackPanel inner = new();
        DockPanel head = new();
        string? key = PerformanceKeys.SceneKey(index);
        if (key is not null)
        {
            TextBlock keyText = new() { Text = key, Foreground = PerformancePalette.Muted, FontSize = 10, VerticalAlignment = VerticalAlignment.Top };
            DockPanel.SetDock(keyText, Dock.Right);
            head.Children.Add(keyText);
        }

        head.Children.Add(new TextBlock { Text = scene.Name, FontSize = 17, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        TextBlock sub = new() { Text = SceneText(scene, null), Foreground = PerformancePalette.Muted, FontSize = 11, Margin = new Thickness(0, 2, 0, 0) };
        inner.Children.Add(head);
        inner.Children.Add(sub);
        Border card = new()
        {
            Background = PerformancePalette.Panel,
            BorderBrush = PerformancePalette.Line,
            BorderThickness = new Thickness(1.2),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(0, 0, 0, 8),
            Cursor = Cursors.Hand,
            Tag = sub,
        };
        StackPanel stack = new();
        Button b = new()
        {
            Content = inner,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Foreground = PerformancePalette.Text
        };
        b.Template = new ControlTemplate(typeof(Button)) { VisualTree = Factory() };
        Named(b, "Scene " + scene.Name);
        b.Click += (_, _) =>
        {
            if (!LearnPick(MidiTargets.Scene(scene.Id))) LaunchScene(scene);
        };
        stack.Children.Add(b);
        // Edit: what the scene does on each lane (keep, stop, start a clip)
        StackPanel choices = new() { Margin = new Thickness(0, 6, 0, 0) };
        foreach (PerformanceLane lane in layout.Lanes) choices.Children.Add(SceneChoice(scene, lane));
        stack.Children.Add(choices);
        editOnly.Add(choices);
        Button remove = HeaderButton(new Button { Content = "Remove scene", Padding = new Thickness(6, 1, 6, 1), Margin = new Thickness(0, 6, 0, 0) });
        Named(remove, "Remove scene " + scene.Name);
        remove.Click += (_, _) => Change(layout.RemoveScene(scene.Id));
        stack.Children.Add(remove);
        editOnly.Add(remove);
        System.Windows.Shapes.Rectangle dash = new()
        {
            RadiusX = 8,
            RadiusY = 8,
            Stroke = PerformancePalette.Amber,
            StrokeThickness = 2,
            StrokeDashArray = [4, 3],
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(-12, -8, -12, -8)
        };
        Grid layer = new();
        layer.Children.Add(stack);
        layer.Children.Add(dash);
        card.Child = layer;
        sceneDash[scene.Id] = dash;
        sceneCards[scene.Id] = card;
        return card;
    }

    private static FrameworkElementFactory Factory()
    {
        FrameworkElementFactory presenter = new(typeof(ContentPresenter));
        FrameworkElementFactory border = new(typeof(Border));
        border.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        border.AppendChild(presenter);
        return border;
    }

    private string SceneText(PerformanceScene scene, long? heard)
    {
        if (lastScene is { } last && last.Scene == scene.Id && set is { } s)
        {
            long now = heard ?? s.Heard();
            long bar = (last.At / s.Grid.FramesPerBar) + 1;
            if (last.At > now) return "in " + PerformanceClock.BarsToGo(now, last.At, s.Grid).ToString(CultureInfo.InvariantCulture) + " bars";
            return "playing · bar " + bar.ToString(CultureInfo.InvariantCulture);
        }

        int clips = scene.Entries.Count(e => e.Intent == SceneIntent.Start);
        return clips == 1 ? "1 clip" : clips.ToString(CultureInfo.InvariantCulture) + " clips";
    }

    // what a scene does on this lane: keep, stop, or start one of its clips
    private ComboBox SceneChoice(PerformanceScene scene, PerformanceLane lane)
    {
        List<string> choices = ["keep", "stop", .. lane.Clips.Select(c => "start " + c.Label)];
        ComboBox box = new() { Margin = new Thickness(0, 0, 0, 3), ItemsSource = choices, ToolTip = lane.Name };
        SceneEntry? entry = scene.Entries.FirstOrDefault(e => e.Lane == lane.Name);
        box.SelectedIndex = entry is null ? 0 : entry.Intent == SceneIntent.Stop ? 1
            : 2 + Math.Max(0, lane.Clips.ToList().FindIndex(c => c.Id == entry.Clip));
        Named(box, $"Scene {scene.Name} on {lane.Name}");
        box.SelectionChanged += (_, _) =>
        {
            int i = box.SelectedIndex;
            Change(i <= 0 ? layout.WithSceneEntry(scene.Id, lane.Name, SceneIntent.Keep)
                : i == 1 ? layout.WithSceneEntry(scene.Id, lane.Name, SceneIntent.Stop)
                : layout.WithSceneEntry(scene.Id, lane.Name, SceneIntent.Start, lane.Clips[i - 2].Id));
        };
        return box;
    }

    private UIElement LaneColumn(PerformanceLane lane, int laneIndex)
    {
        uint color = PerformancePalette.ColorOf(style.Lanes.GetValueOrDefault(lane.Name), lane.Name);
        StackPanel column = new() { Margin = new Thickness(0, 0, 10, 0), AllowDrop = true, Background = Brushes.Transparent, MinWidth = 150 };
        column.Drop += (_, e) => DropOnLane(e, lane.Name, int.MaxValue);
        DockPanel head = new() { Margin = new Thickness(2, 0, 2, 6) };
        deckLabel(head, lane, laneIndex);
        head.Children.Add(new TextBlock { Text = lane.Name.ToUpperInvariant(), FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = PerformancePalette.Solid(color) });
        column.Children.Add(head);
        for (int i = 0; i < lane.Clips.Count; i++)
        {
            PerformanceClip clip = lane.Clips[i];
            PadButton pad = new();
            Named(pad, lane.Name + ": " + clip.Label);
            string laneName = lane.Name, clipId = clip.Id;
            int at = i;
            pad.Click += (_, _) => PadClicked(layout.Lane(laneName)!, layout.Lane(laneName)!.Clips.First(c => c.Id == clipId));
            pad.AllowDrop = true;
            pad.Drop += (_, e) => DropOnLane(e, laneName, at);
            pad.PreviewMouseLeftButtonDown += (_, e) => dragFrom = e.GetPosition(this);
            pad.PreviewMouseMove += (_, e) => PadDrag(pad, e, laneName, clipId);
            pads[Key(lane.Name, clip.Id)] = pad;
            column.Children.Add(pad);
        }

        // Edit: the tools of the lane (a clip from the song's blocks, the mode, the deck, remove)
        StackPanel tools = new() { Margin = new Thickness(0, 2, 0, 0) };
        ComboBox block = new() { Margin = new Thickness(0, 0, 0, 4) };
        foreach ((string name, string type) in host.Blocks.Where(b => PerformanceRoles.SoundTypes.Contains(b.Type))) block.Items.Add(name);
        if (block.Items.Count == 0) foreach ((string name, _) in host.Blocks) block.Items.Add(name);
        Named(block, "Clip for " + lane.Name);
        Button add = HeaderButton(new Button { Content = "+ clip", Padding = new Thickness(6, 1, 6, 1), Margin = new Thickness(0, 0, 0, 4) });
        Named(add, "Add clip to " + lane.Name);
        add.Click += (_, _) => Change(layout.AddClip(lane.Name, block.SelectedItem as string, block.SelectedItem as string));
        ComboBox mode = new() { ItemsSource = new[] { "loop", "oneshot", "momentary" }, Margin = new Thickness(0, 0, 0, 4) };
        mode.SelectedItem = PerformanceLayout.ModeText(lane.Mode);
        Named(mode, "Mode of " + lane.Name);
        mode.SelectionChanged += (_, _) => Change(layout.WithMode(lane.Name, mode.SelectedIndex switch { 1 => LaneMode.OneShot, 2 => LaneMode.Momentary, _ => LaneMode.Loop }));
        ComboBox deck = new() { ItemsSource = new[] { "-", "A", "B" }, Margin = new Thickness(0, 0, 0, 4) };
        deck.SelectedItem = layout.Decks.TryGetValue(lane.Name, out char d) ? d.ToString() : "-";
        Named(deck, "Deck of " + lane.Name);
        deck.SelectionChanged += (_, _) => Change(layout.WithDeck(lane.Name, deck.SelectedItem is "A" ? 'A' : deck.SelectedItem is "B" ? 'B' : ' '));
        Button remove = HeaderButton(new Button { Content = "Remove lane", Padding = new Thickness(6, 1, 6, 1) });
        Named(remove, "Remove lane " + lane.Name);
        remove.Click += (_, _) => Change(layout.RemoveLane(lane.Name));
        foreach (UIElement e in new UIElement[] { block, add, mode, deck, remove }) tools.Children.Add(e);
        column.Children.Add(tools);
        editOnly.Add(tools);
        return column;
    }

    private void deckLabel(DockPanel head, PerformanceLane lane, int laneIndex)
    {
        string? keys = laneIndex < PerformanceKeys.Rows.Count ? string.Join("·", PerformanceKeys.Rows[laneIndex].ToCharArray()) : null;
        string deck = layout.Decks.TryGetValue(lane.Name, out char d) ? "deck " + d : lane.Mode == LaneMode.OneShot ? "one-shot" : string.Empty;
        string text = (deck + (keys is null ? string.Empty : " · " + keys)).Trim(' ', '·');
        TextBlock label = new() { Text = text, FontSize = 9.5, Foreground = PerformancePalette.Muted, VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Right };
        DockPanel.SetDock(label, Dock.Right);
        head.Children.Add(label);
    }

    private async Task EnterOrLeaveAsync()
    {
        if (set is not null)
        {
            Leave();
            Say("Left the set.");
            return;
        }

        if (layout.Lanes.Count == 0)
        {
            Say("Add a lane and a clip first (or press Quick start).");
            return;
        }

        (PerformanceSet? made, string? why) = host.MakeSet(layout);
        if (made is null)
        {
            Say(why ?? "The set could not be made.");
            return;
        }

        set = made;
        set.Engine.LaunchOn = launchOn.SelectedIndex == 1 ? Quantize.Beat : Quantize.Bar;
        set.SetCrossfade(crossfader.Value);
        set.AttachRemake(post => Dispatcher.InvokeAsync(post));   // a pool thread landed a take: the clips are made again on this one
        enter.Content = "Leave";
        stopAll.IsEnabled = true;
        capture.IsEnabled = true;
        editPlay.IsChecked = false;   // entering the set is playing it; Edit is one click away (the look of a pad is changed while it plays)
        ApplyEditMode();
        Say("Making the clips ready…");
        if (!await set.StartAsync())
        {
            Leave();
            Say("No sound device could be opened.");
            return;
        }

        timer.Start();
        await set.PrepareAsync((_, _) => Paint());
        Say(ModeText(host.Mode) + " The set plays on the shared clock.");
    }

    private void Leave()
    {
        timer.Stop();
        if (capture.IsChecked == true)
        {
            capture.IsChecked = false;
            CaptureChanged();
        }

        StopDjRecording();
        decks?.Release();
        set?.Dispose();
        set = null;
        lastScene = null;
        RestoreAfterAdopt();
        enter.Content = "Enter";
        stopAll.IsEnabled = false;
        capture.IsEnabled = false;
        levelLeft = levelRight = peakHold = -60;
        editPlay.IsChecked = true;
        ApplyEditMode();
        Paint();
    }

    private void PadClicked(PerformanceLane lane, PerformanceClip clip)
    {
        if (LearnPick(MidiTargets.Pad(lane.Name, clip.Id))) return;   // Learn: the click picks the pad for a control of the controller
        bool editing = editPlay.IsChecked == true;
        if (set is null || editing)
        {
            // Edit (or no set yet): a click chooses the pad for the inspector
            selected = (lane.Name, clip.Id);
            RefreshInspector();
            Paint();
            if (set is null) Say("Enter the set to launch its clips.");
            return;
        }

        LaunchPad(lane, clip);
    }

    private void LaunchPad(PerformanceLane lane, PerformanceClip clip)
    {
        if (set is not { } s) return;
        if (s.WhyNot(lane.Name, clip.Id) is { } why)
        {
            Say(why);
            return;
        }

        ClipStatus now = s.Engine.StatusOf(lane.Name, clip.Id);
        if (now is ClipStatus.Queued or ClipStatus.Pending) s.Engine.CancelQueued(lane.Name);   // the web's clickAction: a queued one is taken back
        else if (now == ClipStatus.Playing && lane.Mode == LaneMode.Momentary) s.Engine.Stop(lane.Name);
        else if (now != ClipStatus.Playing)
        {
            s.Engine.Launch(lane.Name, clip.Id);
            LogSet($"{lane.Name}: {clip.Label}");
        }

        Paint();
    }

    private void LaunchScene(PerformanceScene scene)
    {
        if (set is not { } s)
        {
            Say("Enter the set to launch a scene.");
            return;
        }

        long at = s.Engine.LaunchScene(scene.Entries);
        lastScene = (scene.Id, at);
        LogSet("scene " + scene.Name);
        Say($"Scene {scene.Name} comes in on bar {(at / s.Grid.FramesPerBar) + 1} of the set.");
        Paint();
    }

    private void StopAll()
    {
        if (set is not { } s) return;
        s.Engine.StopAll();
        LogSet("stop all");
        lastScene = null;
        if (recorder.Recording) recorder.StopAll(s.Grid.BeatOf(s.Heard()));
        Paint();
    }

    // PF6: a key per pad, F1 to F8 for the scenes, Esc stops everything, Space switches the quantize; never while a text is being typed
    private void OnKey(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox or ComboBox || Keyboard.Modifiers != ModifierKeys.None) return;
        if (e.Key == System.Windows.Input.Key.F11)
        {
            OpenStage();
            e.Handled = true;
            return;
        }

        PerformanceKey key = PerformanceKeys.Resolve(e.Key.ToString(), layout.Lanes.Count, layout.Scenes.Count);
        switch (key.Kind)
        {
            case PerformanceKeyKind.Panic:
                if (set is null) return;
                StopAll();
                Say("Stopped everything.");
                break;
            case PerformanceKeyKind.Quantize:
                launchOn.SelectedIndex = launchOn.SelectedIndex == 1 ? 0 : 1;
                Say(launchOn.SelectedIndex == 1 ? "Launch on the next beat." : "Launch on the next bar.");
                break;
            case PerformanceKeyKind.Scene:
                LaunchScene(layout.Scenes[key.Scene]);
                break;
            case PerformanceKeyKind.Pad:
                PerformanceLane lane = layout.Lanes[key.Lane];
                if (key.Pad >= lane.Clips.Count) return;
                if (set is null) Say("Enter the set to launch its clips.");
                else LaunchPad(lane, lane.Clips[key.Pad]);
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private void CaptureChanged()
    {
        if (set is null && capture.IsChecked == true)
        {
            capture.IsChecked = false;
            return;
        }

        if (capture.IsChecked == true && set is { } on)
        {
            IEnumerable<(string, string)> playing = layout.Lanes.Select(l => (l.Name, on.Engine.PlayingOn(l.Name)?.Clip))
                .Where(p => p.Clip is not null).Select(p => (p.Name, p.Clip!));
            recorder.Start(on.Grid.BeatOf(on.Heard()), playing);
            Say("Capture: what you launch is kept; turn Capture off to write it into the song.");
            return;
        }

        if (!recorder.Recording) return;
        double beat = set is { } off ? off.Grid.BeatOf(off.Heard()) : double.NaN;
        IReadOnlyList<CapturedRun> runs = recorder.Finish(beat);
        if (runs.Count == 0)
        {
            Say("Nothing was played while the capture ran.");
            return;
        }

        (IReadOnlyDictionary<string, IReadOnlyList<Part>> parts, IReadOnlyList<CapturedRun> moved) = RunRecorder.PartsOf(runs, set?.Grid.BeatsPerBar ?? 4);
        string summary = CaptureEdit.Summary(runs, moved);
        host.Capture(parts, "Captured the performance: " + summary);
        Say(summary + " One Undo takes it back.");
    }

    /// <summary>
    /// A play of the song began (the main window's Build and play; a Fuse or Pulse play is also seen on the grid by the timer). H4, owner 2026-11-26,
    /// "Build play should restart a set, maybe": the set is not stopped, it starts again on the new transport with the clips that were heard.
    /// </summary>
    public void SongStarted()
    {
        if (set is not null) _ = RestartAsync();
    }

    private bool restarting;

    private async Task RestartAsync()
    {
        if (set is not { } s || restarting) return;
        restarting = true;
        try
        {
            if (capture.IsChecked == true)
            {
                capture.IsChecked = false;
                CaptureChanged();   // the capture of before is written first: its beats belong to the old transport
            }

            bool ok = await s.RestartAsync();
            Say(ok ? "The song started: the set starts again on its first bar with the clips that were playing." : "No sound device could be opened.");
        }
        finally
        {
            restarting = false;
        }
    }

    private void Tick()
    {
        if (set is not { } s) return;
        if (!restarting && s.GridReplaced())
        {
            _ = RestartAsync();
            return;
        }

        foreach (LaneEvent e in s.Tick())
        {
            if (recorder.Recording) recorder.Confirm(e.Kind, e.Clip, e.Lane, s.Grid.BeatOf(e.Frame));
        }

        Paint();
        TickDecks(set, lastPeaks);
        PaintStage();
    }

    private void Quantized(bool beat)
    {
        if (set is not null) set.Engine.LaunchOn = beat ? Quantize.Beat : Quantize.Bar;
    }

    // the pads, the clock, the ribbon, the meter and the NOW/NEXT panel say what the set does now
    private void Paint()
    {
        PerformanceSet? s = set;
        long frame = s?.Heard() ?? 0;
        List<(string Lane, string Clip, PadKind Kind)> lights = [];
        foreach (PerformanceLane lane in layout.Lanes)
        {
            (string Clip, long At)? queued = s?.Engine.QueuedOn(lane.Name);
            (string Clip, long At)? playing = s?.Engine.PlayingOn(lane.Name);
            foreach (PerformanceClip clip in lane.Clips)
            {
                if (!pads.TryGetValue(Key(lane.Name, clip.Id), out PadButton? pad)) continue;
                PadView view = PadView.Idle;
                string state = string.Empty;
                if (s is not null)
                {
                    ClipSound? sound = s.SoundOf(lane.Name, clip.Id);
                    bool live = host.Mode == PlayMode.Pulse && sound is not null && sound.Why.Length == 0;
                    ClipStatus status = s.Engine.StatusOf(lane.Name, clip.Id);
                    view = PadViews.Of(
                        status, s.WhyNot(lane.Name, clip.Id), s.IsReady(lane.Name, clip.Id), s.Waits(lane.Name, clip.Id), live, frame,
                        playing is { } p && p.Clip == clip.Id ? p.At : null, queued is { } q && q.Clip == clip.Id ? q.At : null, s.Engine.LapOf(lane.Name), s.Grid.FramesPerBar);
                    state = view.Kind switch
                    {
                        PadKind.Cannot => "cannot play",
                        PadKind.Render => "RENDER",
                        PadKind.Queued => "Queued",
                        PadKind.Playing => s.Waits(lane.Name, clip.Id) ? "Playing (RENDER)" : "Playing",
                        _ => "Ready",
                    };
                }

                PadStyle look = style.Of(lane.Name, clip.Id);
                uint color = PerformancePalette.ColorOf(look.Tint ?? style.Lanes.GetValueOrDefault(lane.Name), lane.Name);
                string glyph = PerformanceStyleIcons.GlyphOf(look.Icon ?? (PerformanceRoles.OfLane(lane.Name) is { } role ? PerformanceRoles.IconOf(role) : null));
                int laneIndex = layout.Lanes.ToList().FindIndex(l => l.Name == lane.Name), padIndex = lane.Clips.ToList().FindIndex(c => c.Id == clip.Id);
                string key = PerformanceKeys.KeyOf(laneIndex, padIndex)?.ToString() ?? string.Empty;
                string sub = (key + (view.Detail.Length > 0 ? " · " + view.Detail : string.Empty)).Trim(' ', '·');
                pad.Look(look.Caption ?? clip.Label, sub, glyph, look.Image is null ? null : PadImages.Load(host.ProjectRoot, look.Image), color);
                pad.Show(view, selected is { } pick && pick.Lane == lane.Name && pick.Clip == clip.Id);
                AutomationProperties.SetHelpText(pad, state);
                lights.Add((lane.Name, clip.Id, view.Kind));
            }
        }

        SendLeds(lights);
        PaintStrip(s, frame);
    }

    private void PaintStrip(PerformanceSet? s, long frame)
    {
        if (s is null)
        {
            clock.Text = "1.1";
            clockNote.Text = ClockNote(null);
            dots.Show([]);
            nowText.Text = "—";
            nextText.Text = "—";
            meter.Show(0, 0);
            meterNote.Text = string.Empty;
            ribbon.Show([], [], 1, RibbonView.Behind);
            deckText.Text = DeckText();
            deckText2.Text = DeckText();
            foreach (PerformanceScene scene in layout.Scenes) SetSceneText(scene, SceneText(scene, null));
            return;
        }

        clock.Text = PerformanceClock.Text(frame, s.Grid);
        clockNote.Text = ClockNote(s);
        dots.Show(PerformanceClock.Dots(frame, s.Grid));
        List<string> playingNames = [], queuedNames = [];
        List<(string, uint)> laneRows = [];
        List<RibbonBar> bars = [];
        double nowBar = frame / (double)s.Grid.FramesPerBar;
        for (int i = 0; i < layout.Lanes.Count; i++)
        {
            PerformanceLane lane = layout.Lanes[i];
            laneRows.Add((lane.Name, PerformancePalette.ColorOf(style.Lanes.GetValueOrDefault(lane.Name), lane.Name)));
            (string Clip, long At)? playing = s.Engine.PlayingOn(lane.Name), queued = s.Engine.QueuedOn(lane.Name);
            if (playing is { } p && lane.Clips.FirstOrDefault(c => c.Id == p.Clip) is { } pc) playingNames.Add(style.Of(lane.Name, pc.Id).Caption ?? pc.Label);
            if (queued is { } q && lane.Clips.FirstOrDefault(c => c.Id == q.Clip) is { } qc) queuedNames.Add(style.Of(lane.Name, qc.Id).Caption ?? qc.Label);
            double fpb = s.Grid.FramesPerBar;
            bars.AddRange(RibbonView.BarsOf(
                i, lane.Mode == LaneMode.Loop, nowBar, playing is { } pp ? pp.At / fpb : null, s.Engine.LapOf(lane.Name) / fpb,
                queued is { } qq ? qq.At / fpb : null, queued is { } q2 ? s.LengthOf(lane.Name, q2.Clip) / fpb : 0));
        }

        ribbon.Show(laneRows, bars, RibbonView.FirstBarNumber(nowBar), RibbonView.HeadOf(nowBar));
        nowText.Text = playingNames.Count == 0 ? "—" : string.Join(" · ", playingNames);
        nextText.Text = queuedNames.Count == 0 ? "—" : string.Join(" · ", queuedNames) + (lastScene is { } ls && ls.At > frame
            && layout.Scenes.FirstOrDefault(x => x.Id == ls.Scene) is { } sc ? " → scene " + sc.Name : string.Empty);
        deckText.Text = DeckText();
        deckText2.Text = DeckText();
        (int left, int right) = s.TakePeaks();
        lastPeaks = (left, right);
        double dl = PerformanceClock.Db(left), dr = PerformanceClock.Db(right);
        levelLeft = Math.Max(dl, levelLeft - 1.5);   // a fall of 1.5 dB a frame: readable, not jumpy
        levelRight = Math.Max(dr, levelRight - 1.5);
        peakHold = Math.Max(Math.Max(dl, dr), peakHold - 0.15);
        meter.Show(PerformanceClock.Fill(levelLeft), PerformanceClock.Fill(levelRight));
        meterNote.Text = "peak " + peakHold.ToString("0.0", CultureInfo.InvariantCulture) + " dB";
        foreach (PerformanceScene scene in layout.Scenes) SetSceneText(scene, SceneText(scene, frame));
    }

    private void SetSceneText(PerformanceScene scene, string text)
    {
        if (sceneCards.TryGetValue(scene.Id, out Border? card) && card.Tag is TextBlock sub && sub.Text != text) sub.Text = text;
        long heard = set?.Heard() ?? 0;
        bool picked = set is not null && lastScene is { } l && l.Scene == scene.Id;
        bool next = picked && lastScene!.Value.At > heard;
        bool now = picked && !next;
        if (card is null) return;
        card.BorderBrush = now ? PerformancePalette.Cyan : PerformancePalette.Line;
        card.Background = now ? PerformancePalette.Solid(0x2DE2FF, 28) : PerformancePalette.Panel;
        card.Effect = now ? PerformanceGlow.Of(0x2DE2FF, 16, 0.55) : null;
        if (sceneDash.TryGetValue(scene.Id, out System.Windows.Shapes.Rectangle? dash)) dash.Visibility = next ? Visibility.Visible : Visibility.Collapsed;
    }

    private string ClockNote(PerformanceSet? s)
    {
        string bpm = host.Tempo > 0 ? host.Tempo.ToString("0.#", CultureInfo.InvariantCulture) + " BPM" : string.Empty;
        string meterText = s is null ? string.Empty : s.Grid.BeatsPerBar.ToString("0.#", CultureInfo.InvariantCulture) + " beats";
        return string.Join("  ", new[] { "BAR · BEAT", bpm, meterText, host.Mode.ToString().ToUpperInvariant() }.Where(x => x.Length > 0));
    }

    private string DeckText()
    {
        int a = layout.Decks.Count(d => d.Value == 'A'), b = layout.Decks.Count(d => d.Value == 'B');
        return $"Deck A {a.ToString(CultureInfo.InvariantCulture)} lanes   Deck B {b.ToString(CultureInfo.InvariantCulture)} lanes";
    }

    private void Say(string text) => status.Text = text;

    private static string Key(string lane, string clip) => lane + "\t" + clip;

    private static void Named(DependencyObject element, string name) => AutomationProperties.SetName(element, name);
}
