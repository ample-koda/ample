namespace Ample.Serendipity;

/// <summary>
/// The text that the loaded sound of a song was made from. Play on after a pause, or after the end of the song, asks it: a sound of another text is not played again.
/// The texts are compared once for each revision, not at every look.
/// </summary>
public sealed class LoadedSound
{
    private string? madeFrom;
    private long looked = -1;
    private bool same;

    /// <summary>A sound was loaded.</summary>
    /// <param name="text">The text it was made from.</param>
    public void Made(string text)
    {
        madeFrom = text;
        looked = -1;
    }

    /// <summary>The sound is not the newest any more, whatever the text says: the song was built again, or a file it reads changed.</summary>
    public void Outdate()
    {
        madeFrom = null;
        looked = -1;
    }

    /// <summary>Whether the sound is that of the song as it is now.</summary>
    /// <param name="revision">The revision of the song: it changes with every change of the text.</param>
    /// <param name="text">Gives the text of the song.</param>
    /// <returns>True when it is; an undo back to the text of the sound counts.</returns>
    public bool IsNow(long revision, Func<string> text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (madeFrom is null) return false;
        if (looked == revision) return same;
        looked = revision;
        same = string.Equals(madeFrom, text(), StringComparison.Ordinal);
        return same;
    }
}
