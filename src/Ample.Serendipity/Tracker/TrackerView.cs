using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Ample.Tracker;

namespace Ample.Serendipity.Tracker;

/// <summary>
/// The workspace of a tracker module: the transport, the order list, the pattern with the heads of its channels, and the side panels. A tab, a window of a block and a module
/// file show the same one; what can be written is up to its <see cref="TrackerHost"/>.
/// </summary>
public sealed partial class TrackerView : UserControl
{
    private readonly Controls.PathTextBlock status = new() { Margin = new Thickness(8, 3, 8, 4), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Border readOnly = new() { Padding = new Thickness(10, 5, 10, 5), Visibility = Visibility.Collapsed };
    private readonly Controls.PathTextBlock broken = new() { Margin = new Thickness(10, 4, 10, 4), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
    private readonly TextBlock patternTitle = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 8, 0), FontWeight = FontWeights.SemiBold };
    private readonly TabControl side = new() { MinWidth = 260 };
    private readonly List<(string Name, ITrackerPanel Panel)> panels = [];
    private readonly DispatcherTimer said = new() { Interval = TimeSpan.FromSeconds(6) };
    private bool asked;   // the question before a module file is made editable comes once
    private const double OrderWidth = 150, PatternLeast = 220, SideWidth = 330;
    private bool closed;
    private bool narrow;   // the side panels are smaller than they want to be

    /// <summary>Initializes a new instance of the <see cref="TrackerView"/> class.</summary>
    /// <param name="host">Where the module comes from.</param>
    /// <param name="sound">Where it sounds; null for the output of the Studio.</param>
    public TrackerView(TrackerHost host, ITrackerOutput? sound = null)
    {
        Controller = new TrackerController(host);
        output = sound ?? new StudioTrackerOutput();
        Grid = new TrackerGrid(Controller);
        AutomationProperties.SetName(this, "Tracker " + host.Name);
        AutomationProperties.SetAutomationId(this, "TrackerView");
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        AutomationProperties.SetAutomationId(status, "TrackerStatus");
        SetResourceReference(BackgroundProperty, "Back");
        SetResourceReference(ForegroundProperty, "Text");
        broken.SetResourceReference(TextBlock.ForegroundProperty, "Error");
        Content = Layout();
        keys = new PatternFront(this);
        Grid.GotKeyboardFocus += (_, _) => TakeNotes();
        Grid.LostKeyboardFocus += (_, _) => LeaveNotes();
        Grid.Commanded += Do;
        Grid.Pianoed += Piano;
        Grid.Typed += c => Controller.Do((g, m) => Allowed() ? g.Type(m, c) : null);
        Grid.MenuAsked += at => OpenMenu(at);
        Controller.Changed += Read;
        Controller.Moved += Moved;
        Controller.Said += Say;
        Controller.Sounded += Hear;
        said.Tick += (_, _) =>
        {
            said.Stop();
            ShowPlace();
        };
        PreviewKeyDown += WindowKeys;
        TrackerEditorSettings.Changed += ReadSettings;
        ReadSettings();
        StartSound();
        Controller.Refresh();
    }

    /// <summary>Gets the working part.</summary>
    public TrackerController Controller { get; }

    /// <summary>Gets the pattern.</summary>
    public TrackerGrid Grid { get; }

    /// <summary>Raised with a line for the status bar of the window around it.</summary>
    public event Action<string>? StatusChanged;

    /// <summary>Gets what the status line says.</summary>
    public string StatusText => status.Text;

    private TrackerHost Host => Controller.Host;

    /// <summary>Shows a side panel.</summary>
    /// <param name="name">Song, Instrument, Sample, Envelope, Tuning, Plugins, Compatibility or Message.</param>
    public void ShowPanel(string name)
    {
        int at = panels.FindIndex(p => p.Name == name);
        if (at >= 0) side.SelectedIndex = at;
    }

    /// <summary>The panel with a name, for the view that shows it and for tests.</summary>
    /// <typeparam name="T">The kind of panel.</typeparam>
    /// <returns>The panel.</returns>
    public T PanelOf<T>()
        where T : class => panels.Select(p => p.Panel).OfType<T>().First();

