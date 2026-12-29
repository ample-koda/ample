using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Ample.Serendipity.Tests;

/// <summary>What a change in the settings window does to the main window.</summary>
[Collection("Studio settings (process-wide AMPLE_STUDIO_SETTINGS)")]
public sealed class SettingsChangedTests
{
    [Fact]
    public void Another_setting_leaves_a_loop_that_plays_on_and_the_Loop_setting_moves_the_button() => MainWindowRig.Check(
        rig =>
        {
            ToggleButton loop = (ToggleButton)rig.Window.FindName("LoopToggle");
            StudioSettings settings = rig.Window.SettingsNow;
            Assert.False(settings.Playback.LoopSong);
            loop.IsChecked = true;   // as a loop region does: it is on, and the setting is not
            settings.Editor.WordWrap = !settings.Editor.WordWrap;
            rig.Window.SettingsChanged();
            Assert.True(loop.IsChecked);
            settings.Playback.LoopSong = true;
            rig.Window.SettingsChanged();
            Assert.True(loop.IsChecked);
            settings.Playback.LoopSong = false;
            rig.Window.SettingsChanged();
            Assert.False(loop.IsChecked);
        },
        sourceControl: false,
        history: false);

    [Fact]
    public void The_snap_of_the_settings_is_the_snap_of_the_rolls_at_once() => MainWindowRig.Check(
        rig =>
        {
            string before = PianoRollView.SnapDefault;
            try
            {
                rig.Window.SettingsNow.Roll.Snap = RollSnap.None;
                rig.Window.SettingsChanged();
                Assert.Equal(RollSnap.None, PianoRollView.SnapDefault);
            }
            finally
            {
                PianoRollView.SnapDefault = before;
            }
        },
        sourceControl: false,
        history: false);

    [Fact]
    public void The_key_of_Properties_goes_by_the_panel_and_not_by_a_check_mark_of_the_menu() => MainWindowRig.Check(
        rig =>
        {
            AvalonDock.Layout.LayoutAnchorable panel = rig.Window.Panel("properties")!;
            panel.Hide();   // closed with its own button: the menu does not know
            Assert.False(panel.IsVisible);
            Assert.True(rig.Window.Run("view-properties"));
            Assert.True(rig.Window.Panel("properties")!.IsVisible);
            Assert.True(rig.Window.Run("view-properties"));
            Assert.False(rig.Window.Panel("properties")!.IsVisible);
        },
        sourceControl: false,
        history: false);

