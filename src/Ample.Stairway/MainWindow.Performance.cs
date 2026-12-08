using System.IO;
using System.Windows;
using Ample.Stairway.Performance;
using Ample.Stairway.Playback;

namespace Ample.Stairway;

/// <summary>The Performance workspace (L3, plan/native-studio-performance.md) opened from View > Performance.</summary>
public partial class MainWindow
{
    private PerformanceWindow? performance;

    // H4 (owner, 2026-11-26, "maybe"): a play of the song restarts a set that plays, on the new transport, instead of stopping it
    private void PerformanceSongStarted()
    {
        if (performance is { IsVisible: true } open) open.SongStarted();
    }

    private void ViewPerformanceClick(object sender, RoutedEventArgs e)
    {
        if (performance is { IsVisible: true } open)
        {
            open.Activate();
            return;
        }

        if (session is not { } current || ActiveSong is not { } song)
        {
            Status.Text = "Open a song to perform its blocks.";
            return;
        }

        PlayMode mode = PlayModes.Of(FuseModeButton.IsChecked == true, PulseModeButton.IsChecked == true);
        IReadOnlyList<(string, string)> blocks = [.. current.Parse(song.Text).Blocks.Where(b => !b.Skipped).Select(b => (b.Name, b.Type))];
        PerformanceHost host = new(
            Path.GetFileName(song.Path),
            blocks,
            mode,
            set =>
            {
                // the text the clips are made from is the one in view when Enter is pressed
                try
                {
                    return (new PerformanceSet(set, new ClipBranches(current, mode), song.Path, song.Text, FuseWorkers.ForStudio), null);
                }
                catch (ArgumentException ex)
                {
                    return (null, ex.Message);
                }
            },
            set => PerformanceStore.Save(current.ProjectRoot, set).Error,
            (parts, done) => _ = CaptureAsNewSongAsync(current, song, parts, done))
        {
            Style = PerformanceStore.LoadStyle(current.ProjectRoot),
            SaveStyle = look => PerformanceStore.SaveStyle(current.ProjectRoot, look).Error,
            Quick = shuffle => QuickStart.Make(DeckSongs.QuickBlocks(current.Parse(song.Text)), shuffle),
            ProjectRoot = current.ProjectRoot,
            Tempo = current.Parse(song.Text).Project?.Tempo ?? 0,
            SongInfo = DeckSongs.Analyse(song.Path, current.Parse(song.Text)),
            Decks = DecksFor(current, song, mode),
            DjSet = new DjSetHost(() => PrepareDjRecording(current), (text, title) => _ = SaveDjSetAsync(current, text, title)),
        };
        performance = new PerformanceWindow(PerformanceStore.Load(current.ProjectRoot), host) { Owner = this };
        performance.Show();
    }

    // the song decks (PF9): the other songs of the open project, read and made into sets on demand; the saved layout presets live in the project ui-state
    private static DeckHost DecksFor(StudioSession current, SongDocument song, PlayMode mode)
    {
        List<(string Path, string Text)> all = [.. SequencerSongs.OnDisk(current.ProjectRoot).Where(s => !string.Equals(Path.GetFullPath(s.Path), Path.GetFullPath(song.Path),
            StringComparison.OrdinalIgnoreCase))];
        return new DeckHost(
            [.. all.Select(s => (Path.GetFileName(s.Path), s.Path))],
            path =>
            {
                (string Path, string Text) found = all.FirstOrDefault(s => s.Path == path);
                if (found.Path is null) return (null, "That song is not in the project.");
                try
                {
                    return (DeckSongs.Analyse(path, current.Parse(found.Text)), null);
                }
                catch (Ample.Core.Abstractions.AmpleException ex)
                {
                    return (null, ex.Message);
                }
            },
            (path, layout) =>
            {
                (string Path, string Text) found = all.FirstOrDefault(s => s.Path == path);
                if (found.Path is null) return (null, "That song is not in the project.");
                try
                {
                    return (new PerformanceSet(layout, new ClipBranches(current, mode), path, found.Text, FuseWorkers.ForStudio), null);
                }
                catch (ArgumentException ex)
                {
                    return (null, ex.Message);
                }
            },
            () => DeckPresets.Parse(PerformanceStore.LoadKey(current.ProjectRoot, DeckPresets.StoreKey)),
            presets => PerformanceStore.SaveKey(current.ProjectRoot, DeckPresets.StoreKey, DeckPresets.ToJson(presets)).Error);
    }

