namespace Ample.Serendipity;

/// <summary>A note of a roll tool in beats from the start of the clip (0 is the first beat of bar 1).</summary>
/// <param name="Start">The start in beats.</param>
/// <param name="Length">The length in beats.</param>
/// <param name="Pitch">The MIDI pitch.</param>
/// <param name="Velocity">The velocity (1-127).</param>
/// <param name="Extra">The fields after the velocity as written (":channel:bank:program" of a note from a MIDI file), or empty.</param>
public sealed record ToolNote(double Start, double Length, int Pitch, int Velocity, string Extra = "");

/// <summary>One chord of the chord stamp.</summary>
/// <param name="Id">The id (as in spec/chords.json and web/lib/chords.mjs).</param>
/// <param name="Name">The name.</param>
/// <param name="Category">The group it is listed in.</param>
/// <param name="Intervals">The semitones above the root.</param>
public sealed record ChordShape(string Id, string Name, string Category, IReadOnlyList<int> Intervals);

/// <summary>How a stamped chord is voiced.</summary>
/// <param name="Inversion">How many of the lowest notes move up an octave.</param>
/// <param name="Spread">Raise every second tone an octave.</param>
/// <param name="Drop2">Lower the second highest tone an octave.</param>
/// <param name="OctaveDouble">Add the root an octave up.</param>
/// <param name="BassNote">A bass note under the chord, or null.</param>
public sealed record ChordVoicing(int Inversion = 0, bool Spread = false, bool Drop2 = false, bool OctaveDouble = false, int? BassNote = null);

/// <summary>
/// The generators of the AMPLE Jam roll, ported from web/lib/roll-tools.mjs (arpeggiate), web/lib/riff.mjs (riff machine) and web/lib/chords.mjs (chord stamp), in beats instead of ticks.
/// They only make new notes; the roll writes them as one edit.
/// </summary>
public static partial class RollTools
{
    /// <summary>Gets the chords of the stamp, in the order of the web.</summary>
    public static IReadOnlyList<ChordShape> Chords { get; } =
    [
        new("major", "Major", "triads", [0, 4, 7]), new("minor", "Minor", "triads", [0, 3, 7]), new("dim", "Diminished", "triads", [0, 3, 6]),
        new("aug", "Augmented", "triads", [0, 4, 8]), new("sus2", "Sus2", "suspended", [0, 2, 7]), new("sus4", "Sus4", "suspended", [0, 5, 7]),
        new("7sus4", "7sus4", "suspended", [0, 5, 7, 10]), new("9sus4", "9sus4", "suspended", [0, 5, 7, 10, 14]), new("maj7", "Major 7th", "sevenths", [0, 4, 7, 11]),
        new("min7", "Minor 7th", "sevenths", [0, 3, 7, 10]), new("dom7", "Dominant 7th", "sevenths", [0, 4, 7, 10]),
        new("min7b5", "Half-diminished 7th", "sevenths", [0, 3, 6, 10]), new("dim7", "Diminished 7th", "sevenths", [0, 3, 6, 9]),
        new("minMaj7", "Minor-major 7th", "sevenths", [0, 3, 7, 11]), new("augMaj7", "Augmented major 7th", "sevenths", [0, 4, 8, 11]),
        new("aug7", "Augmented 7th", "sevenths", [0, 4, 8, 10]), new("maj9", "Major 9th", "ninths", [0, 4, 7, 11, 14]), new("min9", "Minor 9th", "ninths", [0, 3, 7, 10, 14]),
        new("dom9", "Dominant 9th", "ninths", [0, 4, 7, 10, 14]), new("dom7b9", "7b9", "altered", [0, 4, 7, 10, 13]), new("dom7s9", "7#9", "altered", [0, 4, 7, 10, 15]),
        new("add9", "Add9", "ninths", [0, 4, 7, 14]), new("minAdd9", "Minor add9", "ninths", [0, 3, 7, 14]), new("6by9", "6/9", "ninths", [0, 4, 7, 9, 14]),
        new("maj11", "Major 11th", "elevenths", [0, 4, 7, 11, 14, 17]), new("min11", "Minor 11th", "elevenths", [0, 3, 7, 10, 14, 17]),
        new("dom11", "Dominant 11th", "elevenths", [0, 4, 7, 10, 14, 17]), new("dom7s11", "7#11", "altered", [0, 4, 7, 10, 18]),
        new("add11", "Add11", "elevenths", [0, 4, 7, 17]), new("maj13", "Major 13th", "thirteenths", [0, 4, 7, 11, 14, 21]),
        new("min13", "Minor 13th", "thirteenths", [0, 3, 7, 10, 14, 21]), new("dom13", "Dominant 13th", "thirteenths", [0, 4, 7, 10, 14, 21]),
        new("dom7b13", "7b13", "altered", [0, 4, 7, 10, 20]), new("maj6", "Major 6th", "sixths", [0, 4, 7, 9]), new("min6", "Minor 6th", "sixths", [0, 3, 7, 9]),
        new("dom7alt", "7alt (b9#9b13)", "jazz", [0, 4, 10, 13, 15, 20]), new("maj7s11", "maj7#11", "jazz", [0, 4, 7, 11, 18]), new("min7s5", "min7#5", "jazz", [0, 3, 8, 10]),
        new("min6by9", "min6/9", "jazz", [0, 3, 7, 9, 14]), new("dom7b5", "7b5", "altered", [0, 4, 6, 10]), new("dom7s5", "7#5", "altered", [0, 4, 8, 10]),
        new("power5", "Power chord (5)", "power", [0, 7]), new("power5oct", "Power chord + octave", "power", [0, 7, 12]),
        new("cluster3", "Cluster (minor 2nds)", "cluster", [0, 1, 2]), new("cluster4", "Cluster (4 notes)", "cluster", [0, 1, 2, 3]),
        new("quartal3", "Quartal (fourths)", "cluster", [0, 5, 10]), new("quartal4", "Quartal (4 notes)", "cluster", [0, 5, 10, 15]),
    ];

