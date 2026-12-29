namespace Ample.Serendipity.MidiLive;

/// <summary>An instrument that knows which sound it plays now.</summary>
internal interface ILiveSounding
{
    /// <summary>Gets the sound, or null. Read on the thread of a note: no lock, nothing is made.</summary>
    LiveSound? Sounding { get; }
}

/// <summary>What a part of a take sounded with, from its first note on.</summary>
/// <param name="Block">The block of the song that sounded, or null for a sound of the keyboard.</param>
/// <param name="Name">What a person calls it.</param>
/// <param name="Font">The SoundFont sound, for the own sound and for a block that plays one; else null.</param>
internal sealed record TakenSound(string? Block, string Name, Ample.Audio.Live.LiveSoundFontChoice? Font)
{
    /// <summary>Gets the sound set the block was played from, or null: then it is a block of the song the take was played in.</summary>
    public SoundSet? Set { get; init; }

    /// <summary>Gets the full path of the song of the sound set, which is kept with the take; after a restart it is all that is known of the set.</summary>
    public string? SetPath { get; init; }

    /// <summary>Gets the song of the sound set, whether the set is still open or only its path was kept; null for a block of the song of the take.</summary>
    public string? SetSong => Set?.Path ?? SetPath;

    /// <summary>Gets what tells this sound from another one.</summary>
    public string Key => Block is not null ? (SetSong is { } from ? "set " + from + " block " + Block : "block " + Block)
        : Font is null ? Name : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"font {Font.File} {Font.Bank} {Font.Program} {Font.Drum}");

    /// <summary>What a live sound is in a take.</summary>
    /// <param name="sound">The sound, or null when it is not known.</param>
    /// <returns>The sound of the part.</returns>
    public static TakenSound? Of(LiveSound? sound) => sound is null ? null : new TakenSound(sound.Block?.Name, sound.Name, sound.Font)
    {
        Set = sound.Block is null ? null : sound.Set,
        SetPath = sound.Block is null ? null : sound.Set?.Path,
    };
}
