using System.Globalization;

namespace Ample.Serendipity;

/// <summary>A pattern of an arpeggio.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Steps">Its steps (<see cref="RollTools.ArpSteps"/>), or a mode of <see cref="RollTools.Arpeggiate"/>.</param>
public sealed record ArpPreset(string Name, string Steps);

/// <summary>Arpeggios from a pattern of steps.</summary>
public static partial class RollTools
{
    private const double SameStart = 1 / 32.0;

    /// <summary>Gets the patterns to choose from.</summary>
    public static IReadOnlyList<ArpPreset> ArpPresets { get; } =
    [
        new("Up", "up"),
        new("Down", "down"),
        new("Up and down", "updown"),
        new("Random", "random"),
        new("Up two octaves", "1 2 3 4 5 6"),
        new("Broken", "1 3 2 3"),
        new("Octaves", "1 1' 2 2' 3 3'"),
        new("Bass and top", "1, 3 2 3 1 3 2 3"),
        new("Rolling", "1! 2 3 1! 2 3 1! 2"),
        new("Off the beat", ". 1 . 2 . 3 . 2"),
        new("Stabs", "*! . . * . . * ."),
        new("Gate", "* * . * * . * ."),
        new("Bass and chord", "1, . * . 1, . * *"),
    ];

    /// <summary>
    /// Reads the steps of a pattern, with a space between them: <c>1</c> is the lowest note of the chord, a number past the last one goes on an octave higher,
    /// <c>*</c> the whole chord, <c>.</c> a rest and <c>_</c> holds the step before. After a note or a chord <c>'</c> is an octave up, <c>,</c> an octave down
    /// and <c>!</c> an accent.
    /// </summary>
    /// <param name="pattern">The pattern.</param>
    /// <returns>The steps (tone 0 is the chord, -1 a rest, -2 a hold), or null when it cannot be read or has nothing to play.</returns>
    public static IReadOnlyList<(int Tone, int Octave, bool Accent)>? ArpSteps(string pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        List<(int Tone, int Octave, bool Accent)> steps = [];
        foreach (string word in pattern.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string head = word.TrimEnd('\'', ',', '!');
            string marks = word[head.Length..];
            int tone;
            if (head is "." or "_")
            {
                if (marks.Length > 0) return null;
                tone = head == "." ? -1 : -2;
            }
            else if (head == "*") tone = 0;
            else if (!int.TryParse(head, NumberStyles.None, CultureInfo.InvariantCulture, out tone) || tone is < 1 or > 32) return null;
            steps.Add((tone, marks.Count(c => c == '\'') - marks.Count(c => c == ','), marks.Contains('!', StringComparison.Ordinal)));
        }

        return steps.Any(s => s.Tone >= 0) ? steps : null;
    }

    /// <summary>The chords of a selection: notes that begin together.</summary>
    /// <param name="notes">The notes.</param>
    /// <returns>The chords, the first one first.</returns>
    public static IReadOnlyList<IReadOnlyList<ToolNote>> ChordsOf(IReadOnlyList<ToolNote> notes)
    {
        ArgumentNullException.ThrowIfNull(notes);
        List<List<ToolNote>> chords = [];
        foreach (ToolNote note in notes.OrderBy(n => n.Start).ThenBy(n => n.Pitch))
        {
            if (chords.Count > 0 && note.Start - chords[^1][0].Start < SameStart) chords[^1].Add(note);
            else chords.Add([note]);
        }

        return chords;
    }

    /// <summary>Plays each chord of a selection with a pattern that begins again at every chord.</summary>
    /// <param name="notes">The notes of the chords.</param>
    /// <param name="pattern">A mode of <see cref="Arpeggiate"/>, or steps (<see cref="ArpSteps"/>).</param>
    /// <param name="rate">The step in beats.</param>
    /// <param name="gatePercent">The length of a note as a part of its step.</param>
    /// <param name="octaves">The octaves a mode climbs (1-4); a pattern of steps names its own.</param>
    /// <param name="seed">The seed of the random mode.</param>
    /// <returns>The new notes, or null when the pattern cannot be read.</returns>
    public static IReadOnlyList<ToolNote>? ArpeggiateChords(
        IReadOnlyList<ToolNote> notes, string pattern, double rate, int gatePercent = 80, int octaves = 1, int seed = 1)
    {
        IReadOnlyList<(int Tone, int Octave, bool Accent)>? steps = pattern is "up" or "down" or "updown" or "random" ? [] : ArpSteps(pattern);
        if (steps is null) return null;
        IReadOnlyList<IReadOnlyList<ToolNote>> chords = ChordsOf(notes);
        return [.. chords.SelectMany((c, i) => steps.Count == 0 ? Arpeggiate(c, pattern, rate, gatePercent, octaves, seed + (i * 101)) : Stepped(c, steps, rate, gatePercent))];
    }

    private static List<ToolNote> Stepped(IReadOnlyList<ToolNote> chord, IReadOnlyList<(int Tone, int Octave, bool Accent)> steps, double rate, int gatePercent)
    {
        double start = chord.Min(n => n.Start), total = chord.Max(n => n.Start + n.Length) - start;
        int count = Math.Max(1, (int)Math.Floor((total / rate) + 1e-9));
        int[] pitches = [.. chord.Select(n => n.Pitch).Distinct().Order()];
        int velocity = (int)Math.Round(chord.Average(n => n.Velocity), MidpointRounding.AwayFromZero);
        double gate = rate * Math.Clamp(gatePercent, 1, 100) / 100.0;
        List<ToolNote> made = [];
        int last = 0;   // how many notes the step before made: a hold makes those longer
        for (int i = 0; i < count; i++)
        {
            (int tone, int octave, bool accent) = steps[i % steps.Count];
            if (tone == -2)
            {
                for (int n = made.Count - last; n < made.Count; n++) made[n] = made[n] with { Length = made[n].Length + rate };
                continue;
            }

            last = 0;
            if (tone == -1) continue;
            IEnumerable<int> sounding = tone == 0 ? pitches : [pitches[(tone - 1) % pitches.Length] + (12 * ((tone - 1) / pitches.Length))];
            foreach (int pitch in sounding.Select(p => p + (12 * octave)).Where(p => p is >= 0 and <= 127))
            {
                made.Add(new ToolNote(start + (i * rate), gate, pitch, Math.Clamp(accent ? velocity + 20 : velocity, 1, 127)));
                last++;
            }
        }

        return made;
    }
}
