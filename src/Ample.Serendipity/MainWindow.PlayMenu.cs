using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Ample.Serendipity.MidiLive;
using Ample.Storage.Projects;

namespace Ample.Serendipity;

/// <summary>The Play menu: the play controls of the toolbar again, with the keys of the active profile. The menu holds no state: it reads the toolbar when it opens and after each click.</summary>
public partial class MainWindow
{
    // a menu line that does what its key does
    private void RunMenuClick(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string tag } && tag.StartsWith("keys:", StringComparison.Ordinal)) Run(tag["keys:".Length..]);
    }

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
        PlayMetronomeItem.IsChecked = settings.Midi.Take.Metronome;
        PlayCountInItem.IsChecked = LiveAdapter.HasCountIn;
        PlayPatternItem.IsChecked = playsPattern;
        PlayPatternItem.IsEnabled = ActiveSong is not null;
        PlayKnobMovesItem.IsChecked = settings.Midi.Take.KnobMoves;
        bool own = pluginsOnKeys?.IsOwn() == true;
        PluginsOnKeysMenu.IsEnabled = PluginsOnKeysCan;
        PluginsOnKeysMenu.ToolTip = PluginsOnKeysCan ? "A choice of this project" : NoProjectForPlugins;
        (PluginsSharedItem.IsChecked, PluginsOwnItem.IsChecked) = (PluginsOnKeysCan && !own, PluginsOnKeysCan && own);
        foreach (MenuItem item in ItemsUnder(PlayMenu))
        {
            if (item.Tag is string tag && tag.StartsWith("click:", StringComparison.Ordinal)) item.IsChecked = settings.Playback.ClickDb == ClickLevelOf(tag);
            if (ToggleOf(item) is { } toggle) item.IsChecked = toggle.IsChecked == true;
        }
    }

    private const string NoProjectForPlugins = "Open a project first: this is a choice of the project";

    // the project option "Plugins on the keys" (PluginKeysChoice, part B)
    private (Func<bool> IsOwn, Action<bool> SetOwn)? pluginsOnKeys;

    private bool PluginsOnKeysCan => session is not null && pluginsOnKeys is not null;

    private void WirePluginsOnKeys()
    {
        pluginsOnKeys = (
            () => PluginKeysChoice.IsOwn, own => PluginKeysChoice.Set(own ? ProjectPluginKeys.Own : ProjectPluginKeys.Shared));   // the menu is drawn before a project is open
        PluginKeysChoice.Project = () => session is { } open ? (open.ProjectRoot, value => PluginKeysChoice.SaveAsync(open, value)) : null;
        PluginKeysChoice.NotSaved += PluginsNotSaved;
        PluginKeysChoice.Changed += PluginsChanged;
        Closed += (_, _) =>
        {
            PluginKeysChoice.NotSaved -= PluginsNotSaved;
            PluginKeysChoice.Changed -= PluginsChanged;
        };
    }

    private void PluginsNotSaved(string text) => Dispatcher.BeginInvoke(() => Say(text, ToastKind.Warning));

    private void PluginsChanged(string project) => Dispatcher.BeginInvoke(SyncPlayMenu);

    private void PluginsOnKeysClick(object sender, RoutedEventArgs e) => UsePluginsOnKeys(((MenuItem)sender).Tag is "own");

    private void TogglePluginsOnKeys() => UsePluginsOnKeys(pluginsOnKeys?.IsOwn() != true);

    private void UsePluginsOnKeys(bool own)
    {
        if (!PluginsOnKeysCan)
        {
            Say(NoProjectForPlugins + ".");
            return;
        }

        pluginsOnKeys!.Value.SetOwn(own);
        SyncPlayMenu();
        Say(own ? "Plugins on the keys: own copy." : "Plugins on the keys: shared with the song.");
    }

    private ToggleButton? ToggleOf(MenuItem item) => ReferenceEquals(item, PlayRecordItem) ? RecordButton :   // its tag names its keys
        item.Tag is string tag && tag.StartsWith("toggle:", StringComparison.Ordinal) ? FindName(tag[7..]) as ToggleButton : null;

    private void PlayPauseMenuClick(object sender, RoutedEventArgs e) => Run("play-pause");

    private void BuildOnlyMenuClick(object sender, RoutedEventArgs e) => _ = BuildAsync(ActiveSong ?? lastSong, BuildKind.Manual, play: false);

    private PlayMode playModeNow = PlayMode.Build;   // the one place that says which mode is on (PlayModes holds the rules)

    private void PlayModeMenuClick(object sender, RoutedEventArgs e)
    {
        string mode = (string)((MenuItem)sender).Tag;
        ChoosePlayMode(mode == "mode:fuse" ? PlayMode.Fuse : mode == "mode:pulse" ? PlayMode.Pulse : PlayMode.Build);
    }

    private void SetPlayMode(PlayMode mode)
    {
        playModeNow = mode;
        BuildModeButton.IsChecked = mode == PlayMode.Build;   // the mode switch shows one of the three
        FuseModeButton.IsChecked = mode == PlayMode.Fuse;
        PulseModeButton.IsChecked = mode == PlayMode.Pulse;
        PulseModeButton.ToolTip = PlayModes.PulseTip(mode);
        ShowPatternSwitch();
        RefreshTransport();   // the Play button names what it does in this mode
        SyncPlayMenu();
    }

    private void NextPlayModeClick(object sender, RoutedEventArgs e)
    {
        ChoosePlayMode(PlayModes.Next(playModeNow));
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
        PlayWaveItem.IsChecked = WaveToggle.IsChecked == true;   // in the View menu
    }
}
