using System.IO;
using System.Windows;
using System.Windows.Media;
using Ample.Audio.Midi;

namespace Ample.Serendipity;

/// <summary>MIDI files and tracker modules dropped anywhere in the Studio (from Windows or the Solution Explorer), each with its own question, one after the other.</summary>
public sealed partial class MainWindow
{
    private void WireMidiDrop()
    {
        AllowDrop = true;
        PreviewDragOver += (_, e) =>
        {
            if (LookOnly || DroppedMusic(e).Count == 0) return;
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        };
        PreviewDrop += (_, e) =>
        {
            IReadOnlyList<string> paths = DroppedMusic(e);
            if (paths.Count == 0) return;
            e.Handled = true;
            if (RefusedInLook("Import music")) return;
            Dispatcher.BeginInvoke(new Action(() => _ = ImportFilesAsync(paths)));   // the dialog comes after the drag has ended
        };
    }

    // the .mid files and the modules of a drag this window takes: not a move inside the Solution Explorer, and not a drop on a block (that sets the block's file)
    private IReadOnlyList<string> DroppedMusic(DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return [];
        string[] music = [.. files.Where(IsMusic)];
        if (music.Length == 0) return [];
        for (DependencyObject? at = e.OriginalSource as DependencyObject; at is not null; at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
        {
            if (ReferenceEquals(at, Explorer)) return [];
            if (at is BlockGraphView board && board.HasBlockAt(e.GetPosition(board))) return [];
        }

        return music;
    }

    /// <summary>Whether a file that is dropped gets a question of its own: a MIDI file or a tracker module.</summary>
    /// <param name="path">The file.</param>
    /// <returns>True for both.</returns>
    internal static bool IsMusic(string path) => MidiImport.IsMidi(path) || Tracker.TrackerModuleDocument.Is(path);

    private async Task MidiDroppedAsync(string path)
    {
        string file = Path.GetFileName(path);
        if (session is not { } current)
        {
            Say("Open a project first, then drop the MIDI file again.", ToastKind.Error);
            return;
        }

        try
        {
            if (new FileInfo(path).Length > SmfLimits.Standard.MaxFileBytes) throw new SmfFormatException("The MIDI file is bigger than the 64 MB limit.");
            byte[] bytes = await Task.Run(() => File.ReadAllBytes(path));
            MidiImportInfo info = await Task.Run(() => MidiImport.Read(bytes));
            if (current != session) return;
            SongDocument? song = lastSong;
            if (MidiDropWindow.Ask(this, file, info, song is null ? null : Path.GetFileName(song.Path)) is not { } choice) return;
            if (!choice.Convert && song is not null)
            {
                ShowOpen(Path.GetFullPath(song.Path));
                await song.ImportMidiAsync(path, new Point(420, 330));
                return;
            }

            // next to the MIDI file when it is in the project, else in the project folder
            string? inside = FileKinds.ProjectPath(current.ProjectRoot, path);
            string folder = inside is null ? string.Empty : Path.GetDirectoryName(inside)?.Replace('\\', '/') ?? string.Empty;
            (string made, MidiSong result) = await Task.Run(() => MidiConvert.Write(current.ProjectRoot, folder, choice.Name, bytes));
            if (current != session) return;
            await OpenFileAsync(Path.Combine(current.ProjectRoot, made));
            string warnings = result.Score.Warnings.Count > 0 ? " Note: " + string.Join(" ", result.Score.Warnings) : string.Empty;
            Say($"Made {made}: {DryRunPlan.Counted(result.Score.Parts, "part")}, {result.Score.Notes} notes. Press Build and play.{warnings}", ToastKind.Info);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SmfFormatException or ArgumentException or Ample.Core.Abstractions.AmpleException)
        {
            Say(file + " could not be converted: " + ex.Message, ToastKind.Error);
        }
    }
}
