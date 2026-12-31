using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity;

/// <summary>The headers a floating song window can have (one choice for all of them, <see cref="AppearanceSettings.FloatingHeader"/>).</summary>
public static class FloatingHeaders
{
    /// <summary>One low row: play, stop, the play mode, the position, Loop, Live, the meter and the volume.</summary>
    public const string Compact = "compact";

    /// <summary>The compact row with the menus of the main window above it.</summary>
    public const string Menus = "menus";

    /// <summary>The menus and the whole transport bar of the main window.</summary>
    public const string Full = "full";

    /// <summary>Gets the choices, with their names.</summary>
    public static IReadOnlyList<(string Value, string Label)> Choices { get; } =
        [(Compact, "Compact header"), (Menus, "Compact header with menus"), (Full, "Full header")];

    /// <summary>A known value: the compact one for anything else.</summary>
    /// <param name="value">What the settings say.</param>
    /// <returns>The value.</returns>
    public static string Known(string? value) => value is Menus or Full ? value : Compact;
}

/// <summary>
/// The header of a floating song window. It has no state and no rules of its own: every button is tied to the button of the main window (its check, its state,
/// its tip) and a click on it is a click on that one, so the two never disagree. The position, the meter and the hints follow the ones of the main window.
/// </summary>
public sealed class FloatingHeader : UserControl
{
    private readonly MainWindow main;
    private readonly Action activate;
    private readonly List<ToggleButton> views = [];
    private readonly List<Action> release = [];
    private readonly BarFold row = new() { Gap = 8 };
    private readonly TransportLcd lcd = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly HintPanel? hints;

    /// <summary>Initializes a new instance of the <see cref="FloatingHeader"/> class.</summary>
    /// <param name="main">The main window: its bar is followed.</param>
    /// <param name="kind">The header (<see cref="FloatingHeaders"/>).</param>
    /// <param name="activate">Makes the song of this window the active one: the commands work on the active song.</param>
    public FloatingHeader(MainWindow main, string kind, Action activate)
    {
        this.main = main ?? throw new ArgumentNullException(nameof(main));
        this.activate = activate ?? throw new ArgumentNullException(nameof(activate));
        Kind = FloatingHeaders.Known(kind);
        bool full = Kind == FloatingHeaders.Full;
        Focusable = false;
        AutomationProperties.SetName(this, "Song header");
        PreviewMouseDown += (_, _) => activate();
        DockPanel all = new();
        Border neon = new() { Height = StudioTheme.TitleLineHeight, IsHitTestVisible = false };
        neon.SetResourceReference(Border.BackgroundProperty, "TitleLine");
        DockPanel.SetDock(neon, Dock.Top);
        all.Children.Add(neon);
        if (Kind == FloatingHeaders.Menus)
        {
            Border bar = new() { Child = Menus(), Padding = new Thickness(4, 1, 4, 1) };
            bar.SetResourceReference(Border.BackgroundProperty, "MenuBarBack");
            DockPanel.SetDock(bar, Dock.Top);
            all.Children.Add(bar);
        }

        if (full)
        {
            hints = new HintPanel { Width = 160 };
            hints.Watch(this);
            release.Add(() => hints.Watch(null));
            lcd.HintElsewhere = () => !row.Folded.Contains(hints);
            FillFull();
        }
        else FillCompact();
        AddOverflow();

        DockPanel inside = new();
        PositionSlider position = PositionLine();
        release.Add(position.Cancel);   // a header that goes while its line is held ends the drag: the main window would wait for a release that never comes
        position.Margin = new Thickness(-10, full ? 2 : 0, -10, 0);
        DockPanel.SetDock(position, Dock.Bottom);
        inside.Children.Add(position);
        inside.Children.Add(row);
        Border edge = new() { BorderThickness = new Thickness(0, 1, 0, 0), Padding = full ? new Thickness(10, 6, 10, 0) : new Thickness(10, 4, 10, 0), Child = inside };
        edge.SetResourceReference(Border.BorderBrushProperty, "BarTopEdge");
        Border back = new() { BorderThickness = new Thickness(0, 0, 0, 1), Child = edge };
        back.SetResourceReference(Border.BackgroundProperty, "BarBack");
        back.SetResourceReference(Border.BorderBrushProperty, "BarBottomEdge");
        all.Children.Add(back);
        Content = all;

        main.Lcd.Follow(lcd);
        release.Add(() => main.Lcd.Unfollow(lcd));
        main.ConnectSeek(lcd);
    }

