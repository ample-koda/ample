using System.Text.RegularExpressions;

namespace Ample.Serendipity;

/// <summary>A chord progression as new notes for the piano roll: roman numerals in a key, one chord after the other.</summary>
public static partial class RollTools
{
    private static readonly string[] Degrees = ["i", "ii", "iii", "iv", "v", "vi", "vii"];
    private static readonly int[] MajorTones = [0, 2, 4, 5, 7, 9, 11];
    private static readonly int[] MinorTones = [0, 2, 3, 5, 7, 8, 10];

    /// <summary>Gets the progressions of the list: the numerals, and whether they are in a minor key.</summary>
    public static IReadOnlyList<(string Numerals, bool Minor)> Progressions { get; } =
    [
        ("I - V - vi - IV", false), ("I - vi - IV - V", false), ("vi - IV - I - V", false), ("I - IV - V - IV", false), ("ii7 - V7 - Imaj7 - Imaj7", false),
        ("I - iii - IV - V", false), ("I - V - vi - iii - IV - I - IV - V", false), ("I7 - I7 - I7 - I7 - IV7 - IV7 - I7 - I7 - V7 - IV7 - I7 - V7", false),
        ("i - VI - III - VII", true), ("i - VII - VI - VII", true), ("i - iv - VI - V", true), ("i - VI - iv - V", true), ("i7 - iv7 - VII7 - IIImaj7", true),
        ("i - i - VI - VII", true),
    ];

    /// <summary>The pitches of the chords of a progression, each with its root at the bottom.</summary>
    /// <param name="numerals">Roman numerals with - between them: lower case is minor; b or # before it, and 7, maj7, 9 or dim after it.</param>
    /// <param name="key">The root of the key as a pitch (60: C4).</param>
    /// <param name="minor">Whether the degrees are those of the minor scale.</param>
    /// <returns>The chords, or null when a word is no numeral.</returns>
    public static IReadOnlyList<IReadOnlyList<int>>? ProgressionChords(string numerals, int key, bool minor)
    {
        ArgumentNullException.ThrowIfNull(numerals);
        List<IReadOnlyList<int>> chords = [];
        foreach (string word in numerals.Split([' ', '-', ','], StringSplitOptions.RemoveEmptyEntries))
        {
            Match read = Numeral().Match(word);
            if (!read.Success) return null;
            string roman = read.Groups[2].Value, kind = read.Groups[3].Value;
            bool low = char.IsLower(roman[0]);
            int degree = Array.IndexOf(Degrees, roman.ToLowerInvariant());
            // in a minor key the third, sixth and seventh are flat already: a b in front of them says the same
            int shift = read.Groups[1].Value switch { "b" when !(minor && degree is 2 or 5 or 6) => -1, "#" => 1, _ => 0 };
            string chord = kind switch
            {
                "7" => low ? "min7" : "dom7",
                "9" => low ? "min9" : "dom9",
                "maj7" => low ? "minMaj7" : "maj7",
                "dim" => "dim",
                _ => low ? "minor" : "major",
            };
            chords.Add(ChordPitches(key + (minor ? MinorTones : MajorTones)[degree] + shift, chord)!);
        }

        return chords.Count == 0 ? null : chords;
    }

    /// <summary>The notes of a progression.</summary>
    /// <param name="chords">The chords (<see cref="ProgressionChords"/>).</param>
    /// <param name="start">The first beat.</param>
    /// <param name="beats">How long each chord sounds.</param>
    /// <param name="close">Whether every chord takes the inversion that is nearest to the chord before it.</param>
    /// <param name="bass">Whether the root sounds an octave lower too.</param>
    /// <returns>The new notes.</returns>
    public static IReadOnlyList<ToolNote> Progression(IReadOnlyList<IReadOnlyList<int>> chords, double start, double beats, bool close = true, bool bass = false)
    {
        ArgumentNullException.ThrowIfNull(chords);
        List<ToolNote> notes = [];
        IReadOnlyList<int>? before = null;
        for (int i = 0; i < chords.Count; i++)
        {
            IReadOnlyList<int> chord = close && before is not null ? Nearest(chords[i], before) : chords[i];
            before = chord;
            if (bass) notes.Add(new ToolNote(start + (i * beats), beats, Math.Clamp(chords[i][0] - 12, 0, 127), 96));
            notes.AddRange(chord.Select(p => new ToolNote(start + (i * beats), beats, p, 96)));
        }

        return [.. notes.DistinctBy(n => (n.Start, n.Pitch))];
    }

    // the same tones, each chord note moved by octaves, so that the hands move the least from the chord before
    private static List<int> Nearest(IReadOnlyList<int> chord, IReadOnlyList<int> before)
    {
        List<int> now = [.. chord.Select(p => p - 12)], best = [.. chord];   // it begins an octave lower and goes up, one tone at a time
        double middle = before.Average(), least = double.MaxValue;
        for (int turn = 0; turn <= 2 * chord.Count; turn++)
        {
            double far = Math.Abs(now.Average() - middle);
            if (now[0] >= 0 && now[^1] <= 127 && far < least - 1e-9) (best, least) = (now, far);
            now = [.. now.Skip(1).Append(now[0] + 12).Order()];
        }

        return best;
    }

    [GeneratedRegex(@"^([b#]?)(VII|VI|IV|V|III|II|I|vii|vi|iv|v|iii|ii|i)(maj7|dim|7|9)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex Numeral();
}
