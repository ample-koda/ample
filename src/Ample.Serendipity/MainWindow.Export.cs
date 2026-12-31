using System.IO;
using System.Windows;
using Ample.Core.Abstractions;

namespace Ample.Serendipity;

/// <summary>
/// H5: File &gt; Export &gt; Song audio (Ctrl+R): builds the song, writes the audio to the exports folder
/// with a modal that shows progress and has a Stop that cancels, then shows the file in the Project panel.
/// </summary>
public partial class MainWindow
{
    private void ExportSongClick(object sender, RoutedEventArgs e) => _ = ExportSongAsync(ActiveSong ?? lastSong);

    // the import-amplet blocks of a song and the songs they import (the export window shows each imported song with its own blocks)
    private static Dictionary<string, string> ImportsOf(SongDocument song)
    {
        Dictionary<string, string> imports = new(StringComparer.Ordinal);
        foreach (Ample.Language.BlockNode b in song.Parsed?.Blocks ?? [])
        {
            if (b.Type != "import-amplet") continue;
            string file = b.Parameters.FirstOrDefault(p => p.Name == "file")?.Value.Trim().Trim('"') ?? b.Name;
            imports[b.Name] = file;
        }

        return imports;
    }

    private async Task ExportSongAsync(SongDocument? song, ExportFormat? wanted = null)
    {
        if (RefusedInLook("Export")) return;
        if (session is null) return;
        if (song is null) { Status.Text = "Open a song to export its audio."; return; }
        // the person chooses the file (also outside the project), then how to write it, before anything is built
        string exports = Path.Combine(session.ProjectRoot, SongExport.Folder);
        Microsoft.Win32.SaveFileDialog dialog = new()
        {
            Title = "Export the song audio",
            Filter = ExportOptions.FilterFor(ExportEngines.FlacAvailable(SongExport.FindFfmpeg())),
            FilterIndex = ExportOptions.FilterIndexOf(wanted ?? settings.Export.Last()),
            InitialDirectory = Directory.Exists(exports) ? exports : session.ProjectRoot,
            FileName = Path.GetFileNameWithoutExtension(song.Path),
            AddExtension = true,
            OverwritePrompt = true,
        };
        if (dialog.ShowDialog(this) != true) return;
        if (ExportOptions.Target(dialog.FileName, dialog.FilterIndex) is not var (target, format)) { Say("That is not a file path for an export.", ToastKind.Error); return; }
        if (ExportDialog.Ask(this, format, settings.Export.For(format)) is not { } options) return;
        settings.Export.Remember(format, options);
        if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
        SaveSequenceTabs();
        song.FlushRedux();
        BuildTicket? ticket = builds.Start(BuildKind.Manual, song);
        if (ticket is null) return;
        StudioSession current = session;
        string text = song.Text;
        string path = song.Path;
        StopAudio(keepPosition: true);
        ShowBuildBusy();
        Status.Text = "Exporting " + Path.GetFileName(path) + "…";
        BuildRun run = BeginBuildLog(song, Path.GetFileName(path), "Export");
        using BusyGate.BusyWork work = busy.BeginWork("Exporting " + Path.GetFileName(path) + "…", ticket.Cancel, ownWindow: !PictureRun);
        ShowBusyAfterDelay();
        ExportProgressWindow? window = PictureRun ? null : new(Path.GetFileName(path), run, song.Groups, ImportsOf(song), ticket.Cancel) { Owner = this };
        window?.Show();
        string written = format.ToString().ToLowerInvariant();
        Stream? audioStream = null;
        try
        {
            BlockBuildRun states = song.BuildStarted(text);
            BuildOutcome outcome;
            try { outcome = await Task.Run(() => current.BuildAsync(path, text, ticket.Token, states, run), ticket.Token); }
            finally { song.BuildEnded(states); }
            audioStream = outcome.Audio;
            if (audioStream is null) { Say(outcome.Message, ToastKind.Error); return; }
            // a float master exports its float mix (real 24 bit, 32 bit float, limiter and dither as chosen); otherwise the 16-bit master
            if (outcome.MixTakeId is { } mixId && current.OpenFloatExport(mixId, options, outcome.CeilingCentiDb, outcome.TruePeak, ticket.Token) is { } real)
            {
                audioStream.Dispose();
                audioStream = real;
            }

            string note = await SongExport.RunAsync(target, format, options, audioStream, p => Dispatcher.InvokeAsync(() =>
            {
                work.Report(p);
                window?.Encoding(p, written);
            }), ticket.Token);
            if (current != session) return;
            if (current.InProject(target) is not null) Explorer.Reveal(target);   // a file inside the project shows in the Project panel
            Say("Exported to " + target + "." + note);
        }
        catch (OperationCanceledException)
        {
            run.Fail("Export stopped.", stopped: true);
            if (current == session) Say("Export stopped; nothing was written.");
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            run.Fail("Export failed: " + ex.Message);
            if (current == session) Say("Export failed: " + ex.Message, ToastKind.Error);
        }
        finally
        {
            try { audioStream?.Dispose(); }
            finally
            {
                builds.Finish(ticket);
                window?.Finish();
                if (!windowClosed) ShowBuildBusy();
            }
        }
    }
}
