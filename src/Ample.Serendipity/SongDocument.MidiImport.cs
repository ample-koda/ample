using System.Globalization;
using System.IO;
using System.Windows;
using Ample.Audio.Midi;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// File > Import > MIDI and a .mid dropped on the board (owner, 2026-11-27): the file is read (size-capped, bounded parser), the tracks are shown with check boxes,
/// a file from outside is copied into the project only after Import (the person chooses the folder), and the song gets its midi blocks as one change.
/// </summary>
public sealed partial class SongDocument
{
    /// <summary>Imports a MIDI file into the song: preview, copy into the project when it is outside, one midi block per chosen track (one undo step).</summary>
    /// <param name="path">The full path of the file (inside or outside the project).</param>
    /// <param name="at">The board point of the first new card.</param>
    /// <returns>When it is done.</returns>
    public async Task ImportMidiAsync(string path, Point at)
    {
        if (Refused("Import MIDI")) return;
        string name = System.IO.Path.GetFileName(path);
        if (!MidiImport.IsMidi(path) || !File.Exists(path))
        {
            StatusChanged?.Invoke(name + " is not a MIDI file.");
            return;
        }

        Window? owner = Window.GetWindow(this);
        if (owner is null) return;
        MidiImportInfo info;
        SpecData spec = session.Spec;
        try
        {
            StatusChanged?.Invoke("Reading " + name + "…");
            info = await Task.Run(() => MidiImport.Read(ReadCapped(path), spec));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SmfFormatException)
        {
            StatusChanged?.Invoke(name + " cannot be imported: " + ex.Message);
            return;
        }

        AmpleDocument? model = Parsed;
        ProjectInfo? song = model?.Project;
        string songTiming = song is null
            ? "as the song says"
            : $"{song.Tempo.ToString("0.##", CultureInfo.InvariantCulture)} BPM, {song.MeterNumerator}/{song.MeterDenominator}";
        if (MidiImportWindow.Ask(owner, name, info, MidiImport.IsEmptySong(model), songTiming) is not { } choice)
        {
            StatusChanged?.Invoke("Nothing was imported.");
            return;
        }

        // the file is copied only now that the person said Import; a file of the project is used where it is
        string? project = FileKinds.ProjectPath(session.ProjectRoot, path);
        if (project is null)
        {
            if (FileKinds.All.FirstOrDefault(k => k.Id == "midi") is not { } kind) return;
            project = await CopyIntoProjectAsync(path, kind);
            if (project is null) return;
        }

        string file = project;
        int count = choice.Tracks.Count;
        List<string> lost = [];
        ApplyEdit(
            (doc, text) =>
            {
                (string? next, _, string? error) = MidiImport.Apply(
                    doc, doc.Spec ?? session.Spec, text, file, info, choice.Tracks, choice.TakeTiming, session.Parse, at.X - (BlockGraph.NodeWidth / 2), at.Y - 14,
                    choice.KeepChanges, lost);
                return (next, error);
            },
            $"Imported {DryRunPlan.Counted(count, "track")} of {file}"
                + (choice.KeepChanges ? " with its tempo and meter changes." : choice.TakeTiming ? " with its tempo and meter." : "."));
        if (lost.Count > 0) StatusChanged?.Invoke(string.Join(" ", lost.Distinct()));
    }

    // the bytes of a MIDI file, refused before they are read when the file is bigger than the parser's limit
    private static byte[] ReadCapped(string path)
    {
        long length = new FileInfo(path).Length;
        if (length > SmfLimits.Standard.MaxFileBytes) throw new SmfFormatException("The MIDI file is bigger than the 64 MB limit.");
        if (length == 0) throw new SmfFormatException("The MIDI file is empty.");
        return File.ReadAllBytes(path);
    }
}
