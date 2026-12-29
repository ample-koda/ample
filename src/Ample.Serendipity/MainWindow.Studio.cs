using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Shell;
using Ample.Serendipity.Playback;
using AvalonDock.Layout;

namespace Ample.Serendipity;

/// <summary>
/// The top of the window in AMPLE Metal: the same buttons and displays as in the other themes, in another order. The row of the menus has the search and the project; under it stand the file
/// buttons, one dark plate with the transport, the play mode, the displays and the volume, the switches, the hints and the keys of the panels.
/// </summary>
public partial class MainWindow
{
    private readonly List<TextBlock> toggleWords = [];
    private readonly List<(ToggleButton Key, string Panel)> panelKeys = [];
    private InfoMarquee? songName;
    private TextBlock? songMeter;
    private Border? songDisplay;
    private ToggleButton? countInButton;
    private Button? searchField;
    private TextBlock? searchKeys;
    private bool panelKeysAsked;
    private MixerPanel? mixerPanel;

    // called once, right after the window is made; does nothing in the other themes
    private void DressBar()
    {
        if (!StudioMaterials.On) return;
        DressTitle();
        Border frame = (Border)TopBar.Child;
        DockPanel inside = (DockPanel)frame.Child;
        frame.BorderThickness = default;
        frame.Padding = new Thickness(8, 0, 8, 0);
        TopBar.Height = StudioSizes.ToolBar;
        StatusBarFrame.Height = StudioSizes.StatusBar;

        // the place in the song is a thin line over the lower edge of the bar
        inside.Children.Remove(Position);
        inside.Children.Remove(BarRow);
        Position.VerticalAlignment = VerticalAlignment.Bottom;
        Position.Margin = new Thickness(-8, 0, -8, 0);
        Position.Resources["BarTopEdge"] = StudioMaterials.Edge.Brush;
        frame.Child = new Grid { Children = { BarRow, Position } };

        BarRow.Gap = 6;
        BarRow.Children.Clear();
        Border files = Zone(FileButtons(), 4);
        BarFold.SetNoMenu(files, true);   // the menus File and Edit have them
        BarRow.Children.Add(files);
        BarRow.Children.Add(DressPlate());
        BarRow.Children.Add(DressToggles());
        Plain(LoadZone);
        BarRow.Children.Add(LoadZone);
        Border panels = Zone(PanelButtons(), 2);
        BarFold.SetDockRight(panels, true);
        BarFold.SetNoMenu(panels, true);   // the menu View has them
        BarRow.Children.Add(panels);
        Hints.Width = double.NaN;
        Hints.MinWidth = StudioSizes.HintDisplay;
        BarFold.SetMostWidth(Hints, StudioSizes.HintMost);   // one line for most hints when the window has the room
        Hints.Height = StudioSizes.Display;
        Hints.MakeLow();
        Hints.VerticalAlignment = VerticalAlignment.Center;
        BarFold.SetDockRight(Hints, true);
        BarRow.Children.Add(Hints);
        // the tabs under the views do what these keys do; they stay for the windows that show the same state
        ViewsZone.Visibility = Visibility.Collapsed;
        MasterZone.Visibility = Visibility.Collapsed;
        BarRow.Children.Add(ViewsZone);
        BarRow.Children.Add(MasterZone);
        BarRow.Children.Add(OverflowButton);

        WindowFrame.Background = Dock.Background = StudioMaterials.Edge.Brush;
        Dock.Margin = new Thickness(-2);   // the docking library has a rim of its own
        Dock.AnchorableTitleTemplate = PanelTitle();
        Dock.GridSplitterWidth = Dock.GridSplitterHeight = StudioSizes.Gap;
        Dock.LayoutChanged += (_, _) => FollowDock();
        FollowDock();
        SizeChanged += (_, _) => FitBar();
        FitBar();
    }

