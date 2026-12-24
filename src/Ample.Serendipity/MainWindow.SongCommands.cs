using System.IO;
using System.Windows;
using Ample.Core.Abstractions;
using AvalonDock.Controls;

namespace Ample.Serendipity;

/// <summary>
/// The commands of the song that both Studios have (plan/nectar/CONTRACTS.md): export as WAV or MP3, save a new version, close the loose windows, and a new song that is there at once
/// and gets its name at the first save. Every one goes through the path the menu already has: the export window, the project's journal, the rename of the Solution Explorer.
/// </summary>
public partial class MainWindow
{
    private readonly HashSet<string> packsAsked = new(StringComparer.Ordinal);
    private bool makingSong;

    // a command that nobody waits for: what it cannot handle itself is said here, so it never fails without a word
    private async void RunSongCommand(string id)
    {
        try
        {
            await (id switch
            {
                "export-wav" => ExportSongAsAsync("wav"),
                "export-mp3" => ExportSongAsAsync("mp3"),
                "save-new-version" => SaveNewVersionAsync(),
                // test-pattern-ok: the last arm of a switch that is awaited, not a discard
                _ => NewSongFromTemplateAsync(),
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or AmpleException)
        {
            Say((KeyMap.Find(id)?.Title ?? id) + ": " + ex.Message, ToastKind.Error);
        }
    }

    // Ctrl+R and Ctrl+Shift+R of the Nectar keys: the export window of Build > Export, with the format chosen
    private Task ExportSongAsAsync(string format) => ExportSongAsync(ActiveSong ?? lastSong, format == "mp3" ? ExportFormat.Mp3 : ExportFormat.Wav);

    private void SaveNewVersionClick(object sender, RoutedEventArgs e) => _ = Run("save-new-version");

    private void NewSongTemplateClick(object sender, RoutedEventArgs e) => _ = Run("new-song-template");

    private void DuplicateClick(object sender, RoutedEventArgs e) => OnTheBoard("board-duplicate", "Duplicate");

    private void DeselectClick(object sender, RoutedEventArgs e) => OnTheBoard("board-deselect", "Deselect");

    // the Edit menu acts on the board; the piano roll, the playlist and the rack have the same key on their own selection, and the line says so
    private void OnTheBoard(string command, string name)
    {
        if (RefusedInLook(name)) return;
        if (ActiveSong is not { } song) Status.Text = "Open a song first.";
        else if (song.ViewIndex == 0) _ = song.RunBoardCommand(command);
        else if (KeyMap.Now(command) is { } keys) Status.Text = name + " in this view: " + keys + ".";
    }

    private void CloseLooseWindowsClick(object sender, RoutedEventArgs e) => _ = Run("close-windows");

    /// <summary>Writes the song as it is now to the next free name (song_2, song_3 ...) and goes on in that one; the song before it stays as it was.</summary>
    private async Task SaveNewVersionAsync()
    {
        if (RefusedInLook("Save a new version")) return;
        if (session is not { } current || (ActiveSong ?? lastSong) is not { } song) { Status.Text = "Open a song to save a new version of it."; return; }
        if (IsUnnamed(song.Path)) { await NameSongAsync(song); return; }   // a song without a name gets one first
        string folder = Path.GetDirectoryName(song.Path)!;
        try
        {
            string name = SongVersions.Next(
                Path.GetFileNameWithoutExtension(song.Path), Directory.EnumerateFiles(folder, "*.amplet").Select(f => Path.GetFileNameWithoutExtension(f)));
            string relative = ProjectPathRules.RelativeOf(current.ProjectRoot, Path.Combine(folder, name + ".amplet"))
                ?? throw new AmpleException("AMP5285", "A version of a song is saved inside the project folder.");
            string full = ProjectPathRules.Resolve(current.ProjectRoot, relative);
            if (File.Exists(full)) throw new IOException(relative + " exists already.");
            song.FlushRedux();
            await current.SaveFileAsync(full, song.Text);
            if (current != session || await OpenFileAsync(full) is null) return;
            Say("Saved a new version: " + relative + ".");
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
        {
            Say("Could not save a new version: " + ex.Message, ToastKind.Error);
        }
    }

    /// <summary>
    /// After a build: names the sound packs the song plays that are not on this computer, and where to get them (issue 60). A block without its pack fails, or plays silence with only a
    /// warning (the kit of a drums block), so a build that gave sound is looked at too.
    /// </summary>
    /// <param name="current">The project.</param>
    /// <param name="text">The song.</param>
    /// <param name="heard">Whether the build gave sound: then it is said once for these packs, and not after every build.</param>
    private async Task SayMissingPacksAsync(StudioSession current, string text, bool heard = false)
    {
        IReadOnlyList<Ample.Engine.Library.PackNeed> packs;
        try
        {
            packs = await Task.Run(() => Ample.Engine.Library.PackNeeds.Missing(current.Parse(text), current.Spec, StudioSession.FindAmpleRoot(), current.ProjectRoot));
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
        {
            return;   // the message of the build stands; this line is only an addition
        }

        if (packs.Count == 0 || current != session) return;
        string these = string.Join(' ', packs.Select(p => p.Id));
        if (heard && packsAsked.Contains(these)) return;
        string names = string.Join(", ", packs.Select(p => p.Title)), blocks = string.Join(", ", packs.SelectMany(p => p.Blocks).Distinct(StringComparer.Ordinal).Take(4));
        string silent = heard ? ", so those blocks are silent" : string.Empty;
        string line = $"This song plays {names} (in {blocks}), and {(packs.Count == 1 ? "that sound pack is" : "those sound packs are")} not on this computer{silent}.";
        Say(line + " Get it under Tools, Sound packs.", ToastKind.Error);
        // asked once for these packs: "Not now" is not asked again until the Studio starts again
        if (PictureRun || !packsAsked.Add(these)) return;
        string known = packs.Any(p => p.Known) ? string.Empty : " AMPLE does not have it on its own list, so it cannot fetch it; you can point to a folder that has it.";
        if (ChoiceDialog.Ask(this, "A sound pack is missing", line + known, ["Open Sound packs", "Not now"]) == 0) ShowPacks(packs);
    }

    /// <summary>Closes the windows that stand loose from the main window (piano rolls, patterns, controls, plugins); a file that floats is a file, and stays.</summary>
    private void CloseLooseWindows()
    {
        List<Window> loose = [.. OwnedWindows.OfType<Window>().Where(w => w.IsVisible && w is not LayoutFloatingWindowControl)];
        foreach (Window window in loose) window.Close();
        Status.Text = loose.Count switch { 0 => "No loose window is open.", 1 => "Closed 1 window.", int n => $"Closed {n} windows." };
    }

    private Task NewSongFromTemplateAsync()
    {
        if (session is { } open) return NewSongByFormAsync(open.ProjectRoot);
        Status.Text = "Open a project first.";
        return Task.CompletedTask;
    }

    /// <summary>Makes a song at once, without a question (the behaviour <c>song.new</c>): a real file with a name that is free, so it builds and Undo works from the first moment.</summary>
    /// <param name="folder">The folder of the project.</param>
    private async Task NewSongAtOnceAsync(string folder)
    {
        if (session is not { } current || makingSong || RefusedInLook("New song")) return;
        makingSong = true;   // two quick presses make two songs one after the other, never one file twice
        try
        {
            string name = SongVersions.FreeUnnamed(n => File.Exists(Path.Combine(folder, n + ".amplet")) || Directory.Exists(Path.Combine(folder, n)));
            string relative = ProjectPathRules.RelativeOf(current.ProjectRoot, Path.Combine(folder, name + ".amplet"))
                ?? throw new AmpleException("AMP5285", "A new song goes into a folder of the project.");
            string full = ProjectPathRules.Resolve(current.ProjectRoot, relative);
            Ample.Storage.Projects.SongTemplate from = Ample.Storage.Projects.SongTemplates.Find(StudioBehaviour.Of("song.template"));
            string text = Ample.Storage.Projects.SongTemplates.Text(from.Id, Ample.Storage.Projects.SongTemplates.TitleFromFile(name), from.Tempo, 1);
            await current.SaveFileAsync(full, text);
            settings.Documents.Unnamed.Add(new UnnamedSong { Path = full, Hash = ReduxPatch.Hash(text) });
            settings.Documents.Normalize();
            if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
            if (await OpenFileAsync(full) is SongDocument song) ShowNewSong(song, from.Id);
            Status.Text = "New song." + (KeyMap.Now("save") is { } keys ? " " + keys + " gives it a name." : " Save gives it a name.");
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
        {
            Say("Could not make a new song: " + ex.Message, ToastKind.Error);
        }
        finally
        {
            makingSong = false;
        }
    }

    /// <summary>The first view of a new song: the lanes with the rack in the Nectar layout, else the view of the settings; a Beat shows its steps.</summary>
    private void ShowNewSong(SongDocument song, string template)
    {
        bool beat = template == Ample.Storage.Projects.SongTemplates.BeatId;
        if (settings.Documents.NewSongView == DocumentSettings.BlocksView && song.ShowLane(beat ? LanePart.Rack : LanePart.Playlist)) return;
        song.ViewIndex = settings.Documents.NewSongViewIndex;
        if (beat) song.ShowRack();
    }

    private UnnamedSong? UnnamedOf(string path) => settings.Documents.Unnamed.FirstOrDefault(u => string.Equals(u.Path, path, StringComparison.OrdinalIgnoreCase));

    private bool IsUnnamed(string path) => UnnamedOf(path) is not null;

    private void ForgetUnnamed(string path)
    {
        if (settings.Documents.Unnamed.RemoveAll(u => string.Equals(u.Path, path, StringComparison.OrdinalIgnoreCase)) > 0 && !PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
    }

    /// <summary>
    /// The first save of a song without a name: asks for one and renames the file by the way of the Solution Explorer, so songs and the history that name it follow. The text and the
    /// steps of Undo stay. Cancel saves nothing.
    /// </summary>
    /// <param name="song">The song.</param>
    /// <returns>True when it has its name and is saved.</returns>
    private async Task<bool> NameSongAsync(SongDocument song)
    {
        if (session is not { } current || ProjectPathRules.RelativeOf(current.ProjectRoot, song.Path) is not { } source) return false;
        string folder = ProjectPathRules.FolderOf(source), old = Path.GetFileNameWithoutExtension(song.Path);
        string? Problem(string typed)
        {
            string clean = CleanSongName(typed);
            if (SongNameError(typed) is { } wrong) return wrong;
            return !string.Equals(clean, old, StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(Path.GetDirectoryName(song.Path)!, clean + ".amplet"))
                ? clean + ".amplet exists already." : null;
        }

        if (AskName("Save song", "Name:", old, Problem) is not { } typed) return false;
        string name = CleanSongName(typed);
        song.Retitle(Ample.Storage.Projects.SongTemplates.TitleFromFile(old), Ample.Storage.Projects.SongTemplates.TitleFromFile(name));
        if (!await TrySaveCurrentAsync(song)) return false;
        ForgetUnnamed(song.Path);   // from here it is an ordinary song, also when it keeps the name it had
        if (string.Equals(name, old, StringComparison.OrdinalIgnoreCase)) return true;
        ProjectMove move;
        try
        {
            string destination = ProjectPathRules.Child(folder, name + ".amplet");
            move = await Task.Run(() => current.PlanMove(source, destination));
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
        {
            Say("Saved as " + Path.GetFileName(song.Path) + "; the new name was refused: " + ex.Message, ToastKind.Error);
            return true;
        }

        if (current != session || !await RunMoveAsync(current, move)) return true;
        string full = ProjectPathRules.Resolve(current.ProjectRoot, move.Destination);
        if (OpenDocuments().OfType<SongDocument>().FirstOrDefault(s => string.Equals(s.Path, full, StringComparison.OrdinalIgnoreCase)) is { } renamed) renamed.TakeStepsOf(song);
        Say("Saved as " + move.Destination + ".");
        return true;
    }

    // the songs without a name that were open when the Studio ended, and were never changed: gone before the tabs come back. One that was changed stays, and is asked for its name at its first save
    private async Task DropUntouchedOfBeforeAsync()
    {
        foreach (UnnamedSong unnamed in settings.Documents.Unnamed.ToList())
        {
            if (session is not { } current || ProjectPathRules.RelativeOf(current.ProjectRoot, unnamed.Path) is null) continue;
            // a draft of it was kept when the Studio broke off: there is work in it, so the file stays
            if (current.Drafts.All().Any(d => string.Equals(Path.GetFullPath(d.Path, current.ProjectRoot), unnamed.Path, StringComparison.OrdinalIgnoreCase))) continue;
            try
            {
                if (!File.Exists(unnamed.Path)) ForgetUnnamed(unnamed.Path);
                else await DropUntouchedAsync(unnamed.Path, await File.ReadAllTextAsync(unnamed.Path));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // it stays: a song without a name in the project does no harm
            }
        }
    }

    /// <summary>Takes away the file of a song without a name that was never changed (it was closed): only while the file still is the template, else it stays.</summary>
    /// <param name="path">The full path.</param>
    /// <param name="shown">The text the song had when it closed.</param>
    private async Task DropUntouchedAsync(string path, string shown)
    {
        if (session is not { } current || UnnamedOf(path) is not { } unnamed || ReduxPatch.Hash(shown) != unnamed.Hash) return;
        try
        {
            if (!File.Exists(path) || ReduxPatch.Hash(await File.ReadAllTextAsync(path)) != unnamed.Hash) return;
            if (ProjectPathRules.RelativeOf(current.ProjectRoot, path) is not { } relative) return;
            await current.DeleteAsync([relative]);
            ForgetUnnamed(path);
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // the file stays: a song without a name in the project does no harm
        }
    }
}
