using Ample.Language;

namespace Ample.Serendipity;

/// <summary>The order of the lines of the Playlist: view data. The edits of a line itself are <see cref="LineEdits"/>.</summary>
public static class PlaylistLineEdits
{
    /// <summary>Moves a line one place up or down: writes the order of all lines (by the block each is named after) in the view block.</summary>
    /// <param name="text">The song text.</param>
    /// <param name="lines">The lines in the order they are shown.</param>
    /// <param name="lineId">The line.</param>
    /// <param name="up">True to move it up.</param>
    /// <returns>The new text, or why not.</returns>
    public static (string? Text, string? Error) MoveLine(string text, IReadOnlyList<PlaylistLine> lines, string lineId, bool up)
    {
        ArgumentNullException.ThrowIfNull(lines);
        List<PlaylistLine> list = [.. lines];
        int i = list.FindIndex(l => l.Id == lineId), j = up ? i - 1 : i + 1;
        if (i < 0) return (null, "The line was not found.");
        if (j < 0 || j >= list.Count) return (null, up ? "It is the first line." : "It is the last line.");
        (list[i], list[j]) = (list[j], list[i]);
        if (list.Any(l => l.NameBlock.Length == 0)) return (null, "A line without a block cannot keep a place.");
        SongEditResult made = ViewEdits.LineOrder(text, [.. list.Select(l => l.NameBlock)]);
        return (made.Text, made.Error);
    }
}
