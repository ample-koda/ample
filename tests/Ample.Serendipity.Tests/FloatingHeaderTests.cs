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
}
