using System.IO;
using Ample.Audio.Live;
using Ample.Language;

namespace Ample.Serendipity.MidiLive;

/// <summary>A drum a pad can be given.</summary>
/// <param name="Name">The voice of the kit, or the General MIDI name.</param>
/// <param name="Pitch">The note that plays it.</param>
public sealed record KitVoice(string Name, int Pitch);

/// <summary>The drums the pads can be given: the voices of the drum block they play, by the names of the block, or those of General MIDI without one (LK3). Pure.</summary>
public static class KitPads
{
    // the usual note of each voice, in the order they are shown; a voice of a map of the block's own comes after them
    private static readonly int[] Usual = [36, 38, 42, 46, 39, 37, 45, 47, 50, 49, 51];

    /// <summary>Gets the families of drums, in the order they are shown.</summary>
    public static string[] Families { get; } = ["Kicks", "Snares", "Hats", "Toms", "Cymbals", "Percussion"];

    /// <summary>The family of a drum, by its General MIDI note.</summary>
    /// <param name="pitch">The note.</param>
    /// <returns>A name of <see cref="Families"/>.</returns>
    public static string FamilyOf(int pitch) => pitch switch
    {
        35 or 36 => "Kicks",
        >= 37 and <= 40 => "Snares",
        42 or 44 or 46 => "Hats",
        41 or 43 or 45 or 47 or 48 or 50 => "Toms",
        49 or 51 or 52 or 53 or 55 or 57 or 59 => "Cymbals",
        _ => "Percussion",
    };

    /// <summary>The colour of a drum, on the screen and on a device with coloured pads (<see cref="DrumLook"/>), 0xRRGGBB.</summary>
    /// <param name="pitch">The note that plays the drum; for a pad the drum it was given.</param>
    /// <returns>The colour.</returns>
    public static uint ColourOf(int pitch) => DrumLook.Of(pitch).Rgb;

    /// <summary>The drums of a kit.</summary>
    /// <param name="block">The drum block the pads play, or null for the General MIDI kit.</param>
    /// <param name="keys">The keys of a drum-voice block (<see cref="DrumKeys.OfBlock"/>), or null when its voices are not known.</param>
    /// <returns>The drums, each one once.</returns>
    public static IReadOnlyList<KitVoice> Of(BlockNode? block, DrumKeys? keys = null)
    {
        IEnumerable<KitVoice> files = PadSoundEdits.Of(block).Select(own => new KitVoice(NameOf(block, own.Pitch), own.Pitch));
        if (!HasVoices(block) || PadSoundEdits.IsOwnOnly(block)) return [.. GmDrums.Names.Select((name, i) => new KitVoice(name, GmDrums.First + i)), .. files];
        IReadOnlyDictionary<int, string> map = MapOf(block!);
        List<KitVoice> voices = [];
        foreach (int pitch in Usual.Concat(Enumerable.Range(0, 128)))
        {
            string? voice = keys is null ? DrumNoteMap.VoiceOf(pitch, map) : keys.Names[pitch];
            if (voice is not null && voices.All(v => v.Name != voice)) voices.Add(new KitVoice(voice, pitch));
        }

        if (keys is not null) voices = [.. voices.OrderBy(v => IndexIn(keys.Voices, v.Name))];   // as they are written, whichever keys they have

        // the sound files of the pads come after the voices of the kit; one with the name of a voice says that it is another one
        return [.. voices, .. files];
    }

    private static int IndexIn(IReadOnlyList<string> names, string name)
    {
        for (int i = 0; i < names.Count; i++) if (names[i] == name) return i;
        return names.Count;
    }

    /// <summary>The name of the drum a note plays on a kit.</summary>
    /// <param name="block">The drum block, or null for the General MIDI kit.</param>
    /// <param name="pitch">The note.</param>
    /// <param name="keys">The keys of a drum-voice block, or null when its voices are not known.</param>
    /// <returns>The name.</returns>
    public static string NameOf(BlockNode? block, int pitch, DrumKeys? keys = null)
    {
        if (keys is not null && block?.Type == "drum-voice") return keys.Names[pitch] ?? Missing;
        if (!HasVoices(block)) return GmDrums.NameOf(pitch);
        if (PadSoundEdits.Of(block).FirstOrDefault(s => s.Pitch == pitch) is not { } own)
        {
            if (block!.Type == "drums" && pitch >= PadSoundEdits.First) return Missing;
            return PadSoundEdits.IsOwnOnly(block) ? GmDrums.NameOf(pitch) : DrumNoteMap.VoiceOf(pitch, MapOf(block));
        }

        return Usual.Any(p => DrumNoteMap.Gm(p) == own.Sample) ? "own " + own.Sample : own.Sample;
    }

    /// <summary>What a pad is called whose sound file is not in the song or not on the disk: it is silent. So is a note whose voice the block does not have.</summary>
    public const string Missing = "missing";

    /// <summary>The name a pad map is kept under: the project, the song and the block, or an empty text for the General MIDI kit.</summary>
    /// <param name="projectRoot">The project folder, or null.</param>
    /// <param name="song">The song, or null for the name of an older version, which was for every song of the project.</param>
    /// <param name="block">The drum block, or null.</param>
    /// <returns>The key.</returns>
    public static string KeyOf(string? projectRoot, string? song, string? block)
    {
        if (block is null) return string.Empty;
        string root = projectRoot ?? string.Empty;
        return song is null ? root + "|" + block : root + "|" + Path.GetRelativePath(root.Length > 0 ? root : Path.GetPathRoot(song) ?? ".", song).Replace('\\', '/') + "|" + block;
    }

    /// <summary>The name an older version kept the pads of a kit under.</summary>
    /// <param name="key">The name of now.</param>
    /// <returns>The older one, or null when there was none.</returns>
    public static string? OlderKey(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        int last = key.LastIndexOf('|'), before = last > 0 ? key.LastIndexOf('|', last - 1) : -1;
        return before < 0 ? null : key[..before] + key[last..];
    }

    /// <summary>What tells whether the voices of a kit or their keys changed: a panel that shows them is drawn again when this is another text.</summary>
    /// <param name="keys">The keys of a drum-voice block, or null for another kit.</param>
    /// <returns>The voices and the voice of each key.</returns>
    public static string StampOf(DrumKeys? keys) => keys is null ? string.Empty : string.Join(' ', keys.Voices) + "\n" + string.Join(' ', keys.Names.Select(n => n ?? "-"));

    // a SoundFont on the drum channel is a block without voices of its own
    internal static bool HasVoices(BlockNode? block) => block is not null && block.Type is "drums" or "drum-voice";

    // the map of a drums block names files, not notes (as LiveKit reads it)
    private static IReadOnlyDictionary<int, string> MapOf(BlockNode block)
    {
        string? text = block.Type == "drum-voice" ? block.Parameters.LastOrDefault(p => p.Name == "map")?.Value : null;
        return DrumNoteMap.TryParse(text, out IReadOnlyDictionary<int, string> map, out _) ? map : new Dictionary<int, string>();
    }
}