    private void DressTitle()
    {
        DockPanel title = (DockPanel)CaptionButtons.Parent;
        title.Height = StudioSizes.TitleBar;
        if (AmpleMenu.Header is Image badge) badge.Height = 22;
        TitleBrand.Visibility = Visibility.Collapsed;   // the badge at the left and the title of the window say the name
        title.Children.Remove(ProjectChip);
        DockPanel.SetDock(ProjectChip, System.Windows.Controls.Dock.Right);
        ProjectChip.Margin = new Thickness(10, 0, 10, 0);
        title.Children.Insert(title.Children.IndexOf(CaptionButtons) + 1, ProjectChip);

        searchKeys = new TextBlock { FontSize = 11, Opacity = 0.8, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        DockPanel words = new() { Width = StudioSizes.SearchField - 18, LastChildFill = true };
        BarGlyph glass = new() { Data = StudioIcons.Search, Width = 14, Height = 14, Margin = new Thickness(0, 0, 7, 0) };
        DockPanel.SetDock(glass, System.Windows.Controls.Dock.Left);
        DockPanel.SetDock(searchKeys, System.Windows.Controls.Dock.Right);
        words.Children.Add(glass);
        words.Children.Add(searchKeys);
        words.Children.Add(new TextBlock { Text = "Search blocks and commands", VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        searchField = new Button
        {
            Style = (Style)FindResource("BarButton"),
            Content = words,
            MinHeight = 24,
            Height = 24,
            Margin = new Thickness(12, 0, 0, 0),
            Cursor = System.Windows.Input.Cursors.IBeam,
            ToolTip = "Opens the search: every command and every block of the song",
        };
        searchField.Resources["BarButtonBack"] = StudioMaterials.Solid(Color.FromRgb(0x13, 0x10, 0x16));
        searchField.Resources["BarButtonHover"] = StudioMaterials.Solid(Color.FromRgb(0x1D, 0x1A, 0x21));
        searchField.Resources["BarButtonLine"] = Brushes.Transparent;
        searchField.Resources["BarButtonBorder"] = StudioMaterials.Solid(Color.FromRgb(0x48, 0x43, 0x4F));
        searchField.SetResourceReference(ForegroundProperty, "BarHintText");
        AutomationProperties.SetName(searchField, "Search blocks and commands");
        WindowChrome.SetIsHitTestVisibleInChrome(searchField, true);
        DockPanel.SetDock(searchField, System.Windows.Controls.Dock.Left);
        searchField.Click += (_, _) => ShowCommandPalette();
        title.Children.Insert(title.Children.IndexOf(MainMenu) + 1, searchField);
    }

    private StackPanel FileButtons()
    {
        StackPanel row = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        void Add(string name, string keys, Geometry icon, Action run, double after = 0)
        {
            Button button = new() { Style = (Style)FindResource("BarButton"), Content = new BarGlyph { Data = icon }, Padding = new Thickness(0), MinHeight = 28, Margin = new Thickness(0, 0, after, 0) };
            Flat(button);
            AutomationProperties.SetName(button, name);
            button.ToolTip = name;
            button.ToolTipOpening += (_, _) => button.ToolTip = KeyMap.KeysOf(settings.Shortcuts.Keys, keys) is { Length: > 0 } now ? $"{name} ({now})" : name;
            button.Click += (_, _) => run();
            row.Children.Add(button);
        }

        Add("New song", "new-song", StudioIcons.New, () => NewSongClick(this, new RoutedEventArgs()));
        Add("Open project", "open-project", StudioIcons.Open, () => OpenProjectClick(this, new RoutedEventArgs()));
        Add("Save", "save", StudioIcons.Save, () => System.Windows.Input.ApplicationCommands.Save.Execute(null, this), after: 12);
        Add("Undo", "undo", StudioIcons.Undo, Undo);
        Add("Redo", "redo", StudioIcons.Redo, Redo);
        return row;
    }

    // play, stop, record, pattern or song, the time, the song with its tempo, the volume and its meter: one plate that never folds
    private Border DressPlate()
    {
        StackPanel plate = (StackPanel)((Border)TransportZone.Child).Child;
        TransportZone.Height = StudioSizes.TransportPlate;
        TransportZone.VerticalAlignment = VerticalAlignment.Center;
        TransportZone.CornerRadius = new CornerRadius(6);
        TransportZone.SetResourceReference(Border.BackgroundProperty, "BarWellBack");
        ((Border)TransportZone.Child).BorderThickness = default;
        ((Border)TransportZone.Child).Padding = new Thickness(6, 0, 8, 0);
        foreach (ButtonBase key in new ButtonBase[] { PlayButton, StopButton, RecordButton })
        {
            (key.MinWidth, key.MinHeight, key.Height, key.Padding, key.Margin) = (34, 30, 30, new Thickness(4, 0, 4, 0), new Thickness(0, 0, 5, 0));
            foreach (BarGlyph glyph in ((StackPanel)key.Content).Children.OfType<BarGlyph>()) glyph.Width = glyph.Height = 17;
        }

        PlayButton.Resources["BarButtonOnBack"] = StudioMaterials.Lit(0xA8FFC3, 0x4FD67D, 0x2FAE5C);
        PlayButton.Resources["BarButtonOnBorder"] = StudioMaterials.Edge.Brush;
        PlayIcon.SetBinding(BarGlyph.FillProperty, new Binding(nameof(ToggleButton.IsChecked)) { Source = PlayButton, Converter = OnOff.Play });
        RecordButton.Resources["BarButtonOnBack"] = StudioMaterials.Lit(0xFF9A9F, 0xFF3B45, 0xC51F2A);
        RecordButton.Resources["BarButtonOnBorder"] = StudioMaterials.Edge.Brush;
        RecordButton.Checked += (_, _) => RecordButton.Resources["BarRecLive"] = StudioMaterials.DarkInkBrush;   // the dot on a red key
        RecordButton.Unchecked += (_, _) => RecordButton.Resources.Remove("BarRecLive");
        PatSong.Margin = new Thickness(2, 0, 3, 0);

        BarRow.Children.Remove(Lcd);
        Lcd.Stacked = true;
        Lcd.Margin = new Thickness(3, 0, 5, 0);
        plate.Children.Add(Lcd);

        Tempo.Flat = true;
        songName = SongNameLine();
        songMeter = new TextBlock { FontFamily = new FontFamily("Consolas"), FontSize = 11, Foreground = StudioMaterials.CyanBrush, Opacity = 0.8, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        songDisplay = new Border
        {
            Width = StudioSizes.SongDisplay,
            Height = StudioSizes.Display,
            Padding = new Thickness(8, 0, 6, 0),
            CornerRadius = new CornerRadius(4),
            BorderThickness = new Thickness(1),
            Background = StudioMaterials.DisplayBack,
            BorderBrush = StudioMaterials.Edge.Brush,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Children = { songName, new StackPanel { Orientation = Orientation.Horizontal, Children = { Tempo, songMeter } } },
            },
        };
        plate.Children.Add(songDisplay);

        StackPanel level = (StackPanel)((Border)MasterZone.Child).Child;
        level.Children.Clear();
        KnobControl knob = new()
        {
            Width = StudioSizes.VolumeKnob,
            Height = StudioSizes.VolumeKnob,
            Accent = StudioMaterials.Pink,
            Mark = 1 / ListeningVolume.Most,
            Position = ListenVolume.Value / ListeningVolume.Most,
            ToolTip = VolumeTip(ListenVolume.Value),
            Margin = new Thickness(7, 0, 5, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(knob, "Listening volume");
        knob.Moving += Turn;
        knob.Committed += Turn;
        ListenVolume.ValueChanged += (_, e) =>
        {
            knob.Position = e.NewValue / ListeningVolume.Most;
            knob.ToolTip = VolumeTip(e.NewValue);
        };
        ListenVolume.Visibility = Visibility.Collapsed;   // it holds the value: the knob and MIDI turn it
        (ListenMeter.Width, ListenMeter.Height, ListenMeter.Margin, ListenMeter.VerticalAlignment) = (StudioSizes.VolumeMeter, 12, default, VerticalAlignment.Center);
        plate.Children.Add(knob);
        plate.Children.Add(ListenVolume);
        plate.Children.Add(ListenMeter);
        return TransportZone;

        void Turn(double place) => ListenVolume.Value = place * ListeningVolume.Most;
    }

    private static string VolumeTip(double value) => $"Listening volume {ListeningVolume.Percent(value)}. The song itself is not changed. Double-click: 100 %";

    private Border DressToggles()
    {
        StackPanel keys = (StackPanel)((Border)TogglesZone.Child).Child;
        countInButton = new ToggleButton
        {
            Style = (Style)FindResource("BarIconToggle"),
            ToolTip = "Count-in: clicks before a recording starts",
            Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { new BarGlyph() } },
        };
        AutomationProperties.SetName(countInButton, "Count-in");
        countInButton.Click += (_, _) =>
        {
            ToggleCountIn();
            ShowCountIn();
        };
        ShowCountIn();
        ((Panel)WaveToggle.Parent).Children.Remove(WaveToggle);
        keys.Children.Clear();
        foreach (ToggleButton key in new[] { LoopToggle, MetronomeButton, countInButton })
        {
            StackPanel face = (StackPanel)key.Content;
            foreach (UIElement icon in face.Children) icon.Visibility = Visibility.Collapsed;   // the name says it
            Ellipse lamp = new() { Width = 7, Height = 7, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, Stroke = StudioMaterials.Edge.Brush, StrokeThickness = 1 };
            lamp.SetBinding(Shape.FillProperty, new Binding(nameof(ToggleButton.IsChecked)) { Source = key, Converter = OnOff.Lamp });
            TextBlock word = new() { Text = AutomationProperties.GetName(key), VerticalAlignment = VerticalAlignment.Center };
            face.Children.Insert(0, lamp);
            face.Children.Add(word);
            toggleWords.Add(word);
            (key.MinHeight, key.Height, key.Margin, key.Padding) = (28, 28, new Thickness(0, 0, 3, 0), new Thickness(8, 0, 8, 0));
            key.Resources["BarButtonBack"] = StudioMaterials.QuietKey;
            keys.Children.Add(key);
        }

        // what is set once: small keys with a line in the colour of the theme while they are on
        foreach (ToggleButton key in new[] { LiveToggle, MidiInButton, MonitorButton, WaveToggle })
        {
            (key.MinHeight, key.MinWidth, key.Height, key.Margin, key.Padding) = (28, 26, 28, default, new Thickness(5, 0, 5, 0));
            Flat(key);
            keys.Children.Add(key);
        }

        Plain(TogglesZone);
        return TogglesZone;
    }

    // the count-in can also change in Settings and with a command
    private void ShowCountIn()
    {
        if (countInButton is not null) countInButton.IsChecked = LiveAdapter.HasCountIn;
    }

    private StackPanel PanelButtons()
    {
        StackPanel row = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach ((string panel, string name, Geometry icon) in new[]
                 { ("explorer", "Project", StudioIcons.Project), ("toolbox", "Toolbox", StudioIcons.Toolbox), (MixerId, "Mixer", StudioIcons.Mixer), ("properties", "Properties", StudioIcons.Properties) })
        {
            ToggleButton key = new() { Style = (Style)FindResource("BarIconToggle"), Content = new BarGlyph { Data = icon }, MinHeight = 28, Height = 28, Margin = default, ToolTip = $"Show or close {name}" };
            Flat(key);
            AutomationProperties.SetName(key, name + " panel");
            key.Click += (_, _) =>
            {
                TogglePanel(panel, key.IsChecked == true);
                ShowPanelKeys();
            };
            panelKeys.Add((key, panel));
            row.Children.Add(key);
        }

        return row;
    }

    private void FollowDock()
    {
        Dock.Layout.Updated -= AskPanelKeys;
        Dock.Layout.Updated += AskPanelKeys;
        AskPanelKeys(this, EventArgs.Empty);
    }

    private void AskPanelKeys(object? sender, EventArgs e)
    {
        if (panelKeysAsked) return;
        panelKeysAsked = true;   // one change of the layout raises it many times
        Dispatcher.BeginInvoke(ShowPanelKeys);
    }

    private void ShowPanelKeys()
    {
        panelKeysAsked = false;
        foreach ((ToggleButton key, string id) in panelKeys) key.IsChecked = Panel(id) is { IsVisible: true, IsSelected: true, IsAutoHidden: false };
    }

    // a narrow window keeps the lamps and leaves the words out; the search goes before the menus fold
    private void FitBar()
    {
        if (songDisplay is null || searchField is null) return;
        foreach (TextBlock word in toggleWords) word.Visibility = ActualWidth >= StudioSizes.ToggleWordsFrom ? Visibility.Visible : Visibility.Collapsed;
        songDisplay.Visibility = ActualWidth >= StudioSizes.SongFrom ? Visibility.Visible : Visibility.Collapsed;
        searchField.Visibility = ActualWidth >= StudioSizes.SearchFrom ? Visibility.Visible : Visibility.Collapsed;
        if (lowPane is { } low && Math.Abs(low.DockHeight.Value - lowGiven) < 0.5) GiveLowPane(low);   // a height that nobody chose follows the window
    }

    /// <summary>The name in the display of the song: a long one scrolls. The margin takes back the padding of the line, so the display stays as high as with plain text.</summary>
    internal static InfoMarquee SongNameLine()
    {
        InfoMarquee name = new() { Background = Brushes.Transparent, Margin = new Thickness(0, -1, 0, -2) };
        TextBlock line = name.Line;
        (line.FontFamily, line.FontSize, line.FontWeight, line.Foreground) = (new FontFamily("Consolas"), 12, FontWeights.SemiBold, StudioMaterials.CyanBrush);
        return name;
    }

    // the keys the person has for the search
    private void ShowBarKeys()
    {
        if (searchKeys is not null) searchKeys.Text = KeyMap.KeysOf(settings.Shortcuts.Keys, "command-palette");
        StopButton.ToolTip = "Stop the build and the playback" + KeyMap.Hint("stop");
    }

    private void ShowSongFacts(SongDocument? song)
    {
        if (songName is null || songMeter is null || songDisplay is null) return;
        Ample.Language.ProjectInfo? project = song?.Parsed?.Project;
        string title = song is null ? "No song" : project?.Name is { Length: > 0 } named ? named : System.IO.Path.GetFileNameWithoutExtension(song.Path);
        string meter = project is null ? string.Empty : string.Create(CultureInfo.InvariantCulture, $"{project.MeterNumerator}/{project.MeterDenominator}");   // song-clock-ok: what the composition line says, as text
        songName.Text = title;
        if (songMeter.Text != meter) songMeter.Text = meter;
        songName.ToolTip = title;
        FollowMixer(song);
    }

    // ---- the mixer under the open files ----

    /// <summary>The id of the panel with the mixer.</summary>
    internal const string MixerId = "mixer";

    private LayoutAnchorablePane? lowPane;
    private double lowGiven;

    private MixerPanel MakeMixerPanel()
    {
        mixerPanel = new MixerPanel();
        mixerPanel.Shown += on =>
        {
            SongDocument.Lanes.Set(LanePart.Mixer, on);
            AskPanelKeys(this, EventArgs.Empty);
        };
        FollowMixer(ActiveSong);
        return mixerPanel;
    }

    private void FollowMixer(SongDocument? song)
    {
        if (mixerPanel is null) return;
        if (song is not null) mixerPanel.Hold(song);
        else if (mixerPanel.Song is { } held && !OpenDocuments().Contains(held)) mixerPanel.Hold(null);
    }

    // the keys and commands of the lanes show and close the mixer: its panel follows
    private void FollowMixerPanel()
    {
        if (!StudioMaterials.On || Panel(MixerId) is not { } panel) return;
        if (!SongDocument.Lanes.Mixer)
        {
            if (panel.IsVisible) panel.Hide();
        }
        else if (!panel.IsVisible || (SongDocument.Lanes.Active == LanePart.Mixer && !panel.IsSelected))
        {
            ShowPanel(MixerId);
        }
    }

    // ---- the strum of a guitar beside the mixer ----

    /// <summary>The id of the panel with the strum of the chosen guitar.</summary>
    internal const string PatternsId = "patterns";

    private StrumPanel? strumPanel;

    private StrumPanel MakeStrumPanel()
    {
        strumPanel = new StrumPanel();
        FollowStrum(ActiveSong);
        return strumPanel;
    }

    private void ShowStrum(SongDocument song, string block)
    {
        ShowPanel(PatternsId);
        strumPanel?.Hold(song, block);
    }

    // the panel shows the guitar that is chosen in the song in front, and keeps it while another block is chosen
    private void FollowStrum(SongDocument? song)
    {
        if (strumPanel is null) return;
        if (song is not null) strumPanel.Hold(song, song.SelectedNode?.Name);
        else if (strumPanel.Song is { } held && !OpenDocuments().Contains(held)) strumPanel.Hold(null, null);
    }

    // the default panels: the files at the left, the mixer with the lists, the logs and the Assistant under the song, Properties at the right, each with its tabs at the bottom
    private void StudioPanels()
    {
        if (Panel("explorer") is { Parent: LayoutAnchorablePane left } files)
        {
            left.DockWidth = new GridLength(StudioSizes.LeftPanels);
            if (Panel("toolbox") is { } tools && left.Children.IndexOf(tools) is > 1 and var at) left.MoveChild(at, 1);
            foreach (string id in new[] { "templates", "outline" }) Panel(id)?.Hide();   // the menu View opens them
            files.IsSelected = true;
        }

        if (Panel("properties") is { Parent: LayoutAnchorablePane right } values)
        {
            right.DockWidth = new GridLength(StudioSizes.RightPanels);
            values.IsSelected = true;
        }

        if (Panel("errors") is not { Parent: LayoutAnchorablePane low } || PanelView(MixerId) is not { } view) return;
        if (Panel(MixerId) is not { } mixer)
        {
            mixer = new LayoutAnchorable { ContentId = MixerId, Title = "Mixer", CanClose = true };
            HoldPanel(mixer);
            mixer.Content = view;
            low.Children.Insert(0, mixer);
        }

        lowPane = low;
        GiveLowPane(low);
        mixer.IsSelected = true;
        Dispatcher.BeginInvoke(SyncPanels);
    }

    // the Assistant stood beside Properties by default: a kept layout that still has it there gets it under the song, once
    private void AssistantUnderTheSong(PanelLayout layout)
    {
        if (layout.AssistantBelow) return;
        layout.AssistantBelow = true;
        if (Panel("assistant") is not { Parent: LayoutAnchorablePane right } assistant || Panel("errors") is not { Parent: LayoutAnchorablePane low } || ReferenceEquals(right, low)) return;
        if (!right.Children.Any(c => c.ContentId == "properties")) return;   // the person gave it a place of its own
        right.Children.Remove(assistant);
        low.Children.Add(assistant);
    }

    private void GiveLowPane(LayoutAnchorablePane low)
    {
        lowGiven = StudioSizes.LowPanels(Dock.ActualHeight > 1 ? Dock.ActualHeight : Height - StudioSizes.ToolBar - 70);
        low.DockHeight = new GridLength(lowGiven);
    }

    // ---- parts ----

    private Border Zone(UIElement content, int order)
    {
        Border zone = new() { Child = content, VerticalAlignment = VerticalAlignment.Center };
        BarFold.SetFoldOrder(zone, order);
        return zone;
    }

    // the title of a panel stands out from its tab, which has the same name
    private static DataTemplate PanelTitle()
    {
        FrameworkElementFactory name = new(typeof(TextBlock));
        name.SetBinding(TextBlock.TextProperty, new Binding("Title"));
        name.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        name.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        return new DataTemplate { VisualTree = name };
    }

    // a zone of the other themes without its plate
    private static void Plain(Border zone)
    {
        (zone.Background, zone.BorderThickness) = (null, default);
        if (zone.Child is Border inner) (inner.BorderThickness, inner.Padding) = (default, default);
    }

    // a key without metal: the icon alone, a plate under the pointer, and a line under it while it is on
    private static void Flat(FrameworkElement key)
    {
        foreach (string part in new[] { "BarButtonBack", "BarButtonBorder", "BarButtonLine", "BarButtonOnBorder" }) key.Resources[part] = Brushes.Transparent;
        key.Resources["BarButtonOnBack"] = StudioMaterials.UnderlinedKey;
    }

    private sealed class OnOff(Brush on, Brush off) : IValueConverter
    {
        public static readonly OnOff Lamp = new(StudioMaterials.PinkBrush, StudioMaterials.RowBack), Play = new(StudioMaterials.DarkInkBrush, StudioMaterials.Solid(Color.FromRgb(0x7C, 0xF0, 0xA0)));

        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is true ? on : off;

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
    }
}
