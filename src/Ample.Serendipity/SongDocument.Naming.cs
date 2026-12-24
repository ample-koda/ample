namespace Ample.Serendipity;

/// <summary>What happens to a song that was made at once when it gets its name: its title follows, and the steps of Undo go along to the renamed file.</summary>
public sealed partial class SongDocument
{
    /// <summary>Gives the song another title on its composition line, when the line still has the one it was made with; one change that Undo takes back.</summary>
    /// <param name="made">The title it was made with.</param>
    /// <param name="title">The new title.</param>
    internal void Retitle(string made, string title)
    {
        string before = "composition \"" + made + "\"", text = editor.Text;
        if (made == title || title.Length == 0 || title.IndexOfAny(['"', '\\']) >= 0 || !text.StartsWith(before, StringComparison.Ordinal)) return;
        ApplyEdit((_, now) => (now.StartsWith(before, StringComparison.Ordinal) ? "composition \"" + title + "\"" + now[before.Length..] : now, null), "The song is called " + title + ".");
    }

    /// <summary>Takes over the steps of Undo and Redo of the document this file was open in before it was renamed (the text is the same).</summary>
    /// <param name="earlier">The document that was closed.</param>
    internal void TakeStepsOf(SongDocument earlier)
    {
        ArgumentNullException.ThrowIfNull(earlier);
        if (undo.Count > 0 || redo.Count > 0 || editor.Text != earlier.editor.Text) return;
        foreach (UndoStep step in earlier.undo.Reverse()) undo.Push(step);
        foreach (UndoStep step in earlier.redo.Reverse()) redo.Push(step);
    }
}