    /// <summary>The pitches of a chord on a root (0-127, ascending, each once), or null for an unknown chord.</summary>
    /// <param name="root">The root pitch.</param>
    /// <param name="chordId">The chord.</param>
    /// <param name="voicing">The voicing.</param>
    /// <returns>The pitches.</returns>
    public static IReadOnlyList<int>? ChordPitches(int root, string chordId, ChordVoicing? voicing = null)
    {
        ChordShape? chord = Chords.FirstOrDefault(c => c.Id == chordId);
        if (chord is null) return null;
        ChordVoicing v = voicing ?? new ChordVoicing();
        List<int> pitches = [.. chord.Intervals.Select(i => root + i)];
        for (int i = 0; i < v.Inversion && pitches.Count > 1; i++)
        {
            int lowest = pitches[0];
            pitches.RemoveAt(0);
            pitches.Add(lowest + 12);
        }

        pitches.Sort();
        if (v.Spread) pitches = [.. pitches.Select((p, i) => p + (i % 2 == 1 ? 12 : 0))];
        pitches.Sort();
        if (v.Drop2 && pitches.Count > 2) pitches[^2] -= 12;
        if (v.OctaveDouble) pitches.Add(root + 12);
        if (v.BassNote is { } bass) pitches.Insert(0, bass);
        return [.. pitches.Select(p => Math.Clamp(p, 0, 127)).Distinct().Order()];
    }

    /// <summary>
    /// Arpeggiates a chord: steps of <paramref name="rate"/> beats over the length the chord covers, up, down, up and down, or random (seeded), over one or more octaves; the
    /// velocity is the mean of the chord's.
    /// </summary>
    /// <param name="chord">The notes of the chord (two or more).</param>
    /// <param name="mode">up, down, updown or random.</param>
    /// <param name="rate">The step in beats.</param>
    /// <param name="gatePercent">The length of a note as a part of its step.</param>
    /// <param name="octaves">The octaves the pattern climbs (1-4).</param>
    /// <param name="seed">The seed of the random pattern.</param>
    /// <returns>The new notes.</returns>
    public static IReadOnlyList<ToolNote> Arpeggiate(IReadOnlyList<ToolNote> chord, string mode = "up", double rate = 0.25, int gatePercent = 80, int octaves = 1, int seed = 1)
    {
        ArgumentNullException.ThrowIfNull(chord);
        if (chord.Count == 0 || rate <= 0) return [];
        double start = chord.Min(n => n.Start), total = chord.Max(n => n.Start + n.Length) - start;
        int steps = Math.Max(1, (int)Math.Floor((total / rate) + 1e-9));
        int[] pitches = [.. chord.Select(n => n.Pitch).Distinct().Order()];
        int velocity = (int)Math.Round(chord.Average(n => n.Velocity), MidpointRounding.AwayFromZero);
        int count = pitches.Length;
        int Pick(int i) => mode switch
        {
            "down" => pitches[count - 1 - (i % count)],
            "updown" when count > 1 => pitches[(i % ((2 * count) - 2)) < count ? i % ((2 * count) - 2) : ((2 * count) - 2) - (i % ((2 * count) - 2))],
            "random" => pitches[(int)Math.Floor(SeededRandom(seed + i) * count)],
            _ => pitches[i % count],
        };
        double length = rate * Math.Clamp(gatePercent, 1, 100) / 100.0;
        List<ToolNote> result = [];
        for (int i = 0; i < steps; i++)
        {
            int octave = octaves > 1 ? (i / count) % octaves : 0;
            result.Add(new ToolNote(start + (i * rate), length, Math.Clamp(Pick(i) + (octave * 12), 0, 127), velocity));
        }

        return result;
    }

