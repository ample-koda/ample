using System.IO;
using System.Windows;
using Ample.Core.Abstractions;
using Ample.Storage.Takes;

namespace Ample.Serendipity;

/// <summary>Clearing the takes of the open song (owner, 2026-11-27; Build > Clear the takes of this song).</summary>
public sealed partial class MainWindow
{
    // the song it acts on: the active one, or the song a text file was last opened from
    private SongDocument? ToolsSong => ActiveSong;

    private void BuildMenuOpened(object sender, RoutedEventArgs e) => ClearSongTakesItem.IsEnabled = session is not null && ToolsSong is not null;

    private async void ClearSongTakesClick(object sender, RoutedEventArgs e)
    {
        if (session is not { } current || ToolsSong is not { } song)
        {
            Status.Text = "Open a song to clear its takes.";
            return;
        }

        string name = System.IO.Path.GetFileName(song.Path);
        string text = song.Text;   // the editor's text is read here, on the UI thread, never on the pool (#2784)
        bool withImported = false;
        IReadOnlyList<string> imported;
        try
        {
            imported = await Task.Run(() => current.ImportedSongPaths(text));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or AmpleException)
        {
            imported = [];
        }

        if (imported.Count > 0)
        {
            int answer = ChoiceDialog.Ask(this, "Clear the takes of " + name, ImportedQuestion(name, imported), ["This song only", "With the imported songs", "Cancel"]);
            if (answer is < 0 or 2)
            {
                Status.Text = "Nothing was cleared.";
                return;
            }

            withImported = answer == 1;
        }

        Status.Text = $"Counting the takes of {name}…";
        StorageCleanPlan plan;
        IReadOnlySet<string> blocks;
        try
        {
            (plan, blocks) = await current.PlanSongClearAsync(song.Text, withImported, CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or AmpleException)
        {
            Status.Text = "The takes could not be counted: " + ex.Message;
            return;
        }

        if (plan.TakeIds.Count == 0)
        {
            Status.Text = $"{name} has no takes to clear.";
            return;
        }

        if (!DryRunWindow.Confirm(this, DryRunPlan.ForSongClear(name, plan)))   // M12: the dry run with every block's takes and sizes
        {
            Status.Text = "Nothing was cleared.";
            return;
        }

        StopAll();   // the playback reads these takes: it stops first (Fuse and Pulse included)
        Status.Text = $"Clearing the takes of {name}…";
        try
        {
            Progress<StorageProgress> progress = new(p => Status.Text = $"Clearing the takes of {name}… {(p.Total == 0 ? 100 : p.Done * 100 / p.Total)}%");
            long freed = await current.ClearSongAsync(plan, blocks, progress, CancellationToken.None);
            song.SetWaveforms(new Dictionary<string, WavePeaks>());   // the waveforms on the board were drawn from these takes
            Status.Text = $"Cleared the takes of {name}: {ReduxCleanup.Size(freed)} freed. The next build makes them again.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or AmpleException)
        {
            Status.Text = "The takes could not be cleared: " + ex.Message;
        }
    }

    /// <summary>The question when a song imports other songs: their takes too, or this song's only.</summary>
    /// <param name="name">The song's file name.</param>
    /// <param name="imported">The project paths of the imported songs.</param>
    /// <returns>The text.</returns>
    internal static string ImportedQuestion(string name, IReadOnlyList<string> imported) =>
        $"{name} imports {(imported.Count == 1 ? "1 song" : imported.Count + " songs")}: {string.Join(", ", imported.Take(5))}{(imported.Count > 5 ? ", …" : string.Empty)}.\n\n"
        + "With the imported songs, their takes are cleared too; they are made again when the song is built.";

    /// <summary>The warning before the takes of a song are cleared: how much it frees, and what stays.</summary>
    /// <param name="name">The song's file name.</param>
    /// <param name="plan">The dry run.</param>
    /// <returns>The text.</returns>
    internal static string SongClearQuestion(string name, StorageCleanPlan plan) =>
        $"This removes {plan.TakeIds.Count} takes of {name} and frees {ReduxCleanup.Size(plan.Bytes)} on disk.\n\n"
        + "Playback stops. The next build or play makes the takes again, which can take a while for a big song.\n"
        + "Chosen, final and baked takes stay. A block with the same name in another song of this project loses its takes too.";

    /// <summary>
    /// N2: with source control on, Save all also makes a checkpoint of the project's history (a choice of the wizard), named after the time and the saved files;
    /// a failure only says so.
    /// </summary>
    private async Task CheckpointAfterSaveAllAsync(IReadOnlyList<string> savedFulls)
    {
        if (session is not { } current || !current.SourceControl.CheckpointOnSaveAll) return;   // off, or on without this
        List<string> files = [.. savedFulls.Select(f => ProjectPathRules.RelativeOf(current.ProjectRoot, f) ?? System.IO.Path.GetFileName(f))];
        string name = SaveCheckpoint.Name(DateTimeOffset.Now, files);
        try
        {
            if (await Task.Run(() => current.CheckpointAsync(name))) Status.Text = (Status.Text ?? string.Empty).TrimEnd('.') + "; checkpoint \"" + name + "\".";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or AmpleException)
        {
            Say("Saved, but no checkpoint was made: " + ex.Message, ToastKind.Error);
        }
    }

    // M2: Project > Project settings: the AMPLE Redux budget and retention, the automatic clean-up and the default engine
    private void ProjectSettingsClick(object sender, RoutedEventArgs e)
    {
        if (session is not { } current) { Status.Text = "Open a project first."; return; }
        ProjectSettingsWindow window = new(current)
        {
            Owner = this,
            ChangeSourceControl = over => current.SourceControl.IsOn ? TurnOffSourceControlAsync(over) : TurnOnSourceControlAsync(over),
        };
        if (window.ShowDialog() != true) return;
        Say("Saved the project settings.");
        EditorButtons.ApplyApp(Ample.Engine.Modules.ModuleService.ProjectLookAt(current.ProjectRoot));
        UseProjectWorkflow(current.ProjectRoot);
        ShowPulseModeSoon();
        SampleSettingsChanged(current);
    }

    // M5: Project > Project storage: what the takebank uses and a clean-up with a dry run first
    private void StorageClick(object sender, RoutedEventArgs e)
    {
        if (session is not { } current) { Status.Text = "Open a project first."; return; }
        StorageWindow window = new(current, StopAll) { Owner = this };
        window.Show();
    }

    // R5: Tools > Separate audio and transcribe: the server's own job (Faer or an installed analysis plugin), kept in the project's analysis cache
    private void TranscribeClick(object sender, RoutedEventArgs e)
    {
        if (session is not { } current) { Status.Text = "Open a project first."; return; }
        new TranscribeWindow(current) { Owner = this }.Show();
    }

    // M8: Tools > Get sound packs: the folders, the SoundFont and the packs of the list
    private void PacksClick(object sender, RoutedEventArgs e) => ShowPacks([]);

    // needed: the packs the open song misses, which come first in the window
    private void ShowPacks(IReadOnlyList<Ample.Engine.Library.PackNeed> needed)
    {
        PacksWindow packs = new(session?.ProjectRoot ?? Directory.GetCurrentDirectory(), needed) { Owner = this };
        packs.PacksRead += RefreshLiveSounds;   // a block of the song that waited for a pack plays under the keys at once
        packs.Show();
    }

    // M9: Assistance > Doctor looks at what this machine has for the Studio, and at the health of the open project
    private void DoctorClick(object sender, RoutedEventArgs e) => ShowDoctor(this);

    private DoctorWindow ShowDoctor(Window? owner)
    {
        StudioSession? current = session;
        SongDocument? song = ActiveSong;   // M1: the health of the open song too
        DoctorWindow window = new(async () =>
        {
            IReadOnlyList<DoctorCheck> machine = await Task.Run(() => DoctorChecks.Machine(
                ExportEngines.Here(fresh: true),
                SongExport.FindFfmpeg(),
                CodexLocator.Find(null) is not null,
                [.. AudioDevices.List().Select(d => d.Name)]));
            if (current is null) return machine;
            IReadOnlyList<(string Code, string Severity, string Message, string? Repair)> findings = await current.HealthAsync();
            IReadOnlyList<DoctorCheck> packs = await Task.Run(() => PackReport.Here(current.ProjectRoot, deep: true));   // opens files: off the window's thread
            DoctorCheck storage = DoctorPacks.Storage((await current.StorageOverviewAsync(CancellationToken.None)).Overview);
            IReadOnlyList<DoctorCheck> songChecks = song?.Parsed is { } parsed
                ? await Task.Run(() => SongHealth.Checks(Path.GetFileName(song.Path), parsed, p => DoctorPaths.Exists(current.ProjectRoot, p)))
                : [];
            return [.. machine, .. packs, .. DoctorReport.Project(findings), .. songChecks, storage, BackupRules.Age(current.LastBackup())];
        })
        { Owner = owner };
        window.Show();
        return window;
    }

    // M10: Tools > Analyse the master: tempo, key, loudness, spectrum, pitch or melody of the master take of the last build
    private void AnalyseMasterClick(object sender, RoutedEventArgs e)
    {
        if (RefusedInLook("Analyse the master")) return;
        if (session is not { } current) { Status.Text = "Open a project first."; return; }
        if (current.LastMasterTakeId is null) { Say("Build the song first: there is no master to analyse yet.", ToastKind.Error); return; }
        new AnalysisWindow(kind => current.AnalyseMasterAsync(kind)) { Owner = this }.Show();
    }

    // after a build: keeps the takebank under its soft limit when the project turned automatic clean-up on, and says what went or why it stopped
    private async Task KeepTakesUnderLimitAsync(StudioSession current)
    {
        try
        {
            string? said = await Task.Run(() => current.KeepUnderLimitAsync(CancellationToken.None));
            if (said is not null && current == session) Say(said);
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            if (current == session) Say("Automatic clean-up stopped: " + ex.Message, ToastKind.Warning);
        }
    }
}
