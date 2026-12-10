using System.IO;
using Ample.Core.Abstractions;

namespace Ample.Serendipity;

/// <summary>V1: opening a .mid file of the project.</summary>
public sealed partial class MainWindow
{
    private async Task<IStudioDocument?> OpenMidiAsync(StudioSession current, string full)
    {
        MidiOverview overview;
        try
        {
            string relative = current.RelativePath(full);
            using (BeginBusy("Reading " + Path.GetFileName(full) + "…", null)) overview = await Task.Run(() => MidiOverview.Read(current.ProjectRoot, relative));
        }
        catch (Exception ex) when (ex is AmpleException or Ample.Audio.Midi.SmfFormatException or ArgumentException or IOException or UnauthorizedAccessException)
        {
            Say(Path.GetFileName(full) + " is not a readable MIDI file of the project: " + ex.Message, ToastKind.Error);
            return null;
        }

        if (current != session) return null;
        if (ShowOpen(full) is { } again) return again;
        MidiDocument doc = new(full, overview);
        doc.StatusChanged += line => Status.Text = line;
        doc.CopyRequested += (name, notes, bars) =>
        {
            SongDocument? song = lastSong ?? OpenDocuments().OfType<SongDocument>().LastOrDefault();
            if (song is null)
            {
                Say("Open the song the clip belongs in, then press the button again.", ToastKind.Error);
                return;
            }

            ShowOpen(Path.GetFullPath(song.Path));
            song.AddMidiClip(name, notes, bars);
        };
        AddDocument(doc);
        NoteRecentFile(current, full);
        return doc;
    }
}
