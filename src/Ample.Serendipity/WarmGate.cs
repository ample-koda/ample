namespace Ample.Serendipity;

/// <summary>
/// Says whether the notes of a song are to be made on open: not again for the song and text that were asked last (a layout reset or a re-chosen tab
/// made them again and the "Notes: …" start message replaced the status line that had just been written).
/// </summary>
internal sealed class WarmGate
{
    private object? song;
    private string? text;

    /// <summary>Asks for a pass over a song; a repeat of the last asked song and text is refused.</summary>
    /// <param name="document">The song (by reference).</param>
    /// <param name="current">Its text now.</param>
    /// <returns>True when the pass is to start.</returns>
    public bool Ask(object document, string current)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(current);
        if (ReferenceEquals(song, document) && string.Equals(text, current, StringComparison.Ordinal)) return false;
        song = document;
        text = current;
        return true;
    }
}
