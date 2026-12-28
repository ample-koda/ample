using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Ample.Serendipity;

/// <summary>
/// The lanes of a song in AMPLE Metal: the channel rack beside the Playlist in one view, and the mixer under every view, with the way of the chosen sound above its strips. They are the same
/// views as in the other themes, in another place. The grips keep their own shares (<see cref="LanesLayout.RackWide"/> and <see cref="LanesLayout.MixerUnder"/>).
/// </summary>
public sealed partial class SongDocument
{
    private const double GripSize = StudioSizes.Gap;
    private readonly Grid besideGrid = new();
    private readonly SoundPathRow soundPath = new();
    private bool mixerLent;

    // whether the lanes stand beside each other: the theme is chosen once, at the start
    private static bool Beside => StudioMaterials.On;

    private void MakeBeside()
    {
        lanesTab = new TabItem { Header = "Lanes", Content = lanesGrid, Visibility = Visibility.Collapsed };
        TellKoda(lanesTab);
        for (int i = 0; i < 3; i++) lanesGrid.ColumnDefinitions.Add(new ColumnDefinition());
        AddFrame(LanePart.Rack, "Channel rack", HostOf(LanePart.Rack));
        AddFrame(LanePart.Playlist, "Playlist", PlaylistBar(HostOf(LanePart.Playlist)));
        Grid.SetColumn(laneFrames[LanePart.Playlist], 2);
        GridSplitter between = Grip("Resize the channel rack", GridResizeDirection.Columns);
        Grid.SetColumn(between, 1);
        lanesGrid.Children.Add(laneFrames[LanePart.Rack]);
        lanesGrid.Children.Add(between);
        lanesGrid.Children.Add(laneFrames[LanePart.Playlist]);
        lanesGrid.SizeChanged += (_, e) => { if (e.WidthChanged) ShowBeside(); };
        ViewTabPanel.SetFirst(lanesTab, true);
        Iconed(lanesTab, StudioIcons.Lanes);
        views.Items.Add(lanesTab);
        tempoLanes[^1].Visibility = Visibility.Collapsed;   // the tempo stands in the bar of the window; its changes over the song stand above the arrangement

        for (int i = 0; i < 3; i++) besideGrid.RowDefinitions.Add(new RowDefinition());
        DockPanel under = new() { LastChildFill = true };
        DockPanel.SetDock(soundPath, Dock.Top);
        under.Children.Add(soundPath);
        under.Children.Add(HostOf(LanePart.Mixer));
        AddFrame(LanePart.Mixer, "Mixer", under);
        Grid.SetRow(laneFrames[LanePart.Mixer], 2);
        GridSplitter above = Grip("Resize the mixer", GridResizeDirection.Rows);
        Grid.SetRow(above, 1);
        besideGrid.Children.Add(above);
        besideGrid.Children.Add(laneFrames[LanePart.Mixer]);
        laneFrames[LanePart.Mixer].SizeChanged += (_, e) => { if (mixerLent && e.HeightChanged) ShowPathFor(e.NewSize.Height); };
        soundPath.SizeChanged += (_, e) => { if (mixerLent && e.HeightChanged) ShowPathFor(laneFrames[LanePart.Mixer].ActualHeight); };
        besideGrid.SizeChanged += (_, e) => { if (e.HeightChanged) ShowBeside(); };
        double choice = mixer.ChoiceHeight;
        mixer.MixersChanged += () =>
        {
            // the row with the choice of the mixer came or went: it takes its height from the same place
            if (mixer.ChoiceHeight == choice) return;
            choice = mixer.ChoiceHeight;
            Dispatcher.BeginInvoke(() =>
            {
                ShowLanes();
                if (Beside) ShowPathFor(laneFrames[LanePart.Mixer].ActualHeight);
            });
        };

        soundPath.Chosen += block => board.SelectBlock(block);
        soundPath.Opened += OpenStep;
        soundPath.OpensOf = OpensOf;
        bool shown = false;   // the block that is chosen while a song opens does not move the mixer away from its start
        SelectionChanged += _ =>
        {
            ShowSoundPath();
            if (shown) FollowInMixer();
        };
        Checked += _ =>
        {
            ShowSoundPath();
            shown = true;
        };
        soundPath.IsVisibleChanged += (_, e) => { if (e.NewValue is true) ShowSoundPath(); };
        playlist.NoteArtOf = timeline.NoteArtOf = NoteArtOf;
    }

