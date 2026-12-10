namespace Ample.Serendipity;

/// <summary>The Roman numerals of the chords editor (plan/native-studio-gaps.md I3, the twin of <c>roman</c> in <c>web/lib/melody-model.mjs</c>).</summary>
public static partial class MelodyText
{
    private static readonly string[] MajorNumerals = ["I", "bII", "II", "bIII", "III", "IV", "#IV", "V", "bVI", "VI", "bVII", "VII"];
    private static readonly string[] MinorNumerals = ["i", "bII", "ii", "III", "iv", "iv", "bV", "v", "VI", "VI", "VII", "vii"];

    /// <summary>The Roman numeral of a chord in a key (a root pitch class, minor or major): i, V, VI…; empty for a word that is not understood.</summary>
    /// <param name="chord">The chord.</param>
    /// <param name="keyRoot">The pitch class of the key (0 is C).</param>
    /// <param name="minor">Whether the key is minor.</param>
    public static string Roman(ChordWord chord, int keyRoot, bool minor)
    {
        ArgumentNullException.ThrowIfNull(chord);
        if (chord.Raw is not null) return string.Empty;
        int steps = (((PitchClass(chord.Root) - keyRoot) % 12) + 12) % 12;
        string r = (minor ? MinorNumerals : MajorNumerals)[steps];
        string q = chord.Quality ?? string.Empty;
        bool minorChord = q.StartsWith('m') && !q.StartsWith("maj", StringComparison.Ordinal);
        if (minorChord) r = r.ToLowerInvariant();
        else if (q.Length == 0 || q == "7" || q.StartsWith("maj", StringComparison.Ordinal) || q == "sus4") r = r.ToUpperInvariant();
        return r + (q == "7" ? "7" : q.StartsWith("maj7", StringComparison.Ordinal) ? "maj7" : string.Empty);
    }

    /// <summary>The key the numerals are read in: the song's key when it names one (C, Am, F# minor), else the first chord; and whether it is minor.</summary>
    /// <param name="songKey">The key of the song, or null.</param>
    /// <param name="first">The first chord, or null.</param>
    public static (int Root, bool Minor) KeyOf(string? songKey, ChordWord? first)
    {
        string k = (songKey ?? string.Empty).Trim();
        if (k.Length > 0 && k[0] is >= 'A' and <= 'G' or >= 'a' and <= 'g')
        {
            string root = k.Length > 1 && k[1] is '#' or 'b' ? k[..2] : k[..1];
            string rest = k[root.Length..].Trim();
            bool m = rest.StartsWith('m') && !rest.StartsWith("maj", StringComparison.OrdinalIgnoreCase);
            return (PitchClass(char.ToUpperInvariant(root[0]) + root[1..]), m);
        }

        if (first is { Raw: null } f) return (PitchClass(f.Root), (f.Quality ?? string.Empty).StartsWith('m') && !(f.Quality ?? string.Empty).StartsWith("maj", StringComparison.Ordinal));
        return (0, false);
    }
}