    /// <summary>Gets which header this is.</summary>
    public string Kind { get; }

    /// <summary>Gets the position display.</summary>
    internal TransportLcd Display => lcd;

    /// <summary>Lights the view of the song of this window, and shows its name and the state of the transport.</summary>
    /// <param name="song">The song that shows in this window.</param>
    /// <param name="name">Its name.</param>
    internal void Sync(SongDocument? song, string name)
    {
        if (views.Count > 0)
        {
            MainWindow.LightView(views, song?.ViewIndex ?? -1);
            views[^1].Visibility = main.ViewPlaylistButton.Visibility;
        }

        if (hints is null) return;
        hints.SongName = name;
        hints.Mode = main.Hints.Mode;
        if (hints.RestText != main.Hints.RestText) hints.RestText = main.Hints.RestText;
    }

    /// <summary>The menus of the main window for this window. A menu that opens makes the document of this window the active one first, however it was opened
    /// (the mouse, its access key, UI automation): the full header has them in the title row, outside this control.</summary>
    /// <returns>The menu bar.</returns>
    internal Menu Menus()
    {
        Menu menus = MenuMirror.Bar(main.MainMenu);
        menus.AddHandler(MenuItem.SubmenuOpenedEvent, new RoutedEventHandler((_, _) => activate()));
        return menus;
    }

    /// <summary>Lets go of the main window (the window closes, or gets another header).</summary>
    internal void Release()
    {
        foreach (Action each in release) each();
        release.Clear();
    }

