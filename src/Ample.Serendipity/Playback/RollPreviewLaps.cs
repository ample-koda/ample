using System.Globalization;

namespace Ample.Serendipity.Playback;

/// <summary>
/// The laps of the roll's Play: which sound the next lap plays. Each render of an edit gets its own number, and only the newest one may land,
/// so a slow render of an older edit never replaces a newer sound. A landed sound waits for the lap line and comes with its own length.
/// </summary>
public sealed class RollPreviewLaps
{
    private long render;

    /// <summary>Gets the key of the sound that plays or is being made.</summary>
    public string Key { get; private set; } = string.Empty;

    /// <summary>Gets the sound for the next lap, when one landed.</summary>
    public RollPreviewSound? Next { get; private set; }

    /// <summary>The key of a preview: the notes, the length of the clip and the song the sound is made from (tempo, instrument values).</summary>
    /// <param name="notes">The notes of the roll.</param>
    /// <param name="songText">The text of the song.</param>
    /// <param name="beatsPerBar">The beats in a bar.</param>
    /// <param name="lengthBeats">The length of the clip in beats.</param>
    /// <returns>The key.</returns>
    public static string KeyOf(IReadOnlyList<ToolNote> notes, string songText, double beatsPerBar, double lengthBeats)
    {
        ArgumentNullException.ThrowIfNull(notes);
        ArgumentNullException.ThrowIfNull(songText);
        string list = string.Join(' ', notes.Select(n => string.Create(CultureInfo.InvariantCulture, $"{n.Start}:{n.Length}:{n.Pitch}:{n.Velocity}")));
        return string.Create(CultureInfo.InvariantCulture, $"{beatsPerBar}|{lengthBeats}|{list}|{songText}");
    }

    /// <summary>A new Play starts with the sound of this key.</summary>
    /// <param name="key">The key.</param>
    public void Started(string key)
    {
        render++;
        Key = key;
        Next = null;
    }

    /// <summary>A lap ends with this key: the number of a new render when the key changed, or null.</summary>
    /// <param name="key">The key of the roll and song now.</param>
    /// <returns>The number the render lands with, or null when nothing changed.</returns>
    public long? Changed(string key)
    {
        if (key == Key) return null;
        Key = key;
        Next = null;
        return ++render;
    }

    /// <summary>A render landed: kept for the next lap only when it is the newest.</summary>
    /// <param name="number">The number <see cref="Changed"/> gave.</param>
    /// <param name="sound">The sound.</param>
    /// <returns>Whether it was kept.</returns>
    public bool Landed(long number, RollPreviewSound sound)
    {
        if (number != render) return false;
        Next = sound;
        return true;
    }

    /// <summary>Whether a failed render is the newest one (an older failure says nothing).</summary>
    /// <param name="number">The number <see cref="Changed"/> gave.</param>
    /// <returns>Whether it is the newest.</returns>
    public bool IsNewest(long number) => number == render;

    /// <summary>The lap line: takes the sound that landed, or null to play the same one again.</summary>
    /// <returns>The sound, or null.</returns>
    public RollPreviewSound? TakeNext()
    {
        RollPreviewSound? next = Next;
        Next = null;
        return next;
    }

    /// <summary>Play stops: no render that is still on its way may land.</summary>
    public void Stopped()
    {
        render++;
        Key = string.Empty;
        Next = null;
    }
}

/// <summary>A rendered lap of the roll's Play.</summary>
/// <param name="Wav">The sound.</param>
/// <param name="Seconds">The length of a lap.</param>
/// <param name="BarSeconds">The length of a bar.</param>
/// <param name="Map">The song line from the bar where the clip starts, when the tempo or the meter changes; null when a bar is always as long.</param>
public sealed record RollPreviewSound(byte[] Wav, double Seconds, double BarSeconds, Ample.Language.ProjectInfo? Map = null);