    /// <summary>Goes to a place that a message names: the row of a pattern, or the thing in its panel.</summary>
    /// <param name="place">The place.</param>
    public void GoTo(TrackerPlace place)
    {
        if (Controller.Module is null) return;
        if (place.Pattern >= 0)
        {
            Controller.Do((g, m) => new TrackerGridStep(Shown(g, m, place.Pattern).Click(m, new TrackerGridPlace(Math.Max(0, place.Row), Math.Max(1, place.Channel), TrackerColumn.Note))));
            Grid.Focus();
        }
        else if (place.Line >= 0)
        {
            Host.ShowSource?.Invoke(place.Line);
        }
    }

    /// <summary>Does something when the module is there: at once, or after the first read.</summary>
    /// <param name="then">What to do.</param>
    internal void WhenReady(Action then)
    {
        ArgumentNullException.ThrowIfNull(then);
        if (Controller.Module is not null)
        {
            then();
            return;
        }

        void Once()
        {
            if (Controller.Module is null) return;
            Controller.Changed -= Once;
            then();
        }

        Controller.Changed += Once;
    }

    /// <summary>Ends the sound and the work; the view is not used again.</summary>
    public void Close()
    {
        if (closed) return;
        closed = true;
        LeaveNotes();
        TrackerEditorSettings.Changed -= ReadSettings;
        said.Stop();
        songWork?.Cancel();
        EndSound();
        Controller.Close();
    }

    // the first order that plays a pattern, or the pattern by itself when none does
    private static TrackerGridModel Shown(TrackerGridModel g, TrackerModule m, int pattern)
    {
        if (g.Pattern == pattern) return g;
        int order = g.Sequence < m.Sequences.Length ? m.Sequences[g.Sequence].Orders.IndexOf((ushort)pattern) : -1;
        return order >= 0 ? g.GoTo(m, order, 0) : (g with { Pattern = Math.Clamp(pattern, 0, Math.Max(0, m.Patterns.Length - 1)), Row = 0, Selection = null }).Inside(m);
    }

    internal static Button Tool(string content, string name, string tip, Action run)
    {
        Button b = new() { Content = content, ToolTip = tip, Margin = new Thickness(0, 0, 4, 0), Padding = new Thickness(8, 2, 8, 2) };
        AutomationProperties.SetName(b, name);
        b.Click += (_, _) => run();
        return b;
    }

    internal static System.Windows.Controls.Primitives.ToggleButton Toggle(string content, string name, string tip, Action<bool> run)
    {
        System.Windows.Controls.Primitives.ToggleButton b = new() { Content = content, ToolTip = tip, Margin = new Thickness(0, 0, 4, 0), Padding = new Thickness(8, 2, 8, 2) };
        AutomationProperties.SetName(b, name);
        b.Click += (_, _) => run(b.IsChecked == true);
        return b;
    }

    internal static MenuItem Item(string header, Action run, string? tip = null, bool enabled = true, string? keys = null)
    {
        MenuItem item = new() { Header = header.Replace("_", "__", StringComparison.Ordinal), ToolTip = tip, IsEnabled = enabled, InputGestureText = keys ?? string.Empty };
        item.Click += (_, _) => run();
        return item;
    }