    private void AddFrame(LanePart part, string name, UIElement content)
    {
        Border frame = new() { Child = content };
        System.Windows.Automation.AutomationProperties.SetName(HostOf(part), name);
        frame.PreviewMouseDown += (_, _) => UseLane(part);
        frame.IsKeyboardFocusWithinChanged += (_, e) => { if (e.NewValue is true) UseLane(part); };
        laneFrames[part] = frame;
    }

    private GridSplitter Grip(string name, GridResizeDirection direction)
    {
        GridSplitter grip = new() { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch, ResizeBehavior = GridResizeBehavior.PreviousAndNext, ResizeDirection = direction };
        grip.Background = StudioMaterials.Edge.Brush;
        System.Windows.Automation.AutomationProperties.SetName(grip, name);
        grip.DragCompleted += (_, _) => KeepBeside(direction);
        grip.KeyUp += (_, e) => { if (e.Key is Key.Up or Key.Down or Key.Left or Key.Right) KeepBeside(direction); };
        return grip;
    }

    // the name of the view and what only changes how it looks: groups open or closed, the width of a bar
    private DockPanel PlaylistBar(UIElement view)
    {
        DockPanel bar = new() { Height = StudioSizes.ViewHead, Background = StudioMaterials.PanelHead(), LastChildFill = true };
        TextBlock name = new() { Text = "Playlist", FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 10, 0) };
        name.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        bar.Children.Add(name);

        Button Add(string text, string tip, Dock side, Action run)
        {
            Button button = new() { Content = text, ToolTip = tip, Padding = new Thickness(9, 0, 9, 0), Margin = new Thickness(0, 5, 5, 5), VerticalContentAlignment = VerticalAlignment.Center };
            System.Windows.Automation.AutomationProperties.SetName(button, tip);
            button.Click += (_, _) => run();
            DockPanel.SetDock(button, side);
            bar.Children.Add(button);
            return button;
        }

