using System.Windows;
using Ample.Serendipity.MidiLive;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity;

/// <summary>
/// The handlers of the menu bar (File, Edit, View, Build, Help). Save, Save all, Close, Build and play and Stop use the commands and handlers the toolbar
/// and the keys already have; the views of a song (Blocks, Source, Arrangement, Piano roll) belong to the active song.
/// </summary>
public partial class MainWindow
{
    private void ExitClick(object sender, RoutedEventArgs e) => Close();

    private void UndoClick(object sender, RoutedEventArgs e) => Undo();

    private void RedoClick(object sender, RoutedEventArgs e) => Redo();

    private void RollWindowClick(object sender, RoutedEventArgs e)
    {
        if (ActiveSong is { } song) song.OpenRollWindow(this);
        else Status.Text = "The piano roll belongs to a song: open or choose a song first.";
    }

    private void TrackerWindowClick(object sender, RoutedEventArgs e)
    {
        if (ActiveSong is { } song) song.OpenChosenTracker();
        else Status.Text = "A tracker block belongs to a song: open or choose a song first.";
    }

    private void ReplaceClick(object sender, RoutedEventArgs e)
    {
        if (ActiveDocument is { } doc) doc.ShowReplace();
        else Status.Text = "Open a file first.";
    }

    private void PasteSpecialClick(object sender, RoutedEventArgs e)
    {
        if (ActiveSong is { } song) song.RunBoardCommand("board-paste-special");
        else Status.Text = "Open a song first.";
    }

    private void SettingsClick(object sender, RoutedEventArgs e) => OpenSettings(string.Empty);

    // the AMPLE menu's way to the audio output: the settings, searched for it
    private void AudioOutputClick(object sender, RoutedEventArgs e) => OpenSettings("Output device");

    private void ReportProblemClick(object sender, RoutedEventArgs e) =>
        Status.Text = HelpAnchors.OpenSite(ProblemReport.Url()) ? "New issue opened in the browser." : "No browser could open " + ProblemReport.NewIssue + ".";