    private void FillCompact()
    {
        lcd.OneLine = true;
        TextBlock tempo = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, LineHeight = 18 };
        tempo.SetResourceReference(TextBlock.ForegroundProperty, "BarMuted");
        tempo.SetBinding(TextBlock.TextProperty, new Binding(nameof(TextBlock.Text)) { Source = lcd.SubBox, Mode = BindingMode.OneWay });
        row.Children.Add(Row(PlayButton(30, 16), StopButton(30, 16), Modes()));
        row.Children.Add(lcd);
        row.Children.Add(Folds(tempo, 1));
        row.Children.Add(Right(Folds(Row(Meter(56), Volume(80)), 2)));
        row.Children.Add(Right(Folds(Row(Toggle(main.LoopToggle, "IconLoop"), Toggle(main.LiveToggle, "IconLive")), 3)));
    }

    private void FillFull()
    {
        row.Children.Add(Folds(hints!, 1));
        StackPanel master = new() { Width = 66, VerticalAlignment = VerticalAlignment.Center };
        StereoMeter meter = Meter(66);
        meter.Margin = new Thickness(0, 0, 0, 3);
        master.Children.Add(meter);
        master.Children.Add(Volume(66));
        row.Children.Add(Folds(Zone(master, new Thickness(6, 4, 6, 4)), 5));
        BarGlyph dot = Glyph("IconRec", 18);
        dot.SetBinding(BarGlyph.FillProperty, new Binding(nameof(BarGlyph.Fill)) { Source = main.RecIcon, Mode = BindingMode.OneWay });
        row.Children.Add(Zone(Row(PlayButton(36, 18), StopButton(36, 18), Mirror(main.RecordButton, "BarTransportToggle", dot), Modes())));
        row.Children.Add(lcd);
        row.Children.Add(Folds(
            Zone(Row(Toggle(main.LoopToggle, "IconLoop"), Toggle(main.LiveToggle, "IconLive"), Toggle(main.MidiInButton, "IconMidiIn"), Toggle(main.MonitorButton, "IconMonitor"))), 2));
        AudioLoadMeter load = new() { Width = 58, VerticalAlignment = VerticalAlignment.Center };
        load.Attach(StudioAudioOutput.Shared.Load);
        release.Add(() => load.Attach(null));
        row.Children.Add(Folds(Zone(load), 4));
        (ToggleButton Button, string Icon)[] shown =
        [
            (main.ViewBlocksButton, "IconBlocks"), (main.ViewSourceButton, "IconSource"), (main.ViewArrangementButton, "IconArrangement"),
            (main.ViewRollButton, "IconPianoRoll"), (main.ViewMixerButton, "IconMixer"), (main.ViewPlaylistButton, "IconPlaylist"),
        ];
        StackPanel panel = Row();
        foreach ((ToggleButton button, string icon) in shown)
        {
            // the light is the view of the song in this window (Sync), not of the active song: only the click is the main window's
            ToggleButton view = Look(button, "BarIconToggle", Glyph(icon, 16));
            view.Click += (_, _) => { activate(); BarOverflow.Press(button); };
            views.Add(view);
            panel.Children.Add(view);
        }

        panel.Children.Add(Mirror(main.WaveToggle, "BarIconToggle", Glyph("IconWave", 16)));   // the strip itself is in the main window
        row.Children.Add(Right(Folds(Zone(panel), 2)));
    }

    private void AddOverflow()
    {
        Button more = new() { Width = 30, Height = 30, Margin = default, Padding = default, Content = new TextBlock { Text = "»", FontSize = 15, Margin = new Thickness(2, 0, 2, 0) } };
        more.SetResourceReference(StyleProperty, "BarButton");
        more.ToolTip = "The parts of the bar that do not fit";
        AutomationProperties.SetName(more, "More");
        BarFold.SetIsOverflow(more, true);
        more.Click += (_, _) => MainWindow.OverflowMenu(row, more).IsOpen = true;
        row.Children.Add(more);
    }

    private ToggleButton PlayButton(double size, double glyph)
    {
        BarGlyph icon = Glyph(null, glyph);
        icon.SetResourceReference(BarGlyph.FillProperty, "BarTransportGlyph");
        icon.SetBinding(BarGlyph.DataProperty, new Binding(nameof(BarGlyph.Data)) { Source = main.PlayIcon, Mode = BindingMode.OneWay });
        ToggleButton play = Mirror(main.PlayButton, "BarTransportToggle", icon);
        play.MinWidth = play.MinHeight = size;
        return play;
    }

    private Button StopButton(double size, double glyph)
    {
        BarGlyph icon = Glyph("IconStop", glyph);
        icon.SetResourceReference(BarGlyph.FillProperty, "BarTransportGlyph");
        Button stop = new() { MinWidth = size, MinHeight = size, Content = icon, ToolTip = main.StopButton.ToolTip };
        stop.SetResourceReference(StyleProperty, "BarButton");
        AutomationProperties.SetName(stop, "Stop");
        stop.Click += (_, _) => { activate(); BarOverflow.Press(main.StopButton); };
        return stop;
    }

    private Border Modes()
    {
        StackPanel segments = Row();
        RoundClip.SetRadius(segments, 3);
        foreach ((ToggleButton button, string name) in new[] { (main.BuildModeButton, "Build"), (main.FuseModeButton, "Fuse"), (main.PulseModeButton, "Pulse") })
        {
            segments.Children.Add(Mirror(button, "BarSegment", new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center }));
        }

        Border well = new() { Child = segments, Margin = new Thickness(2, 0, 0, 0) };
        well.SetResourceReference(StyleProperty, "BarSwitch");
        AutomationProperties.SetName(well, "Play mode");
        return well;
    }

    private ToggleButton Toggle(ToggleButton source, string icon)
    {
        ToggleButton toggle = Mirror(source, "BarIconToggle", Glyph(icon, 16));
        toggle.Margin = new Thickness(0, 0, 3, 0);
        return toggle;
    }

    // the check goes both ways, so a click here flips the button of the main window, and then runs its Click as a click there does
    private ToggleButton Mirror(ToggleButton source, string style, object content)
    {
        ToggleButton button = Look(source, style, content);
        button.SetBinding(ToggleButton.IsCheckedProperty, new Binding(nameof(ToggleButton.IsChecked)) { Source = source, Mode = BindingMode.TwoWay });
        button.Click += (_, _) =>
        {
            activate();
            source.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, source));
        };
        return button;
    }

    private static ToggleButton Look(ToggleButton source, string style, object content)
    {
        ToggleButton button = new() { Content = content };
        button.SetResourceReference(StyleProperty, style);
        button.SetBinding(IsEnabledProperty, new Binding(nameof(IsEnabled)) { Source = source, Mode = BindingMode.OneWay });
        button.SetBinding(ToolTipProperty, new Binding(nameof(ToolTip)) { Source = source, Mode = BindingMode.OneWay });
        button.SetBinding(AutomationProperties.NameProperty, new Binding { Path = new PropertyPath(AutomationProperties.NameProperty), Source = source, Mode = BindingMode.OneWay });
        ToolTipService.SetShowOnDisabled(button, true);
        return button;
    }

    private StereoMeter Meter(double width)
    {
        StereoMeter meter = new() { Width = width, Height = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), ToolTip = main.ListenMeter.ToolTip };
        main.ListenMeter.Follow(meter);
        release.Add(() => main.ListenMeter.Unfollow(meter));
        return meter;
    }

    private Slider Volume(double width)
    {
        Slider source = main.ListenVolume;
        Slider volume = new()
        {
            Width = width,
            Minimum = source.Minimum,
            Maximum = source.Maximum,
            SmallChange = source.SmallChange,
            LargeChange = source.LargeChange,
            TickFrequency = source.TickFrequency,
            IsSnapToTickEnabled = source.IsSnapToTickEnabled,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = source.ToolTip,
        };
        AutomationProperties.SetName(volume, AutomationProperties.GetName(source));
        volume.SetBinding(RangeBase.ValueProperty, new Binding(nameof(Slider.Value)) { Source = source, Mode = BindingMode.TwoWay });
        return volume;
    }

    // the length first: the value is held within it
    private PositionSlider PositionLine()
    {
        PositionSlider position = new() { Minimum = 0 };
        position.SetResourceReference(StyleProperty, "BarPositionSlider");
        AutomationProperties.SetName(position, "Play position");
        position.SetBinding(RangeBase.MaximumProperty, new Binding(nameof(Slider.Maximum)) { Source = main.Position, Mode = BindingMode.OneWay });
        position.SetBinding(IsEnabledProperty, new Binding(nameof(IsEnabled)) { Source = main.Position, Mode = BindingMode.OneWay });
        position.SetBinding(RangeBase.ValueProperty, new Binding(nameof(Slider.Value)) { Source = main.Position, Mode = BindingMode.TwoWay });
        // the keys and UI automation seek without a press of the mouse: the document of this window is the active one before the main window seeks
        position.PreviewKeyDown += (_, _) => activate();
        position.UiaSeek += _ => activate();
        main.ConnectSeek(position);
        return position;
    }

    private static BarGlyph Glyph(string? key, double size)
    {
        BarGlyph glyph = new() { Width = size, Height = size };
        if (key is not null) glyph.SetResourceReference(BarGlyph.DataProperty, key);
        return glyph;
    }

    private static StackPanel Row(params UIElement[] parts)
    {
        StackPanel panel = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (UIElement part in parts) panel.Children.Add(part);
        return panel;
    }

    private static Border Zone(UIElement child, Thickness? padding = null)
    {
        Border inner = new() { Child = child };
        inner.SetResourceReference(StyleProperty, "BarZoneInner");
        if (padding is { } room) inner.Padding = room;
        Border zone = new() { Child = inner };
        zone.SetResourceReference(StyleProperty, "BarZone");
        return zone;
    }

    private static T Folds<T>(T part, int order) where T : UIElement
    {
        BarFold.SetFoldOrder(part, order);
        return part;
    }

    private static T Right<T>(T part) where T : UIElement
    {
        BarFold.SetDockRight(part, true);
        return part;
    }
}
