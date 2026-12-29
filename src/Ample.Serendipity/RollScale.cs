using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The scale of a clip (<c>scale a:minor</c>, issue 70): help for the eye in the piano roll. It never moves or stops a note. The names and tones are those of the language
/// (<see cref="NoteTheory"/>, spec/scales.json; the web's <c>parseScale</c>), and the names of the keyboard on the screen are put beside them here and nowhere else.
/// </summary>
/// <param name="Root">The root, 0 for C.</param>
/// <param name="Id">The id of the scale in the song text (<c>pentatonic-minor</c>).</param>
public sealed record RollScale(int Root, string Id)
{
    /// <summary>The value for a clip without a scale.</summary>
    public const string None = "none";

    private static readonly string[] RootNames = ["c", "c#", "d", "d#", "e", "f", "f#", "g", "g#", "a", "a#", "b"];

    private static readonly Dictionary<string, int> Flats = new(StringComparer.Ordinal) { ["db"] = 1, ["eb"] = 3, ["gb"] = 6, ["ab"] = 8, ["bb"] = 10 };

    // the names the keyboard on the screen has for a scale, where they differ from the text of a song
    private static readonly Dictionary<string, string> KeyboardNames = new(StringComparer.Ordinal)
    {
        ["harmonic-minor"] = "harmonic minor",
        ["pentatonic-major"] = "pentatonic",
        ["pentatonic-minor"] = "minor pentatonic",
    };

    /// <summary>Gets the ids of the scales, in the order of the language.</summary>
    public static IReadOnlyList<string> Ids { get; } = [.. NoteTheory.Scales.Keys];

    /// <summary>Gets the roots as the song text has them.</summary>
    public static IReadOnlyList<string> Roots => RootNames;

    /// <summary>Gets the value for the song text (<c>a:minor</c>).</summary>
    public string Text => RootNames[Root] + ":" + Id;

    /// <summary>Gets the name a person reads ("A minor").</summary>
    public string Name => RootNames[Root].ToUpperInvariant() + " " + Id.Replace('-', ' ');

    /// <summary>Gets the name the keyboard on the screen has for the scale (<see cref="VirtualKeys.Scales"/>), or null when it does not have it.</summary>
    public string? KeyboardName
    {
        get
        {
            string name = KeyboardNames.GetValueOrDefault(Id, Id);
            return VirtualKeys.Scales.Any(s => s.Name == name) ? name : null;
        }
    }

    /// <summary>Reads the value of <c>scale</c>; null for none, an empty value or one that is no scale.</summary>
    /// <param name="text">The value, with or without quotes.</param>
    /// <returns>The scale.</returns>
    public static RollScale? Parse(string? text)
    {
        string[] parts = Comments.WithoutTrailing(text ?? string.Empty).Trim().Trim('"').ToLowerInvariant().Split(':', StringSplitOptions.TrimEntries);
        if (parts.Length != 2 || !NoteTheory.Scales.ContainsKey(parts[1])) return null;
        int root = Flats.TryGetValue(parts[0], out int flat) ? flat : Array.IndexOf(RootNames, parts[0]);
        return root < 0 ? null : new RollScale(root, parts[1]);
    }

    /// <summary>The scale of a song: that of the chosen clip, else the one that every clip with a scale has. Null when there is none, or when the clips differ.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="chosen">The chosen block, or null.</param>
    /// <returns>The scale.</returns>
    public static RollScale? OfSong(AmpleDocument? doc, string? chosen)
    {
        RollScale? only = null;
        bool differ = false;
        foreach (BlockNode clip in doc?.Blocks.Where(b => b.Type == "midi-clip") ?? [])
        {
            if (Parse(clip.Parameters.LastOrDefault(p => p.Name == "scale")?.Value) is not { } scale) continue;
            if (clip.Name == chosen) return scale;
            differ |= only is not null && only != scale;
            only = scale;
        }

        return differ ? null : only;
    }

    /// <summary>Whether a pitch is a tone of the scale.</summary>
    /// <param name="pitch">The MIDI pitch.</param>
    /// <returns>True for a tone.</returns>
    public bool Has(int pitch) => NoteTheory.Scales[Id].Contains(((pitch - Root) % 12 + 12) % 12);

    /// <summary>The tone of the scale nearest to a pitch; the lower one when two are as near.</summary>
    /// <param name="pitch">The MIDI pitch.</param>
    /// <returns>The tone.</returns>
    public int Nearest(int pitch)
    {
        for (int by = 0; by < 12; by++)
        {
            if (pitch - by >= 0 && Has(pitch - by)) return pitch - by;
            if (pitch + by <= 127 && Has(pitch + by)) return pitch + by;
        }

        return pitch;
    }

    /// <summary>Whether a pitch is the root.</summary>
    /// <param name="pitch">The MIDI pitch.</param>
    /// <returns>True for the root.</returns>
    public bool IsRoot(int pitch) => ((pitch % 12) + 12) % 12 == Root;
}