    // the place of a new DJ set recording: captures/dj-set-<time>.wav inside the project (resolved, never joined as text); a name that is taken gets a number
    private static (string? Full, string? Relative, string? Error) PrepareDjRecording(StudioSession current)
    {
        Ample.Audio.IO.PhysicalFileSystem fs = new();
        try
        {
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
            for (int n = 0; n < 50; n++)
            {
                string relative = "captures/dj-set-" + stamp + (n == 0 ? string.Empty : "-" + n.ToString(System.Globalization.CultureInfo.InvariantCulture)) + ".wav";
                string full = Ample.Audio.IO.ProjectPath.Resolve(fs, current.ProjectRoot, relative);
                if (!File.Exists(full)) return (full, relative, null);
            }

            return (null, null, "There are too many recordings with that name.");
        }
        catch (Exception ex) when (ex is Ample.Core.Abstractions.AmpleException or ArgumentException or IOException or UnauthorizedAccessException)
        {
            return (null, null, "The recording place could not be made: " + ex.Message);
        }
    }

    // the song of a recorded DJ set: a new file next to the others, through the black box journal like every save, opened when it is made
    private async Task SaveDjSetAsync(StudioSession current, string text, string title)
    {
        Ample.Audio.IO.PhysicalFileSystem fs = new();
        try
        {
            string relative = CaptureEdit.FreeName(
                title.Replace(' ', '-').ToLowerInvariant() + ".amplet", r => File.Exists(Ample.Audio.IO.ProjectPath.Resolve(fs, current.ProjectRoot, r)));
            string full = Ample.Audio.IO.ProjectPath.Resolve(fs, current.ProjectRoot, relative);   // checked again where it is written (security rule 2)
            await current.SaveFileAsync(full, text);
            Say("The DJ set is saved as " + Path.GetFileName(full) + ".");
            await OpenFileAsync(full);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Ample.Core.Abstractions.AmpleException)
        {
            Say("The DJ set could not be saved as a song: " + ex.Message, ToastKind.Error);
        }
    }

    // the capture as a new song next to the one in view (owner, 2026-11-26): the played blocks get their runs, the other placed blocks are emptied, the song in
    // view is not changed; a new file needs no Undo (deleting it takes it back). The name is made here, never typed, and resolved inside the project.
    private async Task CaptureAsNewSongAsync(
        StudioSession current, SongDocument song, IReadOnlyDictionary<string, IReadOnlyList<Ample.Language.Part>> parts, string done)
    {
        string text = song.Text;
        (string? next, IReadOnlyList<string> emptied, string? error) = CaptureEdit.NewSong(current.Parse(text), text, parts);
        if (next is null)
        {
            Say(error ?? "The capture could not be made into a song.", ToastKind.Warning);
            return;
        }

        Ample.Audio.IO.PhysicalFileSystem fs = new();
        try
        {
            string relative = CaptureEdit.FreeName(
                current.RelativePath(song.Path), r => File.Exists(Ample.Audio.IO.ProjectPath.Resolve(fs, current.ProjectRoot, r)));
            string full = Ample.Audio.IO.ProjectPath.Resolve(fs, current.ProjectRoot, relative);   // checked again where it is written (security rule 2)
            await current.SaveFileAsync(full, next);   // a new song goes through the black box journal like every save
            Say($"{done} Saved as {Path.GetFileName(full)} ({emptied.Count} other block(s) emptied); {Path.GetFileName(song.Path)} is unchanged.");
            await OpenFileAsync(full);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Ample.Core.Abstractions.AmpleException)
        {
            Say("The performance could not be saved as a song: " + ex.Message, ToastKind.Error);
        }
    }
}