        AddTrackSwitch(bar);
        Button expand = Add("Expand", "Open every group", Dock.Left, () => playlist.CloseGroups(false));
        Button collapse = Add("Collapse", "Close every group", Dock.Left, () => playlist.CloseGroups(true));
        TracksSwitched += () => expand.Visibility = collapse.Visibility = tracksMode ? Visibility.Collapsed : Visibility.Visible;   // tracks have no groups
        AddTools(bar);
        AddGrid(bar);
        Add("\u2194 +", "Wider bars (Ctrl and the wheel)", Dock.Right, () => { if (tracksMode) tracksView?.ZoomBars(1); else playlist.ZoomBars(1); });
        Add("\u2194 -", "Narrower bars (Ctrl and the wheel)", Dock.Right, () => { if (tracksMode) tracksView?.ZoomBars(-1); else playlist.ZoomBars(-1); });
        Add("\u2195 +", "Higher lines (Ctrl+Shift and the wheel)", Dock.Right, () => { if (tracksMode) tracksView?.ZoomLines(1); else playlist.ZoomLines(1); });
        Add("\u2195 -", "Lower lines (Ctrl+Shift and the wheel)", Dock.Right, () => { if (tracksMode) tracksView?.ZoomLines(-1); else playlist.ZoomLines(-1); });
        Add("Fit", "The whole song in view", Dock.Right, () => { if (tracksMode) tracksView?.FitSong(); else playlist.FitSong(); });
        Grid search = SearchBox();   // it takes what is left between the buttons
        bar.Children.Add(search);
        bar.SizeChanged += (_, e) =>
        {
            // a narrow window: the buttons stay whole, first the name and then the search field give way
            name.Visibility = e.NewSize.Width < 760 ? Visibility.Collapsed : Visibility.Visible;
            search.Visibility = e.NewSize.Width < 700 ? Visibility.Collapsed : Visibility.Visible;
        };
        DockPanel page = new() { LastChildFill = true };
        DockPanel.SetDock(bar, Dock.Top);
        page.Children.Add(bar);
        page.Children.Add(WithTracks(view));
        return page;
    }

    // a button for each tool; the one in use is lit, also when the mouse scheme chose it
    private void AddTools(DockPanel bar)
    {
        StackPanel tools = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 5, 5, 5) };
        System.Windows.Automation.AutomationProperties.SetName(tools, "Tools of the Playlist");
        List<(System.Windows.Controls.Primitives.ToggleButton Button, PlaylistTool Tool)> all = [];
        void Paint()
        {
            foreach ((System.Windows.Controls.Primitives.ToggleButton button, PlaylistTool own) in all) button.IsChecked = own == playlist.Tool;
        }

        void Tool(PlaylistTool own, System.Windows.Media.Geometry icon, string tip, string command)
        {
            System.Windows.Controls.Primitives.ToggleButton button = new()
            {
                Content = new BarGlyph { Data = icon },
                ToolTip = tip,
                MinHeight = 24,
                MinWidth = 26,
                Padding = new Thickness(4, 0, 4, 0),
                Margin = new Thickness(0, 0, 2, 0),
                Focusable = false,
            };
            button.SetResourceReference(StyleProperty, "BarIconToggle");
            System.Windows.Automation.AutomationProperties.SetName(button, tip);
            button.Click += (_, _) =>
            {
                playlist.Tool = own;
                Paint();   // a click on the one that is lit keeps it lit
            };
            button.ToolTipOpening += (_, _) => button.ToolTip = tip + KeyMap.Hint(command);   // the keys can change
            all.Add((button, own));
            tools.Children.Add(button);
        }

        Tool(PlaylistTool.Select, StudioIcons.Select, "Select and move clips", "pl-tool-select");
        Tool(PlaylistTool.Draw, StudioIcons.Draw, "Draw clips", "pl-tool-draw");
        Tool(PlaylistTool.Cut, StudioIcons.Cut, "Cut clips", "pl-tool-cut");
        Tool(PlaylistTool.Erase, StudioIcons.Erase, "Erase clips", "pl-tool-erase");
        Tool(PlaylistTool.Mute, StudioIcons.Silence, "Mute lines or tracks for listening", "pl-tool-mute");
        playlist.ToolChanged += Paint;
        tools.Loaded += (_, _) =>
        {
            StudioBehaviour.Changed -= Paint;
            StudioBehaviour.Changed += Paint;
            Paint();
        };
        tools.Unloaded += (_, _) => StudioBehaviour.Changed -= Paint;
        DockPanel.SetDock(tools, Dock.Left);
        bar.Children.Add(tools);
    }

    // the grid of the clips: a click opens the choice, the wheel goes one further
    private void AddGrid(DockPanel bar)
    {
        const string Tip = "Where clips go when they are dragged (hold Alt for the finest step). Patterns stay on whole bars.";
        Button button = new() { ToolTip = Tip, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(0, 5, 5, 5), VerticalContentAlignment = VerticalAlignment.Center };
        void Paint()
        {
            string text = "Snap: " + PlaylistView.GridNames[playlist.GridIndex];
            button.Content = text + " ▾";
            System.Windows.Automation.AutomationProperties.SetName(button, text);
        }

        button.Click += (_, _) =>
        {
            ContextMenu menu = new() { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            for (int i = 0; i < PlaylistView.GridNames.Count; i++)
            {
                int own = i;
                MenuItem item = new() { Header = PlaylistView.GridNames[i], IsCheckable = true, IsChecked = playlist.GridIndex == i, IsEnabled = i == 0 || playlist.HasFinePlaces };
                item.Click += (_, _) => playlist.GridIndex = own;
                menu.Items.Add(item);
            }

            menu.IsOpen = true;
        };
        button.PreviewMouseWheel += (_, e) =>
        {
            if (playlist.HasFinePlaces) playlist.GridIndex += e.Delta < 0 ? 1 : -1;
            e.Handled = true;
        };
        playlist.GridChanged += Paint;
        Paint();
        DockPanel.SetDock(button, Dock.Left);
        bar.Children.Add(button);
    }

    // the field that finds a line by its name or by one of its blocks; Esc empties it
    private Grid SearchBox()
    {
        FindField? field = null;
        Grid box = FindBox("Find a line by its name or by one of its blocks", text =>
        {
            playlist.Search = text;
            if (tracksView is not null) tracksView.Search = text;
            System.Windows.Automation.AutomationProperties.SetItemStatus(field!, playlist.Search.Length == 0 ? string.Empty : $"{playlist.Found} found");
        });
        field = box.Children.OfType<FindField>().First();
        System.Windows.Automation.AutomationProperties.SetName(field, "Find a line");
        return box;
    }

    private static Grid FindBox(string tip, Action<string> changed)
    {
        Grid box = new() { MaxWidth = 170, MinWidth = 44, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 5, 5, 5) };
        TextBlock hint = new() { Text = "Find", IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(7, 0, 2, 0) };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        FindField find = new() { VerticalContentAlignment = VerticalAlignment.Center, ToolTip = tip };
        System.Windows.Automation.AutomationProperties.SetName(find, tip);
        find.TextChanged += (_, _) =>
        {
            hint.Visibility = find.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            changed(find.Text);
        };
        box.Children.Add(find);
        box.Children.Add(hint);
        return box;
    }

    // the views stand above the mixer now
    private void EnterBeside()
    {
        if (!ReferenceEquals(Content, views)) return;
        Content = null;
        besideGrid.Children.Insert(0, views);
        Content = besideGrid;
    }

    /// <summary>Gives the mixer with the way of the chosen sound to the panel of the window; from then on it does not stand under the views of the song any more.</summary>
    /// <returns>The mixer, or null when the song has none to give (another theme).</returns>
    internal UIElement? LendMixer()
    {
        if (!Beside || !HasLanes) return null;
        Border frame = laneFrames[LanePart.Mixer];
        if (frame.Parent is ContentControl holder) holder.Content = null;
        if (mixerLent) return frame;
        mixerLent = true;
        besideGrid.Children.Remove(frame);
        ShowBeside();
        return frame;
    }

    // a low mixer gives the room of the way to its strips
    private void ShowPathFor(double room) => soundPath.Visibility = room >= soundPath.Height + mixer.ChoiceHeight + MixerStripPlan.StudioLeast + 6 ? Visibility.Visible : Visibility.Collapsed;

    // the names of the views have an icon; the text stays what a screen reader and a test find
    private void NameViewTabs()
    {
        foreach (TabItem tab in views.Items.OfType<TabItem>()) TellKoda(tab);
        if (!Beside) return;
        foreach ((int at, string icon) in new[] { (0, "IconBlocks"), (1, "IconSource"), (2, "IconArrangement"), (3, "IconPianoRoll"), (4, "IconMixer"), (5, "IconPlaylist") })
            Iconed((TabItem)views.Items[at], (System.Windows.Media.Geometry)Application.Current.FindResource(icon));
    }

    // the tab of a view is that view of the song, also before it is opened
    private void TellKoda(TabItem tab) => KodaTargets.SetItem(tab, () => KodaItems.Part(
        "the song " + System.IO.Path.GetFileNameWithoutExtension(Path), $"the {tab.Header} view", ViewSays(tab.Header as string), context: "its views"));

    private static string ViewSays(string? view) => view switch
    {
        "Lanes" => "The channel rack and the Playlist beside each other",
        "Blocks" => "The blocks of the song and the wires between them",
        "Source" => "The text of the song",
        "Arrangement" => "The blocks on the bars of the song",
        "Piano roll" => "The notes of a clip",
        "Mixer" => "The strips with the level and the pan of each sound",
        "Playlist" => "The clips of the song on their lines and tracks",
        _ => string.Empty,
    };

    private static void Iconed(TabItem tab, System.Windows.Media.Geometry icon)
    {
        FrameworkElementFactory row = new(typeof(StackPanel)), glyph = new(typeof(BarGlyph)), word = new(typeof(TextBlock));
        row.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        glyph.SetValue(BarGlyph.DataProperty, icon);
        glyph.SetValue(MarginProperty, new Thickness(3, 0, 6, 0));
        word.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding());
        word.SetValue(TextBlock.FontSizeProperty, 12.0);
        word.SetValue(MarginProperty, new Thickness(0, 4, 3, 4));
        row.AppendChild(glyph);
        row.AppendChild(word);
        tab.HeaderTemplate = new DataTemplate { VisualTree = row };
    }

    private void ShowBeside()
    {
        if (!HasLanes) return;
        bool rack = Lanes.Rack, list = Lanes.Playlist, both = rack && list;
        double wide = Math.Max(0, lanesGrid.ActualWidth - GripSize), share = Lanes.RackWide ?? StudioSizes.RackShare;
        lanesGrid.ColumnDefinitions[0].Width = rack ? new GridLength(both ? share : 1, GridUnitType.Star) : new GridLength(0);
        lanesGrid.ColumnDefinitions[1].Width = new GridLength(both ? GripSize : 0);
        lanesGrid.ColumnDefinitions[2].Width = list ? new GridLength(both ? 1 - share : 1, GridUnitType.Star) : new GridLength(0);
        lanesGrid.ColumnDefinitions[0].MinWidth = rack ? Math.Min(StudioSizes.LeastRack, wide * 0.4) : 0;
        lanesGrid.ColumnDefinitions[2].MinWidth = list ? Math.Min(StudioSizes.LeastPlaylist, wide * 0.5) : 0;

        double room = Math.Max(0, besideGrid.ActualHeight - GripSize);
        double under = Lanes.MixerUnder is { } kept ? room * kept : StudioSizes.MixerHeight(room);
        if (room < 1) under = StudioSizes.MixerMost;
        besideGrid.RowDefinitions[0].Height = new GridLength(1, GridUnitType.Star);
        bool below = Lanes.Mixer && !mixerLent;
        besideGrid.RowDefinitions[1].Height = new GridLength(below ? GripSize : 0);
        besideGrid.RowDefinitions[2].Height = new GridLength(below ? under : 0);
        if (!mixerLent) ShowPathFor(under);
        foreach ((LanePart part, Border frame) in laneFrames)
        {
            frame.Visibility = Lanes.Shows(part) || (part == LanePart.Mixer && mixerLent) ? Visibility.Visible : Visibility.Collapsed;   // the panel that has it opens and closes
        }
    }

    private void KeepBeside(GridResizeDirection direction)
    {
        if (direction == GridResizeDirection.Columns)
        {
            double rack = laneFrames[LanePart.Rack].ActualWidth, whole = rack + laneFrames[LanePart.Playlist].ActualWidth;
            if (whole > 1 && Lanes.Rack && Lanes.Playlist) Lanes.RackWide = rack / whole;
        }
        else if (besideGrid.ActualHeight > GripSize + 1)
        {
            Lanes.MixerUnder = laneFrames[LanePart.Mixer].ActualHeight / (besideGrid.ActualHeight - GripSize);
        }

        Lanes.Normalize();
        LanesMoved();
    }

    // the mixer that the chosen block goes into first; a chosen mixer is that mixer itself
    private void FollowInMixer()
    {
        if (Parsed is not { } doc || SelectedNode?.Name is not { } block) return;
        SoundStep? into = SoundPath.Of(doc, block).SkipWhile(s => s.Name != block).FirstOrDefault(s => s.Type is "mixer" or "bus");
        if (into is not null) mixer.FollowTo(into.Name);
    }

    private void ShowSoundPath()
    {
        if (Parsed is not { } doc) return;
        string? block = SelectedNode?.Name;
        IReadOnlyList<SoundStep> way = SoundPath.Of(doc, block);
        mixer.MarkWay([.. way.Select(s => s.Name)]);
        if (soundPath.IsVisible) soundPath.Show(way, block, GroupColours);
    }
}
