using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Ample.Language;
using AvalonDock;
using AvalonDock.Controls;
using AvalonDock.Layout;
using static Ample.Serendipity.Tests.MainWindowRig;

namespace Ample.Serendipity.Tests;

/// <summary>The header of a song in a window of its own: it shows and does what the bar of the main window shows and does, and the song goes back without it.</summary>
[Collection("Studio settings (process-wide AMPLE_STUDIO_SETTINGS)")]
public sealed class FloatingHeaderTests
{
    private static DockingManager DockOf(MainWindowRig rig) => (DockingManager)rig.Window.FindName("Dock");

    private static LayoutDocument TabOf(MainWindowRig rig) =>
        DockOf(rig).Layout.Descendents().OfType<LayoutDocument>().First(d => ReferenceEquals(d.Content, rig.Song));

    private static (LayoutFloatingWindowControl Window, FloatingHeader Header) Float(MainWindowRig rig, double width = 1000)
    {
        LayoutDocument tab = TabOf(rig);
        (tab.FloatingLeft, tab.FloatingTop, tab.FloatingWidth, tab.FloatingHeight) = (200, 150, width, 600);
        tab.Float();
        WpfThread.PumpUntil(() => DockOf(rig).FloatingWindows.FirstOrDefault() is { } made && rig.Window.HeaderOf(made) is not null, 0);
        LayoutFloatingWindowControl window = DockOf(rig).FloatingWindows.First();
        FloatingHeader header = rig.Window.HeaderOf(window)!;
        Assert.NotNull(header);
        window.UpdateLayout();
        return (window, header);
    }

