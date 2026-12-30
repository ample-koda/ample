using System.Windows;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>The drum voice editor of the native Studio (NT9 d): opening it, and Extract and Embed of the <c>.ampledrum</c> file, one undo step each.</summary>
public sealed partial class SongDocument
{
    /// <summary>Opens the drum voice editor of a drum-voice block.</summary>
    /// <param name="block">The block.</param>
    public void OpenDrumVoiceEditor(string block) => OpenEditor("drum-voice\n" + block, () => new DrumVoiceWindow(this, block) { Owner = Window.GetWindow(this) });

    /// <summary>Adds a mode or a metal section to a voice of a drum-voice block.</summary>
    /// <param name="block">The block.</param>
    /// <param name="voice">The voice.</param>
    /// <param name="kind">mode or metal.</param>
    public void AddDrumVoiceSection(string block, string voice, string kind) =>
        ApplyEdit((doc, text) => DrumVoiceEditing.AddNested(doc, text, block, voice, kind), $"{block}: a new {kind} in {voice}");

    /// <summary>Takes a mode or metal section out of a voice of a drum-voice block.</summary>
    /// <param name="block">The block.</param>
    /// <param name="voice">The voice.</param>
    /// <param name="path">The path of the section.</param>
    public void RemoveDrumVoiceSection(string block, string voice, string path) =>
        ApplyEdit((doc, text) => DrumVoiceEditing.RemoveNested(doc, text, block, voice, path), $"{block}: {path} removed");

    // the card menu of a drum-voice block
    private IEnumerable<(string Header, string Gesture, Action Run)> DrumVoiceItems(GraphNode node)
    {
        if (Parsed?.Blocks.FirstOrDefault(b => b.Name == node.Name) is not { Type: "drum-voice" }) yield break;
        yield return ("Drum voice editor…", string.Empty, () => OpenDrumVoiceEditor(node.Name));
    }

    /// <summary>
    /// Writes the voices of a drum-voice block to a NEW .ampledrum file (<see cref="Ample.Audio.IO.NewProjectFile"/>: never an existing file, inside the project) and lets
    /// the block read it, in one step that can be undone.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <returns>The project path of the new file, or null when nothing was done.</returns>
    public string? ExtractDrumVoices(string block)
    {
        if (Refused("Extract the voices")) return null;
        string text = editor.Text;
        AmpleDocument model = Parsed is not null && checkedText == text ? Parsed : session.Parse(text);
        if (model.Blocks.FirstOrDefault(b => b.Name == block && b.Type == "drum-voice") is not { } node) return null;
        (string? song, string? file, string? why) = Extracted(model, text, node, DrumVoiceFile.DefaultPath(block));
        if (song is null || file is null) { StatusChanged?.Invoke(why ?? string.Empty); return null; }
        string? path = Ample.Audio.IO.NewProjectFile.Write(session.ProjectRoot, DrumVoiceFile.DefaultPath(block), file, DrumVoiceFile.IsPath, out string? error);
        if (path is null) { StatusChanged?.Invoke("The voices were not extracted: " + error); return null; }
        ApplyEdit(
            (doc, current) => doc.Blocks.FirstOrDefault(b => b.Name == block) is { } n
                ? Extracted(doc, current, n, path) is { Song: { } next } ? (next, null) : (null, "the voices changed meanwhile")
                : (null, $"{block} is gone."),
            $"{block}: the voices are in {path} now and the block reads that file");
        return path;
    }

    // the voices of a block to a file; a block on one line is written over several lines first, in the same step
    private static (string? Song, string? File, string? Error) Extracted(AmpleDocument doc, string text, BlockNode node, string path)
    {
        string? file = null;
        (string? Text, string? Error)? made = Edits.OnLines(doc, text, node.Name, (d, t) =>
        {
            (string? song, file, string? why) = DrumVoiceFile.Extract(t, d.Blocks.First(b => b.Name == node.Name), path);
            return (song, why);
        });
        return made is { } spread ? (spread.Text, file, spread.Error) : DrumVoiceFile.Extract(text, node, path);
    }

    /// <summary>Copies the voices of the block's .ampledrum file into the song in place of its file line (the file stays), in one step that can be undone.</summary>
    /// <param name="block">The block.</param>
    public void EmbedDrumVoices(string block)
    {
        string file = WrittenValue(block, "file");
        if (!DrumVoiceFile.IsPath(file) || ProjectFileAccess.ReadText(ProjectRoot, file) is not { } text || text.Length > DrumVoiceFile.MaxBytes)
        {
            StatusChanged?.Invoke($"{file} cannot be read, so it is not moved into the song.");
            return;
        }

        ApplyEdit(
            (doc, current) => doc.Blocks.FirstOrDefault(b => b.Name == block) is { } n
                ? Edits.OnLines(doc, current, block, (d, t) => DrumVoiceFile.Embed(t, d.Blocks.First(b => b.Name == block), text)) ?? DrumVoiceFile.Embed(current, n, text)
                : (null, $"{block} is gone."),
            $"{block}: the voices of {file} are in the song now ({file} is still there)");
    }
}