    // the theme of the AMPLE menu: the same setting as in Settings, which applies at the next start
    private void ThemeMenuClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.MenuItem { Tag: string theme }) return;
        settings.Appearance.Theme = StudioTheme.Known(theme);
        SyncAmpleMenu();
        if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
        Status.Text = settings.Appearance.Theme == StudioTheme.Current ? "Theme kept." : "The theme applies at the next start.";
    }

    private void AmpleMenuOpened(object sender, RoutedEventArgs e) => SyncAmpleMenu();

    private void SyncAmpleMenu()
    {
        ThemeNeonItem.IsChecked = settings.Appearance.Theme == StudioTheme.Neon;
        ThemeDarkItem.IsChecked = settings.Appearance.Theme == StudioTheme.Dark;
        AmplePlayLightsItem.IsChecked = BlockGraphView.LightsOn;
        ShowLabelsItem.IsChecked = settings.Appearance.ShowLabels;
        WorkflowAmpleItem.IsChecked = StudioBehaviour.Person == Workflow.Ample;
        WorkflowNectarItem.IsChecked = StudioBehaviour.Person == Workflow.Nectar;
    }

    // the » of the title bar: the menus that do not fit, with the same items and the same handlers (MenuMirror)
    private void MenuMoreOpened(object sender, RoutedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, MenuMore) || FindPanel<MenuFold>(MainMenu) is not { } row) return;
        MenuMirror.Fill(MenuMore, row.Folded);
    }

    private static T? FindPanel<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            DependencyObject child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T found) return found;
            if (FindPanel<T>(child) is { } inner) return inner;
        }

        return null;
    }

    // Show labels of the AMPLE menu: the same setting as in Settings (Appearance)
    private void ShowLabelsMenuClick(object sender, RoutedEventArgs e)
    {
        settings.Appearance.ShowLabels = !settings.Appearance.ShowLabels;
        ShowLabels(settings.Appearance.ShowLabels);
        SyncAmpleMenu();
        if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
    }

    private void OpenSettings(string search)
    {
        SettingsWindow window = new(settings) { Owner = this, SearchText = search };
        window.Changed += () =>
        {
            ApplyTabIcons();
            ApplyAudioDevice();
            ApplyPlayerWave();
            Playback.FuseBranch.BackgroundMs = PlaybackSettings.RingMs(settings.Playback.StartBufferMs);   // from the next Play or jump
            BlockGraphView.LightsOn = settings.Appearance.PlayLights;   // the setting and the button are one
            ShowLabels(settings.Appearance.ShowLabels);
            Lcd.Format = settings.Appearance.PositionFormat;
            ApplyFloatingHeaders();
            LoopToggle.IsChecked = settings.Playback.LoopSong;   // Loop and Live too
            LiveToggle.IsChecked = settings.Playback.LiveRebuild;
            BlockGraphView.ZoomLimits = settings.Appearance.BoardZoomLimits();
            BlockGraphView.MiniMapOn = settings.Appearance.BoardMiniMap;
            foreach (SongDocument song in OpenDocuments().OfType<SongDocument>())
            {
                song.ApplyControls(settings.Controls);
                song.ShowWaveforms(settings.Appearance.BlockWaveforms);
                song.ShowClipWaveforms(settings.Appearance.ClipWaveforms);
                song.ShowPlaylistTab(settings.Appearance.PlaylistTab);
                song.RedrawBoard();   // the Map and Lights buttons show the settings
            }   // the control scheme applies at once
            SyncViewButtons();   // the Playlist button follows its setting
            foreach (IStudioDocument doc in OpenDocuments())
            {
                doc.ApplyEditorSettings(settings.Editor);   // font size and wrap apply at once
                doc.ApplyReduxSettings(settings.Redux);
            }

            Serendipity.Tracker.TrackerEditorSettings.Use(settings.Tracker);   // open trackers take the keys and the size at once
            if (session is { } open) open.Redux.Level = settings.Redux.ParsedLevel;
            ApplyKodaSetting();
            if (session is { } current && providerInUse != settings.Assistant.Provider) UseAssistant(current.ProjectRoot);
            StudioBehaviour.Refresh();   // the workflow, the key profile and the mouse; a change tells every view (MainWindow.Workflow.cs)
            KeysChanged();   // an own key changes no behaviour, and is still named in the menus and the bar
            _ = settings.Save(StudioSettings.DefaultPath);
        };
        window.ShowDialog();
    }

    private void ListenVolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded) return;
        ListeningVolume.Apply(e.NewValue, audio);   // the player and the Fuse and Pulse output
        StudioLevel.Studio.Set(e.NewValue);
    }

    private void ViewBlocksClick(object sender, RoutedEventArgs e) => ShowView(0);

    private void ViewSourceClick(object sender, RoutedEventArgs e) => ShowView(1);

    private void ViewArrangementClick(object sender, RoutedEventArgs e) => ShowView(2);

    private void ViewRollClick(object sender, RoutedEventArgs e) => ShowView(3);

    private void ViewMixerClick(object sender, RoutedEventArgs e) => ShowView(4);

    private void ViewPlaylistClick(object sender, RoutedEventArgs e) => ShowView(5);

    private void ShowView(int index)
    {
        if (ActiveSong is { } song) song.ViewIndex = index;
        else Status.Text = "The views belong to a song: open or choose a song first.";
        SyncViewButtons();
    }

    // a view button of the bar: its Tag is the index of the view
    private void ViewButtonClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tag } && int.TryParse(tag, System.Globalization.CultureInfo.InvariantCulture, out int index)) ShowView(index);
    }

    /// <summary>Lights the view button of the view that shows in the active song (none without a song); the Playlist button follows its setting.</summary>
    private void SyncViewButtons()
    {
        ViewPlaylistButton.Visibility = settings.Appearance.PlaylistTab ? Visibility.Visible : Visibility.Collapsed;
        LightView([ViewBlocksButton, ViewSourceButton, ViewArrangementButton, ViewRollButton, ViewMixerButton, ViewPlaylistButton], ActiveSong?.ViewIndex ?? -1);
        ApplyFloatingHeaders();   // a window can hold another song now
        SyncFloatingHeaders();
    }

    /// <summary>Lights the button of the view that shows and only that one (a click flips a toggle; this puts it right again).</summary>
    /// <param name="buttons">The view buttons, in the order of the views.</param>
    /// <param name="shown">The view that shows; -1 for none.</param>
    internal static void LightView(IReadOnlyList<System.Windows.Controls.Primitives.ToggleButton> buttons, int shown)
    {
        for (int i = 0; i < buttons.Count; i++) buttons[i].IsChecked = i == shown;
    }

    private void ViewExplorerClick(object sender, RoutedEventArgs e) => ShowPanel("explorer");

    private void ViewToolboxClick(object sender, RoutedEventArgs e) => ShowPanel("toolbox");

    private void ViewReduxClick(object sender, RoutedEventArgs e) => ShowRedux();

    private void BakeClockClick(object sender, RoutedEventArgs e)
    {
        if (ActiveSong is { } song) _ = song.BakeClockValuesAsync(null);
        else Status.Text = "Open a song to bake its clock values.";
    }

    private void GoToFileClick(object sender, RoutedEventArgs e) => ShowFileSwitcher();

    private void RevertClick(object sender, RoutedEventArgs e) => RevertDocument(ActiveDocument);

    /// <summary>Puts the saved text of a file back (File > Revert, the tab menu): one change that Undo takes back, so nothing is lost.</summary>
    private void RevertDocument(IStudioDocument? doc)
    {
        if (doc is null) { Status.Text = "Open a file to revert it."; return; }
        Status.Text = doc.Revert() ? "Reverted " + System.IO.Path.GetFileName(doc.Path) + " to the saved text (Undo brings the changes back)."
            : System.IO.Path.GetFileName(doc.Path) + " has no changes to revert.";
    }

    private void HistoryClick(object sender, RoutedEventArgs e) => ShowRedux(onlyActiveFile: true);

    private void ShowReduxCommand(object sender, System.Windows.Input.ExecutedRoutedEventArgs e) => ShowRedux();

    private void FitBoardClick(object sender, RoutedEventArgs e)
    {
        if (ActiveSong is { } song) song.Fit();
        else Status.Text = "The board belongs to a song: open or choose a song first.";
    }

    private void AboutClick(object sender, RoutedEventArgs e) =>
        new AboutWindow(session?.Spec.Version) { Owner = this }.ShowDialog();
}
