using Ample.Language;

namespace Ample.Serendipity.MidiLive;

/// <summary>A colour a person can give a pad: ones that look different on the device.</summary>
/// <param name="Id">The name in the settings.</param>
/// <param name="Name">The name that is shown.</param>
/// <param name="Rgb">The colour on a screen, 0xRRGGBB.</param>
/// <param name="Lit">The palette number of a Launchkey while the pad is hit (p15).</param>
/// <param name="Dim">The same colour two steps darker, at rest.</param>
public sealed record PadColour(string Id, string Name, uint Rgb, int Lit, int Dim)
{
    /// <summary>Gets the colours, in the order they are shown.</summary>
    public static IReadOnlyList<PadColour> All { get; } =
    [
        new("red", "Red", 0xE8505B, 5, 7), new("orange", "Orange", 0xF0923B, 9, 11), new("yellow", "Yellow", 0xE8D44D, 13, 15), new("lime", "Lime", 0xA8D84A, 17, 19),
        new("green", "Green", 0x4FC76A, 21, 23), new("turquoise", "Turquoise", 0x3FD0B4, 33, 35), new("cyan", "Cyan", 0x37C8E0, 37, 39), new("blue", "Blue", 0x5570F0, 45, 47),
        new("purple", "Purple", 0xA069E0, 49, 51), new("magenta", "Magenta", 0xE060E0, 53, 55), new("pink", "Pink", 0xF070B0, 57, 59), new("white", "White", 0xE6E6E6, 3, 1),
    ];

    /// <summary>A colour by its name in the settings.</summary>
    /// <param name="id">The name, or null.</param>
    /// <returns>The colour, or null for no choice and for a name that is not known.</returns>
    public static PadColour? Of(string? id) => All.FirstOrDefault(c => c.Id == id);
}

/// <summary>How the pads look that are not simply the drum of General MIDI they play: a voice of a drum-voice block, a sound file of their own or a colour that was chosen. Pure.</summary>
public static class PadLooks
{
    /// <summary>The look of a pad.</summary>
    /// <param name="block">The drum block the pads play, or null.</param>
    /// <param name="drum">The note of the drum the pad was given.</param>
    /// <param name="colour">The colour that was chosen, or null.</param>
    /// <param name="isThere">Whether the file of a sound is there; null takes that it is.</param>
    /// <param name="voices">The looks of the voices of a drum-voice block, or null for another kit.</param>
    /// <returns>The look.</returns>
    public static DrumLook Of(BlockNode? block, int drum, PadColour? colour, Func<PadSound, bool>? isThere = null, VoiceLooks? voices = null)
    {
        DrumLook look = voices?.Of(drum) ?? DrumLook.Of(drum);
        PadSound? own = PadSoundEdits.Of(block).FirstOrDefault(s => s.Pitch == drum);
        if (own is not null && isThere?.Invoke(own) != false) look = look with { Cell = CellOf(own.Sample), Name = own.Sample };
        else if (own is not null || (block?.Type == "drums" && drum >= PadSoundEdits.First)) look = look with { Cell = "--", Name = KitPads.Missing };
        return colour is null ? look : look with { Rgb = colour.Rgb, Lit = colour.Lit, Dim = colour.Dim };
    }

    /// <summary>The looks of the pads of a kit that differ from those of their drums.</summary>
    /// <param name="block">The drum block, or null.</param>
    /// <param name="kit">The name the pads of the kit are kept under.</param>
    /// <param name="settings">The choices.</param>
    /// <param name="isThere">Whether the file of a sound is there; null takes that it is.</param>
    /// <param name="voices">The looks of the voices of a drum-voice block, or null for another kit: then every pad of the device has one.</param>
    /// <returns>The looks by the note of the pad.</returns>
    public static IReadOnlyDictionary<int, DrumLook> Of(BlockNode? block, string kit, MidiSettings settings, Func<PadSound, bool>? isThere = null, VoiceLooks? voices = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        IReadOnlyDictionary<int, int> given = settings.PadsOf(kit);
        IReadOnlyDictionary<int, PadColour> colours = settings.ColoursOf(kit);
        Dictionary<int, DrumLook> looks = [];
        IEnumerable<int> all = voices is null ? [] : Enumerable.Range(0, LaunchkeyProtocol.Pads).Select(LaunchkeyProtocol.DrumNote);
        foreach (int note in given.Keys.Union(colours.Keys).Union(all))
        {
            int drum = given.GetValueOrDefault(note, note);
            DrumLook look = Of(block, drum, colours.GetValueOrDefault(note), isThere, voices);
            if (look != DrumLook.Of(drum)) looks[note] = look;
        }

        return looks;
    }

    /// <summary>Two letters for a small cell: the first two of a name.</summary>
    /// <param name="sample">The name.</param>
    /// <returns>The letters.</returns>
    internal static string CellOf(string sample)
    {
        string letters = string.Concat((sample.StartsWith("pad-", StringComparison.Ordinal) ? sample[4..] : sample).Where(char.IsAsciiLetterOrDigit)).ToUpperInvariant();
        return letters.Length >= 2 ? letters[..2] : (letters + "-")[..Math.Min(2, letters.Length + 1)];
    }
}