    /// <summary>
    /// A seeded riff: <paramref name="bars"/> bars of eight steps each; a step sounds with the chance of <paramref name="density"/>; every <paramref name="accentEvery"/>-th step is
    /// louder; pitches within <paramref name="spread"/> semitones of the root, snapped through <paramref name="snap"/> when given. The same seed always gives the same riff.
    /// </summary>
    /// <param name="start">The first beat.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <param name="bars">The bars.</param>
    /// <param name="density">The chance a step sounds (0-100).</param>
    /// <param name="accentEvery">An accent every N steps (0: none).</param>
    /// <param name="root">The root pitch.</param>
    /// <param name="spread">The semitones around the root.</param>
    /// <param name="gatePercent">The length of a note as a part of its step.</param>
    /// <param name="seed">The seed.</param>
    /// <param name="snap">Snaps a pitch into a scale, or null.</param>
    /// <returns>The new notes.</returns>
    public static IReadOnlyList<ToolNote> Riff(double start, double beatsPerBar, int bars = 1, int density = 60, int accentEvery = 4, int root = 60, int spread = 7,
        int gatePercent = 80, int seed = 1, Func<int, int>? snap = null)
    {
        const int StepsPerBar = 8;
        int total = Math.Max(1, bars * StepsPerBar);
        double step = beatsPerBar / StepsPerBar;
        List<ToolNote> result = [];
        for (int i = 0; i < total; i++)
        {
            if (SeededRandom(seed + (i * 3)) * 100 > Math.Clamp(density, 0, 100)) continue;
            bool accented = accentEvery > 0 && i % accentEvery == 0;
            int velocity = Math.Clamp((int)Math.Round((accented ? 100 : 72) + (SeededRandom(seed + (i * 3) + 1) * 25), MidpointRounding.AwayFromZero), 1, 127);
            int pitch = Math.Clamp((int)Math.Round(root + (((SeededRandom(seed + (i * 3) + 2) * 2) - 1) * spread), MidpointRounding.AwayFromZero), 0, 127);
            if (snap is not null) pitch = snap(pitch);
            result.Add(new ToolNote(start + (i * step), step * Math.Clamp(gatePercent, 1, 100) / 100.0, pitch, velocity));
        }

        return result;
    }

    /// <summary>
    /// The notes text of a clip with notes of a tool added and some taken out (arpeggiate replaces the chord it was made from): the other entries, also the ones the roll does not
    /// read, stay as written. A new note over a bar line is written as tied pieces.
    /// </summary>
    /// <param name="text">The notes text (with or without quotes).</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <param name="add">The notes to add.</param>
    /// <param name="remove">The notes to take out (matched by start, length and pitch).</param>
    /// <returns>The new text, without quotes.</returns>
    public static string WithNotes(string text, RollBars beatsPerBar, IEnumerable<ToolNote> add, IEnumerable<ToolNote>? remove = null)
    {
        ArgumentNullException.ThrowIfNull(add);
        ArgumentNullException.ThrowIfNull(beatsPerBar);
        (List<RollNote> parsed, List<string> unread) = NotesText.Parse(text ?? string.Empty);
        List<EditNote> notes = RollTies.Read(parsed, beatsPerBar);
        foreach (ToolNote gone in remove ?? [])
        {
            int at = notes.FindIndex(n => Math.Abs(n.Start - gone.Start) < 1e-6 && Math.Abs(n.Length - gone.Length) < 1e-6 && n.Pitch == gone.Pitch);
            if (at >= 0) notes.RemoveAt(at);
        }

        foreach (ToolNote n in add)
        {
            // over a bar line the note becomes tied pieces; one with a channel, bank or program keeps them
            (double start, double length) = RollTies.Settle(Math.Max(0, n.Start), Math.Max(1e-6, n.Length));
            notes.Add(new EditNote(start, length, Math.Clamp(n.Pitch, 0, 127), Math.Clamp(n.Velocity, 1, 127)) { Voice = RollTies.VoiceOnly(n.Extra) });
        }

        return NotesText.Format(RollTies.Write(notes, beatsPerBar), unread);
    }

    // the seeded random of the web tools (a sine hash): a preview tool, not a render, so it need not give the same bytes everywhere
    private static double SeededRandom(int seed)
    {
        double x = Math.Sin(seed * 999.123) * 10000;
        return x - Math.Floor(x);
    }
}
