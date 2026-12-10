using System.IO;
using Ample.Audio.Instruments;
using Ample.Core.Abstractions;

namespace Ample.Serendipity;

/// <summary>V5: a SoundFont of the project opens as a read-only viewer tab (presets and samples), read off the UI thread.</summary>
public partial class MainWindow
{
    private async Task<IStudioDocument?> OpenSoundFontAsync(StudioSession current, string full)
    {
        string resolved;
        try
        {
            // a file of the project only: the path goes through the project's own rules (no way out, no private folder, no link)
            resolved = ProjectPathRules.Resolve(current.ProjectRoot, current.RelativePath(full));
        }
        catch (Exception ex) when (ex is AmpleException or ArgumentException or IOException)
        {
            Say("Cannot open " + Path.GetFileName(full) + ": " + ex.Message, ToastKind.Error);
            return null;
        }

        Sf2Overview overview;
        try
        {
            using (BeginBusy("Reading " + Path.GetFileName(full) + "…", null)) overview = await Task.Run(() => Sf2Overview.Read(resolved));
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
        {
            Say(Path.GetFileName(full) + " is not a readable SoundFont: " + ex.Message, ToastKind.Error);
            return null;
        }

        if (current != session) return null;
        if (ShowOpen(full) is { } again) return again;
        SoundFontDocument doc = new(current, full, overview);
        doc.StatusChanged += line => Status.Text = line;
        AddDocument(doc);
        NoteRecentFile(current, full);
        Explorer.Reveal(full);
        return doc;
    }
}
