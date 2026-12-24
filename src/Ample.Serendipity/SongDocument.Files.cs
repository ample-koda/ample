using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The sequence files of a song, changed from the song (the channel rack, the Playlist): a change of a file is a step of the same Undo as the changes of the song, so the person has one row of
/// steps whatever file a step was written in. A file that is open in a tab is changed there; another one is written through the journal of the project.
/// </summary>
public sealed partial class SongDocument
{
    /// <summary>One step of Undo: a text of the song, or a change of a file.</summary>
    /// <param name="Text">The song, or null.</param>
    /// <param name="File">The change of a file, or null.</param>
    private sealed record UndoStep(string? Text, FileStep? File = null);

    /// <summary>A change of a file that the song reads.</summary>
    /// <param name="Path">The project path.</param>
    /// <param name="Before">The text before it.</param>
    /// <param name="After">The text after it.</param>
    private sealed record FileStep(string Path, string Before, string After);

    private readonly Dictionary<string, string> writing = new(StringComparer.OrdinalIgnoreCase);   // the text of a file whose write is on its way: the next change is made on it
    private Task writes = Task.CompletedTask;

    /// <summary>Gets or sets what gives the text of a file that is open in a tab of the window (by its full path), or null when it is not open.</summary>
    internal static Func<string, string?>? OpenText { get; set; }

    /// <summary>Gets or sets what puts a text in a file that is open in a tab, as one change there.</summary>
    internal static Action<string, string, string>? ReplaceOpenText { get; set; }

    /// <summary>Changes the sequence of a sequencer block, wherever it is: in the song, or in its file.</summary>
    /// <param name="block">The block.</param>
    /// <param name="edit">The edit of the sequence.</param>
    /// <param name="done">What the person did.</param>
    /// <returns>True when it was made.</returns>
    internal bool EditSequence(string block, Func<string, SongEditResult> edit, string done)
    {
        if (Refused(done)) return false;
        if (ModelNow().Blocks.FirstOrDefault(b => b.Name == block) is not { Type: "sequencer" } node) return false;
        string? file = PlaylistEditors.FileOf(node) is { Length: > 0 } named ? named : null;
        string? text = file is null ? KeptSequence(block) : ReadSequenceText(file);
        if (text is null)
        {
            Say(file is null ? $"{block} has no sequence yet." : $"{file} cannot be read, so nothing was changed.");
            return false;
        }

        SongEditResult made = edit(text);
        if (!made.Ok)
        {
            Say(made.Error!);
            return false;
        }

        if (made.Text == text) return true;
        if (file is null) return WriteKeptSequence(block, text, made.Text!, done);
        if (!PutFile(file, made.Text!, done)) return false;
        undo.Push(new UndoStep(null, new FileStep(file, text, made.Text!)));
        redo.Clear();
        typing = false;
        Say(done + $" {file} changed: every song that uses this file plays it.");
        FileOfSongChanged?.Invoke();
        return true;
    }

    /// <summary>Raised when a file that the song reads was changed from the song: the rack and the Playlist read it again.</summary>
    internal event Action? FileOfSongChanged;

    // a step of a file taken back (or made again); one that was changed in another place since is left as it is, and the step goes
    private bool StepFile(FileStep step, bool back)
    {
        (string now, string next) = back ? (step.After, step.Before) : (step.Before, step.After);
        if (ReadSequenceText(step.Path) != now)
        {
            Say($"{step.Path} was changed in another place since then, so that step is left out.");
            return false;
        }

        if (!PutFile(step.Path, next, back ? "Undone." : "Redone.")) return false;
        Say($"{(back ? "Took back" : "Made again")} the change of {step.Path}.");
        FileOfSongChanged?.Invoke();
        return true;
    }

    private bool PutFile(string relative, string text, string done)
    {
        (string? full, string? error) = PlaylistEditors.ResolveFile(new Ample.Audio.IO.PhysicalFileSystem(), session.ProjectRoot, relative);
        if (full is null)
        {
            Say(error ?? $"{relative} cannot be written.");
            return false;
        }

        if (OpenText?.Invoke(full) is not null && ReplaceOpenText is { } replace)
        {
            replace(full, text, done);   // the tab of the file has the change too, and saves it as it saves its own
            return true;
        }

        writing[full] = text;
        writes = WriteAfterAsync(writes, full, relative, text);
        return true;
    }

    private async Task WriteAfterAsync(Task before, string full, string relative, string text)
    {
        await before;   // never throws: what went wrong was said there
        try
        {
            await session.SaveFileAsync(full, text);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException or Ample.Core.Abstractions.AmpleException)
        {
            Say($"{relative} was not written: {ex.Message}");
        }
        finally
        {
            if (writing.TryGetValue(full, out string? last) && last == text) writing.Remove(full);   // a later change is still on its way
        }
    }

    /// <summary>The writes that are on their way (a build and a test wait for them).</summary>
    /// <returns>When they are done.</returns>
    internal Task FilesWritten() => writes;
}