    [Fact]
    public void The_palette_lists_a_folded_menu_once() => MainWindowRig.Check(
        rig =>
        {
            System.Windows.Controls.MenuItem more = (System.Windows.Controls.MenuItem)rig.Window.FindName("MenuMore");
            rig.Window.MinWidth = 0;
            rig.Window.Width = 420;   // too narrow for the menus
            rig.Window.UpdateLayout();
            MenuFold row = (MenuFold)System.Windows.Media.VisualTreeHelper.GetParent(more);
            Assert.NotEmpty(row.Folded);
            more.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.MenuItem.SubmenuOpenedEvent, more));
            Assert.NotEmpty(more.Items);   // it holds copies now
            Assert.DoesNotContain(rig.Window.PaletteEntries(), e => e.Group.Contains('»', StringComparison.Ordinal));
        },
        sourceControl: false,
        history: false);

    [Fact]
    public void A_folded_menu_offers_in_an_older_state_what_the_menu_itself_offers() => MainWindowRig.Check(rig =>
    {
        System.Windows.Controls.MenuItem more = (System.Windows.Controls.MenuItem)rig.Window.FindName("MenuMore");
        rig.Window.MinWidth = 0;
        rig.Window.Width = 420;
        rig.Window.UpdateLayout();
        MainWindowRig.Do(rig.Window.EnterLookOnlyAsync("tag:first"));
        more.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.MenuItem.SubmenuOpenedEvent, more));
        System.Windows.Controls.MenuItem[] originals = [.. ((MenuFold)System.Windows.Media.VisualTreeHelper.GetParent(more)).Folded.OfType<System.Windows.Controls.MenuItem>()];
        System.Windows.Controls.MenuItem[] copies = [.. more.Items.OfType<System.Windows.Controls.MenuItem>()];
        Assert.NotEmpty(copies);
        Assert.Equal(originals.Select(o => o.IsEnabled), copies.Select(c => c.IsEnabled));
        Assert.Contains(copies, c => c.IsEnabled);
    });

    [Fact]
    public void Record_and_the_metronome_show_their_keys_and_are_in_the_palette_once() => MainWindowRig.Check(
        rig =>
        {
            IReadOnlyList<PaletteEntry> entries = rig.Window.PaletteEntries();
            Assert.DoesNotContain(entries, e => e.Target is "record" or "metronome");
            Assert.Contains(entries, e => e.Title.StartsWith("Record (", StringComparison.Ordinal));
        },
        sourceControl: false,
        history: false);

    [Fact]
    public void Only_Escape_alone_closes_the_settings() => WpfThread.Run(() =>
    {
        Assert.True(SettingsWindow.Closes(Key.Escape, ModifierKeys.None, null));
        Assert.False(SettingsWindow.Closes(Key.Escape, ModifierKeys.Control, null));
        Assert.False(SettingsWindow.Closes(Key.A, ModifierKeys.None, null));
        Assert.False(SettingsWindow.Closes(Key.Escape, ModifierKeys.None, new System.Windows.Controls.ComboBoxItem()));
        Assert.True(SettingsWindow.Closes(Key.Escape, ModifierKeys.None, new System.Windows.Controls.ComboBox()));
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Reset_all_keys_asks_first(bool yes) => WpfThread.Run(() =>
    {
        StudioSettings settings = new();
        settings.Shortcuts.Keys["save"] = "Ctrl+Alt+S";
        SettingsWindow window = new(settings) { Asked = (_, _) => yes, SearchText = "Reset all keys" };
        System.Windows.Controls.Button button = Buttons(window).Single(b => b.Content as string == "Reset all keys");
        button.RaiseEvent(new System.Windows.RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.Equal(!yes, settings.Shortcuts.Keys.ContainsKey("save"));
    });

    [Theory]
    [InlineData("500", false)]
    [InlineData("many", false)]
    [InlineData("20", true)]
    public void A_number_outside_its_limits_is_refused_with_the_reason(string typed, bool taken) => WpfThread.Run(() =>
    {
        StudioSettings settings = new();
        double before = settings.Editor.FontSize;
        int changed = 0;
        SettingsWindow window = new(settings) { SearchText = "Font size" };
        window.Changed += () => changed++;
        System.Windows.Controls.TextBox field = All<System.Windows.Controls.TextBox>(window)
            .Single(b => System.Windows.Automation.AutomationProperties.GetName(b) == "Font size");
        void Leave() => field.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.UIElement.LostFocusEvent));
        Leave();
        Assert.Equal(0, changed);   // nothing was typed
        field.Text = typed;
        Leave();
        Leave();
        Assert.Equal(taken ? 1 : 0, changed);
        Assert.Equal(taken ? 20 : before, settings.Editor.FontSize);
        string[] says = [.. All<System.Windows.Controls.TextBlock>(window).Where(b => b.Visibility == System.Windows.Visibility.Visible).Select(b => b.Text)];
        Assert.Equal(!taken, says.Any(s => s.StartsWith("\"" + typed + "\" was not taken: enter a number from ", StringComparison.Ordinal)));
    });

    private static IEnumerable<T> All<T>(System.Windows.DependencyObject of)
        where T : System.Windows.DependencyObject =>
        System.Windows.LogicalTreeHelper.GetChildren(of).OfType<System.Windows.DependencyObject>().SelectMany(c => c is T t ? All<T>(c).Prepend(t) : All<T>(c));

    [Fact]
    public void The_window_keeps_the_keys_apart_searches_everywhere_and_shows_a_setting_by_its_id() => WpfThread.Run(() =>
    {
        SettingsWindow window = new(new StudioSettings());
        bool Lists(string title) => All<System.Windows.Controls.TextBlock>(window).Any(b => b.Text == title);
        Assert.True(Lists("Output device"));
        Assert.False(Lists("Undo"));   // a shortcut
        window.Category = SettingsCatalog.Shortcuts;
        Assert.True(Lists("Undo"));
        Assert.False(Lists("Output device"));
        window.SearchText = "sound card";
        Assert.Null(window.Category);
        Assert.True(Lists("Output device"));
        window.Show("editor.word-wrap");
        Assert.Equal((SettingsCatalog.Editors, string.Empty), (window.Category, window.SearchText));
        window.Show("no.such-setting");
        Assert.Equal(SettingsCatalog.Editors, window.Category);
    });

    [Fact]
    public void On_a_narrow_window_the_way_back_and_the_lists_are_whole() => WpfThread.Run(() =>
    {
        StudioSettings settings = new();
        WorkflowRules.Set(settings, "block.open", "editor", Workflow.Ample);
        SettingsWindow window = new(settings) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -9000, Top = -9000, Width = 520, ShowActivated = false };
        window.Show();
        try
        {
            window.Category = SettingsCatalog.General;
            window.UpdateLayout();
            FrameworkElement content = (FrameworkElement)window.Content;
            System.Windows.Controls.Button back = Buttons(window)
                .Single(b => System.Windows.Automation.AutomationProperties.GetName(b).StartsWith("Use the workflow's value", StringComparison.Ordinal));
            foreach (FrameworkElement one in All<System.Windows.Controls.ComboBox>(window).Cast<FrameworkElement>().Append(back))
            {
                Assert.InRange(one.TranslatePoint(new Point(one.ActualWidth, 0), content).X, 1, content.ActualWidth);
                Assert.Null(System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(one));   // nothing of it is cut off
            }
        }
        finally
        {
            window.Close();
        }
    });

    [Theory]
    [InlineData("debug-step-over")]
    [InlineData("debug-step-into")]
    [InlineData("debug-step-out")]
    public void A_step_without_a_Debug_build_says_why_nothing_happens(string id) => MainWindowRig.Check(
        rig =>
        {
            rig.Window.Status.Text = string.Empty;
            Assert.False(rig.Window.Run(id));
            Assert.Equal("No Debug build waits.", rig.Window.Status.Text);
        });

    [Fact]
    public void The_lines_under_the_settings_say_what_really_counts()
    {
        StudioSettings s = new();
        s.Playback.BackgroundBuildThreads = 0;
        int cores = Environment.ProcessorCount, automatic = s.Playback.EffectiveBackgroundThreads();
        SettingsFacts now = new([("a", "Speakers")], automatic, s.Playback.BackgroundBuildMemoryMb, StudioTheme.Known(s.Appearance.Theme), Workflow.Ample);
        Assert.Equal($"Automatic: {automatic} of {cores} cores.", now.Say("build.threads", s));
        Assert.All(SettingsCatalog.Items.Where(i => i.Id != "build.threads"), i => Assert.Null(now.Say(i.Id, s)));   // nothing to say, no line
        s.Playback.OutputDeviceId = "a";
        Assert.Null(now.Say("audio.output-device", s));
        s.Playback.OutputDeviceId = s.Playback.CueDeviceId = "gone";
        Assert.StartsWith("The device you chose is not connected.", now.Say("audio.output-device", s), StringComparison.Ordinal);
        Assert.EndsWith("There is no headphone cue.", now.Say("audio.cue-device", s), StringComparison.Ordinal);
        Assert.Equal($"In use now: {automatic + 1} of {cores} cores. Your change counts from the next start.", (now with { Threads = automatic + 1 }).Say("build.threads", s));
        Assert.StartsWith("In use now: 7 MB.", (now with { MemoryMb = 7 }).Say("build.memory", s), StringComparison.Ordinal);
        s.Appearance.Theme = StudioTheme.Dark;
        Assert.StartsWith("In use now: AMPLE Neon.", (now with { Theme = StudioTheme.Neon }).Say("look.theme", s), StringComparison.Ordinal);
        Assert.Equal("This project uses Nectar. Your own choice is AMPLE.", (now with { Workflow = Workflow.Nectar }).Say("workflow", s));
    }

    [Fact]
    public void A_device_that_is_gone_is_said_with_a_way_back_and_a_change_that_is_not_saved_too() => WpfThread.Run(() =>
    {
        StudioSettings settings = new();
        settings.Playback.OutputDeviceId = "gone";
        bool kept = true;
        SettingsWindow window = new(settings) { Kept = () => kept };
        window.Facts = () => new([], 1, 1, StudioTheme.Metal, Workflow.Ample);
        window.Category = SettingsCatalog.Audio;
        bool Says(string start) => All<System.Windows.Controls.TextBlock>(window).Any(b => b.Visibility == Visibility.Visible && b.Text.StartsWith(start, StringComparison.Ordinal));
        Assert.True(Says("The device you chose is not connected."));
        Assert.False(Says("Not saved"));
        kept = false;
        Buttons(window).Single(b => b.Visibility == Visibility.Visible && b.Content as string == "Use the default")
            .RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.Equal(AudioDevices.Default, settings.Playback.OutputDeviceId);
        Assert.False(Says("The device you chose is not connected."));
        Assert.True(Says("Not saved"));
    });

    private static IEnumerable<System.Windows.Controls.Button> Buttons(System.Windows.DependencyObject of) =>
        System.Windows.LogicalTreeHelper.GetChildren(of).OfType<System.Windows.DependencyObject>()
            .SelectMany(c => c is System.Windows.Controls.Button b ? [b] : Buttons(c));
}
