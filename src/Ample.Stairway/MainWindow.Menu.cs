using System.Windows;

namespace Ample.Stairway;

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

    private void ReplaceClick(object sender, RoutedEventArgs e)
    {
        if (ActiveDocument is { } doc) doc.ShowReplace();
        else Status.Text = "Open a file first.";
    }

    private void SettingsClick(object sender, RoutedEventArgs e)
    {
        SettingsWindow window = new(settings) { Owner = this };
        window.Changed += () =>
        {
            ApplyTabIcons();
            ApplyAudioDevice();
            ApplyPlayerWave();
            LightsToggle.IsChecked = settings.Appearance.PlayLights;   // the setting and the button are one
            BlockGraphView.ZoomLimits = settings.Appearance.BoardZoomLimits();
            BlockGraphView.MiniMapOn = settings.Appearance.BoardMiniMap;
            foreach (SongDocument song in OpenDocuments().OfType<SongDocument>())
            {
                song.ApplyControls(settings.Controls);
                song.ShowWaveforms(settings.Appearance.BlockWaveforms);
                song.ShowClipWaveforms(settings.Appearance.ClipWaveforms);
                song.ShowPlaylistTab(settings.Appearance.PlaylistTab);
            }   // the control scheme applies at once
            foreach (IStudioDocument doc in OpenDocuments())
            {
                doc.ApplyEditorSettings(settings.Editor);   // font size and wrap apply at once
                doc.ApplyReduxSettings(settings.Redux);
            }

            if (session is { } open) open.Redux.Level = settings.Redux.ParsedLevel;
            ApplyKodaSetting();
            if (session is { } current && providerInUse != settings.Assistant.Provider) UseAssistant(current.ProjectRoot);
            KeyMap.ActiveProfile = settings.Shortcuts.Profile;
            ShowMenuKeys();   // the keys of the menu follow the shortcuts   // from now on; nothing kept is deleted
            _ = settings.Save(StudioSettings.DefaultPath);
        };
        window.ShowDialog();
    }

    private void ListenVolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded) return;
        audio.Volume = (float)e.NewValue;
        settings.Playback.ListenVolume = e.NewValue;
        settings.Playback.Normalize();
        if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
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
