using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Ample.Stairway;

/// <summary>The Play menu: the play controls of the toolbar again, with the keys of the active profile. The menu holds no state: it reads the toolbar when it opens and after each click.</summary>
public partial class MainWindow
{
    private void PlayMenuOpened(object sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, PlayMenu)) SyncPlayMenu();
    }

    /// <summary>Makes the checks of the Play menu the state of the toolbar toggles.</summary>
    private void SyncPlayMenu()
    {
        PlayMode mode = PlayModes.Of(FuseModeButton.IsChecked == true, PulseModeButton.IsChecked == true);
        PlayModeBuildItem.IsChecked = mode == PlayMode.Build;
        PlayModeFuseItem.IsChecked = PlayModes.FuseOn(mode);   // Pulse builds on Fuse: its radio shows Fuse on as well
        PlayModePulseItem.IsChecked = PlayModes.PulseOn(mode);
        PlayModePulseItem.IsEnabled = PlayModes.PulseEnabled(mode);
        PlayModePulseItem.ToolTip = PlayModes.PulseTip(mode);
        foreach (MenuItem item in PlayMenu.Items.OfType<MenuItem>())
        {
            if (ToggleOf(item) is { } toggle) item.IsChecked = toggle.IsChecked == true;
        }
    }

    private ToggleButton? ToggleOf(MenuItem item) =>
        item.Tag is string tag && tag.StartsWith("toggle:", StringComparison.Ordinal) ? FindName(tag[7..]) as ToggleButton : null;

    private void PlayPauseMenuClick(object sender, RoutedEventArgs e) => Run("play-pause");

    private void BuildOnlyMenuClick(object sender, RoutedEventArgs e) => _ = BuildAsync(ActiveSong ?? lastSong, BuildKind.Manual, play: false);

    private PlayMode playModeNow = PlayMode.Build;   // the one place that says which mode is on (PlayModes holds the rules)

    private void PlayModeMenuClick(object sender, RoutedEventArgs e)
    {
        string mode = (string)((MenuItem)sender).Tag;
        SetPlayMode(PlayModes.Choose(playModeNow, mode == "mode:fuse" ? PlayMode.Fuse : mode == "mode:pulse" ? PlayMode.Pulse : PlayMode.Build));
    }

    private void SetPlayMode(PlayMode mode)
    {
        if (mode == PlayMode.Pulse && !Experimental.Enabled) mode = PlayMode.Fuse;   // Pulse is not in this build (plan/native-studio-experimental.md)
        playModeNow = mode;
        FuseModeButton.IsChecked = PlayModes.FuseOn(mode);   // Pulse builds on Fuse: both show on in Pulse
        PulseModeButton.IsChecked = PlayModes.PulseOn(mode);
        // the button names what it does in this mode
        PlayLabel.Text = PlayModes.PulseOn(mode) ? "Pulse and play" : PlayModes.FuseOn(mode) ? "Fuse and play" : "Build and play";
        PlayButton.ToolTip = PlayModes.PulseOn(mode) ? "Play with Pulse (F5)" : PlayModes.FuseOn(mode) ? "Play with Fuse (F5)" : "Build the song and play it (F5)";
        System.Windows.Automation.AutomationProperties.SetName(PlayButton, PlayLabel.Text);
        PulseModeButton.IsEnabled = PlayModes.PulseEnabled(mode);   // greyed while Fuse is off
        PulseModeButton.ToolTip = PlayModes.PulseTip(mode);
        SyncPlayMenu();
    }

    private void NextPlayModeClick(object sender, RoutedEventArgs e)
    {
        SetPlayMode(PlayModes.Next(playModeNow));
        Say("Play mode: " + playModeNow + ".");
    }

    private void PlayToggleMenuClick(object sender, RoutedEventArgs e)
    {
        if (ToggleOf((MenuItem)sender) is not { } toggle) return;
        toggle.IsChecked = toggle.IsChecked != true;   // as a click on the button; the buttons that act on a click run their handler
        if (ReferenceEquals(toggle, WaveToggle)) WaveToggleClick(toggle, e);
        else if (ReferenceEquals(toggle, MidiInButton)) MidiInClick(toggle, e);
        else if (ReferenceEquals(toggle, MonitorButton)) MonitorClick(toggle, e);
        else if (ReferenceEquals(toggle, RecordButton)) RecordClick(toggle, e);
        SyncPlayMenu();   // a handler may refuse (no Fuse playback for Rec): the menu shows what holds
    }
}
