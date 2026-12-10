using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Ample.Serendipity;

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
        PlayMode mode = playModeNow;
        PlayModeBuildItem.IsChecked = mode == PlayMode.Build;   // one of the three, as the mode switch
        PlayModeFuseItem.IsChecked = mode == PlayMode.Fuse;
        PlayModePulseItem.IsChecked = mode == PlayMode.Pulse;
        PlayModePulseItem.IsEnabled = PlayModes.PulseEnabled(mode);
        PlayModePulseItem.ToolTip = PlayModes.PulseTip(mode);
        PlayRecordItem.IsEnabled = RecordButton.IsEnabled;
        PlayRecordItem.ToolTip = RecordButton.ToolTip;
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
        playModeNow = mode;
        BuildModeButton.IsChecked = mode == PlayMode.Build;   // the mode switch shows one of the three
        FuseModeButton.IsChecked = mode == PlayMode.Fuse;
        PulseModeButton.IsChecked = mode == PlayMode.Pulse;
        PulseModeButton.ToolTip = PlayModes.PulseTip(mode);
        RefreshTransport();   // the Play button names what it does in this mode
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
        else if (ReferenceEquals(toggle, LoopToggle) || ReferenceEquals(toggle, LiveToggle)) PlaybackToggleClick(toggle, e);
        SyncPlayMenu();   // a handler may refuse (no Fuse playback for Rec): the menu shows what holds
    }
}