    private static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) yield return found;
            foreach (T inner in All<T>(child)) yield return inner;
        }
    }

    private static T Named<T>(DependencyObject root, string name) where T : FrameworkElement => All<T>(root).Single(e => AutomationProperties.GetName(e) == name);

    private static void Choose(MainWindowRig rig, string kind)
    {
        ContextMenu menu = DockOf(rig).DocumentContextMenu;
        menu.Items.OfType<MenuItem>().Single(i => (i.Tag as string) == kind).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    }

    [Fact]
    public void A_click_in_the_header_is_a_click_in_the_main_window_and_both_show_it() => Check(rig =>
    {
        (_, FloatingHeader header) = Float(rig);
        Assert.Equal(FloatingHeaders.Compact, header.Kind);
        BarOverflow.Press(Named<ToggleButton>(header, "Pulse"));
        Assert.True(rig.Window.PulseModeButton.IsChecked);
        Assert.False(rig.Window.BuildModeButton.IsChecked);
        Assert.True(Named<ToggleButton>(header, "Pulse").IsChecked);
        Assert.False(Named<ToggleButton>(header, "Build mode").IsChecked);

        bool loop = rig.Window.LoopToggle.IsChecked == true;
        BarOverflow.Press(Named<ToggleButton>(header, "Loop"));
        Assert.Equal(!loop, rig.Window.LoopToggle.IsChecked);
        BarOverflow.Press(rig.Window.LoopToggle);
        Assert.Equal(loop, Named<ToggleButton>(header, "Loop").IsChecked);

        BarOverflow.Press(rig.Window.BuildModeButton);   // and the other way round
        Assert.True(Named<ToggleButton>(header, "Build mode").IsChecked);
        Assert.False(Named<ToggleButton>(header, "Pulse").IsChecked);
    });

    [Fact]
    public void The_position_and_the_volume_follow_and_a_format_chosen_on_one_is_chosen_on_both() => Check(rig =>
    {
        (_, FloatingHeader header) = Float(rig);
        rig.Window.Lcd.ShowPosition(12.345);
        Assert.Equal("0:12.345", header.Display.PositionText);
        header.Display.Choose(PositionFormats.Bars);
        Assert.Equal(PositionFormats.Bars, rig.Window.Lcd.Format);
        rig.Window.Lcd.Choose(PositionFormats.Time);
        Assert.Equal(PositionFormats.Time, header.Display.Format);
        double volume = rig.Window.ListenVolume.Value;
        try
        {
            Named<Slider>(header, "Listening volume").Value = 0.25;
            Assert.Equal(0.25, rig.Window.ListenVolume.Value);
            rig.Window.ListenVolume.Value = 0.5;
            Assert.Equal(0.5, Named<Slider>(header, "Listening volume").Value);
        }
        finally
        {
            rig.Window.ListenVolume.Value = volume;   // the volume is of the whole process: the tests that measure the output hear it
        }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_display_goes_along_with_later_tempos_and_meters(bool before) => Check(rig =>
    {
        ProjectInfo later = rig.Session.Parse("composition \"t\" { ample 4  tempo 120  tempo 90 at 2  meter 7/8 at 3  master-seed 1 }\n").Project!;
        if (before) rig.Window.Lcd.SetSong(later);   // the song was open before the window; else it comes after
        (_, FloatingHeader header) = Float(rig);
        if (!before) rig.Window.Lcd.SetSong(later);
        header.Display.Choose(PositionFormats.Bars);
        for (double at = 0.5; at < 7; at += 2.5)
        {
            rig.Window.Lcd.ShowPosition(at);
            Assert.Equal(rig.Window.Lcd.PositionText, header.Display.PositionText);
            // the window of a song has no box for the tempo, so its display says it
            Assert.Equal(rig.Window.Lcd.SubText, System.Text.RegularExpressions.Regex.Replace(header.Display.SubText, @" · [\d.]+ BPM", string.Empty));
        }

        Assert.Contains("90 BPM", header.Display.SubText, StringComparison.Ordinal);
        Assert.Contains("7/8", header.Display.SubText, StringComparison.Ordinal);
        header.Display.Choose(PositionFormats.Time);
    });

    [Theory]
    [InlineData(FloatingHeaders.Compact)]
    [InlineData(FloatingHeaders.Menus)]
    [InlineData(FloatingHeaders.Full)]
    public void Every_header_is_drawn_and_one_choice_changes_the_open_window(string kind) => Check(rig =>
    {
        (LayoutFloatingWindowControl window, _) = Float(rig, 1280);
        Choose(rig, kind);
        window.UpdateLayout();
        FloatingHeader header = rig.Window.HeaderOf(window)!;
        Assert.Equal(kind, header.Kind);
        Assert.Single(All<FloatingHeader>(window));
        Assert.Equal(kind == FloatingHeaders.Compact ? 0 : 1, All<Menu>(window).Count());
        Assert.Single(All<Button>(window), b => AutomationProperties.GetName(b) == "Dock as document");
        Assert.Equal(kind == FloatingHeaders.Full, All<ToggleButton>(header).Any(b => AutomationProperties.GetName(b) == "Mixer"));
        Assert.InRange(header.ActualHeight, 30, 120);
        foreach (TextBlock text in All<TextBlock>(header).Where(t => t.IsVisible && t.Text.Length > 0))
        {
            Assert.True(text.ActualHeight >= text.FontSize * 1.2, $"'{text.Text}' has {text.ActualHeight} for a size of {text.FontSize}");
        }
    });

    [Fact]
    public void A_view_button_of_the_full_header_changes_the_song_of_its_window() => Check(rig =>
    {
        (LayoutFloatingWindowControl window, _) = Float(rig, 1280);
        Choose(rig, FloatingHeaders.Full);
        window.UpdateLayout();
        FloatingHeader header = rig.Window.HeaderOf(window)!;
        BarOverflow.Press(Named<ToggleButton>(header, "Source"));
        WpfThread.PumpUntil(() => rig.Song.ViewIndex == 1, 0);
        Assert.Equal(1, rig.Song.ViewIndex);
        Assert.True(Named<ToggleButton>(header, "Source").IsChecked);
        Assert.False(Named<ToggleButton>(header, "Blocks").IsChecked);
    });

    [Fact]
    public void What_does_not_fit_goes_into_the_more_button_and_play_stays() => Check(rig =>
    {
        (_, FloatingHeader header) = Float(rig, 420);
        BarFold row = All<BarFold>(header).Single();
        Assert.NotEmpty(row.Folded);
        Assert.DoesNotContain(row.Folded, zone => All<Button>(zone).Any(b => AutomationProperties.GetName(b) == "Stop"));
    });

    [Fact]
    public void The_dock_button_puts_the_song_back_and_nothing_follows_any_more() => Check(rig =>
    {
        (LayoutFloatingWindowControl window, FloatingHeader header) = Float(rig);
        Named<Button>(window, "Dock as document").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        WpfThread.PumpUntil(() => !DockOf(rig).FloatingWindows.Any() && rig.Window.HeaderOf(window) is null, 0);
        Assert.Null(rig.Window.HeaderOf(window));
        string before = header.Display.PositionText;
        rig.Window.Lcd.ShowPosition(77);
        Assert.Equal(before, header.Display.PositionText);
        Assert.Same(rig.Window, Window.GetWindow(rig.Song));
    });

    private static LayoutDocument TabOf(MainWindowRig rig, object content) =>
        DockOf(rig).Layout.Descendents().OfType<LayoutDocument>().First(d => ReferenceEquals(d.Content, content));

    private static bool Floats(LayoutDocument tab) => tab.FindParent<LayoutDocumentFloatingWindow>() is not null;

    // a second file of the project, open as a tab of the main window
    private static LayoutDocument Opened(MainWindowRig rig, string name, string? text = null)
    {
        if (text is not null) System.IO.File.WriteAllText(rig.File(name), text);
        IStudioDocument made = Do(rig.Window.OpenFileAsync(rig.File(name)))!;
        Assert.NotNull(made);
        return TabOf(rig, made);
    }

    // puts a tab into the floating window: next to the tabs of its first pane, or in a pane of its own beside it
    private static void Into(LayoutFloatingWindowControl window, LayoutDocument tab, bool ownPane = false)
    {
        LayoutDocumentFloatingWindow model = (LayoutDocumentFloatingWindow)window.Model;
        LayoutDocumentPane first = model.Descendents().OfType<LayoutDocumentPane>().First();
        tab.Parent.RemoveChild(tab);
        if (ownPane) ((ILayoutGroup)first.Parent).InsertChildAt(1, new LayoutDocumentPane(tab));
        else first.Children.Add(tab);
        WpfThread.PumpUntil(() => Floats(tab), 0, 10_000, "the tab in the floating window");
        window.UpdateLayout();
    }

    private static void Show(LayoutFloatingWindowControl window, LayoutDocument tab)
    {
        tab.IsSelected = true;
        tab.IsActive = true;
        WpfThread.PumpUntil(() => tab.IsSelected, 0, 10_000, "the tab selected");
        window.UpdateLayout();
    }

    [Theory]
    [InlineData(FloatingHeaders.Compact)]
    [InlineData(FloatingHeaders.Full)]
    public void With_a_text_file_showing_the_header_and_the_dock_button_work_on_it_not_on_the_song_behind_it(string kind) => Check(rig =>
    {
        SongDocument song = rig.Song;
        LayoutDocument songTab = TabOf(rig, song);
        (LayoutFloatingWindowControl window, _) = Float(rig, 1280);
        Choose(rig, kind);
        LayoutDocument notes = Opened(rig, "notes.txt");
        Into(window, notes);
        Show(window, notes);
        FloatingHeader header = rig.Window.HeaderOf(window)!;
        Assert.NotNull(header);   // the song is still in the window: its header stays

        BarOverflow.Press(Named<ToggleButton>(header, "Loop"));
        Assert.True(notes.IsSelected, "a click in the header showed the song tab");
        Assert.Same(notes.Content, DockOf(rig).ActiveContent);

        Named<Button>(window, "Dock as document").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        WpfThread.PumpUntil(() => !Floats(notes) || !Floats(songTab), 0, 10_000, "a tab docked");
        Assert.False(Floats(notes), "the text file that showed is still in the floating window");
        Assert.True(Floats(songTab), "the song behind it was docked");
    });

    [Fact]
    public void With_two_songs_side_by_side_the_header_works_on_the_one_last_worked_in() => Check(rig =>
    {
        SongDocument one = rig.Song;
        LayoutDocument first = TabOf(rig, one);
        (LayoutFloatingWindowControl window, _) = Float(rig, 1280);
        LayoutDocument second = Opened(rig, "other.amplet", Edited);
        Into(window, second, ownPane: true);
        Assert.True(first.IsSelected && second.IsSelected, "each pane shows its own song");
        FloatingHeader header = rig.Window.HeaderOf(window)!;

        Show(window, second);
        BarOverflow.Press(Named<ToggleButton>(header, "Loop"));
        Assert.Same(second.Content, DockOf(rig).ActiveContent);

        Show(window, first);
        BarOverflow.Press(Named<ToggleButton>(header, "Loop"));
        Assert.Same(one, DockOf(rig).ActiveContent);

        Show(window, second);
        Named<Button>(window, "Dock as document").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        WpfThread.PumpUntil(() => !Floats(first) || !Floats(second), 0, 10_000, "a tab docked");
        Assert.False(Floats(second), "the song last worked in is still in the floating window");
        Assert.True(Floats(first), "the other song was docked");
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_seek_by_key_or_by_ui_automation_in_the_header_is_for_the_song_of_its_window(bool key) => Check(rig =>
    {
        SongDocument floating = rig.Song;
        (LayoutFloatingWindowControl window, FloatingHeader header) = Float(rig);
        LayoutDocument other = Opened(rig, "other.amplet", Edited);   // a second song, in the main window
        other.IsActive = true;
        WpfThread.PumpUntil(() => ReferenceEquals(DockOf(rig).ActiveContent, other.Content), 0, 10_000, "the song of the main window active");

        PositionSlider line = All<PositionSlider>(header).Single();
        if (key)
        {
            System.Windows.Input.KeyboardDevice keys = System.Windows.Input.Keyboard.PrimaryDevice;
            line.RaiseEvent(new System.Windows.Input.KeyEventArgs(keys, PresentationSource.FromVisual(line)!, 0, System.Windows.Input.Key.Home)
            {
                RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent,
            });
        }
        else line.RaiseUiaSeek(0);

        Assert.Same(floating, DockOf(rig).ActiveContent);
    });

    [Fact]
    public void A_menu_of_the_full_header_is_for_the_song_of_its_window() => Check(rig =>
    {
        SongDocument floating = rig.Song;
        (LayoutFloatingWindowControl window, _) = Float(rig, 1280);
        Choose(rig, FloatingHeaders.Full);
        window.UpdateLayout();
        LayoutDocument other = Opened(rig, "other.amplet", Edited);
        other.IsActive = true;
        WpfThread.PumpUntil(() => ReferenceEquals(DockOf(rig).ActiveContent, other.Content), 0, 10_000, "the song of the main window active");

        Menu menus = Named<Menu>(window, "Song window menus");
        MenuItem menu = menus.Items.OfType<MenuItem>().First(i => !BarFold.GetIsOverflow(i));
        menu.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, menu));   // what opens a menu by mouse, by its access key and by UI automation alike

        Assert.Same(floating, DockOf(rig).ActiveContent);
    });

    [Fact]
    public void A_header_that_goes_during_a_drag_on_its_position_line_leaves_no_seek_going() => Check(rig =>
    {
        (LayoutFloatingWindowControl window, FloatingHeader header) = Float(rig);
        PositionSlider line = All<PositionSlider>(header).Single();
        line.Press(0);
        Assert.True(rig.Window.SeekGoing);
        Choose(rig, FloatingHeaders.Full);   // another header: this one is let go of
        window.UpdateLayout();
        Assert.NotSame(header, rig.Window.HeaderOf(window));
        Assert.False(line.Dragging, "the line of the header that is gone still drags");
        Assert.False(rig.Window.SeekGoing, "the main window still waits for the release of a line that is gone");
    });
}
