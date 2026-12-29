using System.IO;
using System.Windows.Controls;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>A block that becomes audio, and back.</summary>
public sealed partial class SongDocument
{
    private bool makingAudio;

    /// <summary>Builds the sound of a block, keeps it as a file of the project and lets that play in its place, as one step of Undo.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The new block, or null with the reason in the status line.</returns>
    internal async Task<string?> ConvertToAudioAsync(string block)
    {
        if (Refused("Convert to audio")) return null;
        AmpleDocument doc = ModelNow();
        if (AudioCopies.Problem(doc, block) is { } problem || makingAudio)
        {
            Say(AudioCopies.Problem(doc, block) ?? "Another sound is being converted.");
            return null;
        }

        makingAudio = true;
        string text = editor.Text;
        string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ample-audio-" + Guid.NewGuid().ToString("N"));
        try
        {
            Say($"Building {block}…");
            (WaveSource? sound, string message) = await Task.Run(() => session.BuildBlockAsync(Path, text, block, CancellationToken.None));
            if (sound is null)
            {
                Say(message);
                return null;
            }

            int first = doc.Blocks.First(b => b.Name == block).Parts.Select(p => p.At).DefaultIfEmpty(1).Min();
            (string file, int bars) = await Task.Run(() =>
            {
                Directory.CreateDirectory(folder);
                string made = System.IO.Path.Combine(folder, ProjectTemplates.IdOf(block) + ".wav");
                using (Stream from = session.OpenBlockSound(sound, CancellationToken.None))
                using (FileStream to = new(made, FileMode.CreateNew, FileAccess.Write)) from.CopyTo(to);
                return (made, SongTime.BarsOf(doc.Project, SoundSeconds(made), first));
            });
            FileKindInfo kind = FileKinds.KindOf(file, false)!;
            (string? project, string? refused) = await FilePickerCopy.CopyAsync(
                new Ample.Audio.IO.PhysicalFileSystem(), session.ProjectRoot, file, kind, _ => CopyChoice.KeepBoth, DateTime.UtcNow);
            if (project is null)
            {
                Say(refused ?? $"The sound of {block} was not written.");
                return null;
            }

            if (!string.Equals(editor.Text, text, StringComparison.Ordinal))
            {
                Say($"The song changed while {block} was built. Its sound is in {project}.");
                return null;
            }

            SongEditResult? result = EditSong((t, c) => AudioCopies.Replace(t, c, block, project, bars), $"Converted {block} to audio.");
            if (result is not { Ok: true }) return null;
            Say(result.Summary ?? $"Converted {block} to audio.");
            return result.Selection?.Names?.FirstOrDefault();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException)
        {
            Say($"{block} was not converted: {ex.Message}");
            return null;
        }
        finally
        {
            makingAudio = false;
            try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
            catch (IOException) { }   // the temp folder of the system goes later
        }
    }

    /// <summary>Lets the block that made an audio copy play again.</summary>
    /// <param name="audio">The audio block.</param>
    internal void ConvertBack(string audio)
    {
        if (EditSong((t, c) => AudioCopies.Back(t, c, audio), $"{audio} is gone.") is { Ok: true, Summary: { } said }) Say(said);
    }

    /// <summary>The way to audio, or back, for the menu of a sound.</summary>
    /// <param name="menu">The menu.</param>
    /// <param name="block">The block that makes the sound.</param>
    /// <param name="free">Whether the song can be changed.</param>
    private void AddAudioItem(ItemsControl menu, string block, bool free)
    {
        if (Parsed is not { } doc) return;
        if (AudioCopies.SourceOf(doc, block) is { } source) AddTo(menu, $"Back to {source}", () => ConvertBack(block), free);

        // fire-and-forget-ok: what goes wrong is in the status line
        else if (AudioCopies.Problem(doc, block) is null) AddTo(menu, "Convert to audio", () => _ = ConvertToAudioAsync(block), free);
    }
}