    private DockPanel Layout()
    {
        DockPanel root = new();
        void Top(UIElement part)
        {
            DockPanel.SetDock(part, Dock.Top);
            root.Children.Add(part);
        }

        Top(ReadOnlyBar());
        Top(broken);
        Top(Transport());
        DockPanel.SetDock(status, Dock.Bottom);
        root.Children.Add(status);
        System.Windows.Controls.Grid areas = new();
        areas.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(OrderWidth), MinWidth = 60 });
        areas.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        areas.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = PatternLeast });
        areas.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        areas.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(SideWidth), MinWidth = 60 });
        UIElement[] parts = [OrderArea(), Splitter(), PatternArea(), Splitter(), side];
        for (int i = 0; i < parts.Length; i++)
        {
            System.Windows.Controls.Grid.SetColumn(parts[i], i);
            areas.Children.Add(parts[i]);
        }

        AddPanel("Instrument", new TrackerInstrumentPanel(this));
        AddPanel("Sample", new TrackerSamplePanel(this));
        AddPanel("Envelope", new TrackerEnvelopePanel(this));
        AddPanel("Song", new TrackerSongPanel(this));
        AddPanel("Tuning", new TrackerTuningPanel(this));
        AddPanel("Plugins", new TrackerPluginPanel(this));
        AddPanel("Compatibility", new TrackerCompatibilityPanel(this));
        AddPanel("Message", new TrackerMessagePanel(this));
        AutomationProperties.SetName(side, "Side panel");
        SizeChanged += (_, e) => Fit(areas, e.NewSize.Width);   // of the view: a grid that is too small for its columns says the width of the columns
        side.SelectionChanged += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, side)) RefreshPanel();   // a list inside a panel raises the same event
        };
        root.Children.Add(areas);
        return root;
    }

    private static GridSplitter Splitter()
    {
        GridSplitter s = new() { Width = 5, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch, ResizeBehavior = GridResizeBehavior.PreviousAndNext };
        s.SetResourceReference(BackgroundProperty, "Line");
        AutomationProperties.SetName(s, "Resize");
        return s;
    }

    // in a narrow window the order list and the side panel give way before anything is pushed out of view; they get their width back with the room
    private void Fit(System.Windows.Controls.Grid areas, double width)
    {
        ColumnDefinition orderColumn = areas.ColumnDefinitions[0], sideColumn = areas.ColumnDefinitions[4];
        double over = OrderWidth + PatternLeast + SideWidth + 10 - width;
        if (over <= 0 && !narrow) return;   // the widths a person dragged stay
        narrow = over > 0;
        double fromSide = Math.Clamp(over, 0, SideWidth - 180), fromOrders = Math.Clamp(over - fromSide, 0, OrderWidth - 60);
        sideColumn.Width = new GridLength(SideWidth - fromSide);
        orderColumn.Width = new GridLength(OrderWidth - fromOrders);
    }

    private void AddPanel(string name, ITrackerPanel panel)
    {
        ScrollViewer scroll = new()
        {
            Content = panel,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(8),
        };
        TabItem tab = new() { Header = name, Content = scroll };
        tab.SetResourceReference(StyleProperty, "PageTab");   // the usual tab shows a cross, and a panel does not close
        AutomationProperties.SetName(tab, name);
        AutomationProperties.SetName((UIElement)panel, name + " panel");
        side.Items.Add(tab);
        panels.Add((name, panel));
    }

    private Border ReadOnlyBar()
    {
        DockPanel line = new();
        Button make = Tool("Make it editable", "Make it editable", "Writes the module as text with its samples next to it. The original file stays as it is.", () => _ = MakeEditableAsync());
        DockPanel.SetDock(make, Dock.Right);
        line.Children.Add(make);
        line.Children.Add(new TextBlock { Text = "This is the original file. Make it editable to change it.", VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
        readOnly.Child = line;
        readOnly.SetResourceReference(Border.BackgroundProperty, "Panel");
        AutomationProperties.SetAutomationId(make, "TrackerMakeEditable");
        return readOnly;
    }

    private DockPanel PatternArea()
    {
        DockPanel area = new();
        DockPanel tools = new() { Margin = new Thickness(0, 4, 0, 4) };
        StackPanel right = new() { Orientation = Orientation.Horizontal };
        right.Children.Add(Tool("-", "Smaller text", "Smaller text: more channels fit", () => Grid.FontSize -= 1));
        right.Children.Add(Tool("+", "Larger text", "Larger text", () => Grid.FontSize += 1));
        Button menu = Tool("Pattern…", "Pattern…", "Everything that changes the pattern, the selection, the channels and the song", () => OpenMenu(null));
        right.Children.Add(menu);
        DockPanel.SetDock(right, Dock.Right);
        tools.Children.Add(right);
        tools.Children.Add(patternTitle);
        DockPanel.SetDock(tools, Dock.Top);
        area.Children.Add(tools);
        UIElement heads = Heads();
        DockPanel.SetDock(heads, Dock.Top);
        area.Children.Add(heads);
        Border frame = new() { BorderThickness = new Thickness(1), Child = Grid };
        frame.SetResourceReference(Border.BorderBrushProperty, "Line");
        Grid.GotKeyboardFocus += (_, _) => frame.SetResourceReference(Border.BorderBrushProperty, "Accent");
        Grid.LostKeyboardFocus += (_, _) => frame.SetResourceReference(Border.BorderBrushProperty, "Line");
        area.Children.Add(frame);
        return area;
    }

    // the module is another one, or cannot be read now
    private void Read()
    {
        readOnly.Visibility = Host.MakeEditable is not null && !Controller.Editable ? Visibility.Visible : Visibility.Collapsed;
        broken.Visibility = Controller.Problem is null ? Visibility.Collapsed : Visibility.Visible;
        broken.Text = Controller.Problem is { } problem ? "This text cannot be read, so the last module that could be read is shown. " + problem : string.Empty;
        AutomationProperties.SetItemStatus(this, broken.Text);
        ReadOrders();
        ReadHeads();
        ReadTransport();
        RefreshPanel();
        ShowPlace();
        MusicChanged();
    }

    private void Moved()
    {
        ShowOrder();
        ReadHeads();
        ReadTransport();
        RefreshPanel();
        if (!said.IsEnabled) ShowPlace();
    }

    private void RefreshPanel()
    {
        if (side.SelectedIndex >= 0 && side.SelectedIndex < panels.Count) panels[side.SelectedIndex].Panel.Refresh();
    }

    private void ShowPlace()
    {
        if (Controller.Module is not { } module)
        {
            patternTitle.Text = string.Empty;
            return;
        }

        TrackerGridModel g = Controller.Grid;
        string name = g.Pattern < module.Patterns.Length ? module.Patterns[g.Pattern].Name : string.Empty;
        patternTitle.Text = $"Pattern {TrackerCells.Two(g.Pattern)}{(name.Length > 0 ? " " + name : string.Empty)} ({TrackerCells.Number(g.Rows(module))} rows)";
        status.Text = g.Status(module);
    }

    private void Say(string line)
    {
        status.Text = line;
        said.Stop();
        said.Start();
        StatusChanged?.Invoke(line);
    }

    private void ReadSettings()
    {
        TrackerEditorSettings s = TrackerEditorSettings.Shared;
        Grid.Scheme = s.Scheme;
        Grid.OwnKeys = s.Keys;
        if (Grid.FontSize != s.FontSize) Grid.FontSize = s.FontSize;
        Controller.Set(g => g with { KeepTiming = s.KeepTiming, WrapOrders = s.WrapOrders, ChordChannels = s.ChordChannels });
    }

    // Undo belongs to the text behind the module, whatever box has the focus; a text box keeps its own Undo while something is typed in it
    private void WindowKeys(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt) || !Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) return;
        if (e.OriginalSource is TextBox { CanUndo: true } box && box.IsKeyboardFocused && e.Key == Key.Z) return;
        bool shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        if (e.Key == Key.F6 && !Grid.IsKeyboardFocused) NextArea(shift ? -1 : 1);   // the grid does its own keys; from any other area it goes on round
        else if (e.Key == Key.Z && !shift && Host.Undo is { } undo) undo();
        else if ((e.Key == Key.Y || (e.Key == Key.Z && shift)) && Host.Redo is { } redo) redo();
        else return;
        e.Handled = true;
    }

    /// <summary>Whether a change may be made now; in a module file the first key asks whether it must be made editable.</summary>
    /// <returns>Whether it may.</returns>
    internal bool Allowed()
    {
        if (Controller.Editable) return true;
        if (Controller.Grid.Record && !asked && Host.MakeEditable is not null)
        {
            asked = true;
            // fire-and-forget-ok: it catches its errors and says them
            _ = Dispatcher.BeginInvoke(() => _ = MakeEditableAsync(ask: true));
        }
        else
        {
            Say("This is the original file. Make it editable first.");
        }

        return false;
    }

    private async Task MakeEditableAsync(bool ask = false)
    {
        if (Host.MakeEditable is not { } make) return;
        if (ask && Ask("Make it editable?", "The original file stays as it is. AMPLE writes the module as text, with its samples next to it, and this opens instead.",
            ["Make it editable", "Cancel"]) != 0) return;
        try
        {
            await make();
        }
        catch (Exception ex) when (ex is Ample.Core.Abstractions.AmpleException or System.IO.IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Say(ex.Message);
        }
    }

    internal int Ask(string title, string message, IReadOnlyList<string> answers) =>
        Asked is { } test ? test(title, message) : Window.GetWindow(this) is { } owner ? ChoiceDialog.Ask(owner, title, message, answers) : -1;

    /// <summary>Gets or sets what answers questions instead of a window: the number of the answer. For tests.</summary>
    internal Func<string, string, int>? Asked { get; set; }
}

/// <summary>A side panel of the tracker.</summary>
public interface ITrackerPanel
{
    /// <summary>Shows what is chosen now. It is only called while the panel is in view.</summary>
    void Refresh();
}
