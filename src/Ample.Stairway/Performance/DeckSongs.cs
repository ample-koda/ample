using Ample.Language;

namespace Ample.Stairway.Performance;

/// <summary>Reads a song of the project for a deck (PF9, PF10): its tempo, its length, its key, its sections and the blocks a set can be made from. Nothing is built; the song text is only
/// parsed.</summary>
public static class DeckSongs
{
    /// <summary>The blocks of a song as Quick start reads them: where they are placed and, for a block with its own melody, the range of the notes.</summary>
    /// <param name="doc">The parsed song.</param>
    /// <returns>The blocks.</returns>
    public static IReadOnlyList<QuickBlock> QuickBlocks(AmpleDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        return
        [
            .. doc.Blocks.Where(b => !b.Skipped).Select(b =>
            {
                Melody melody = MelodyText.ParseMelody(b.Parameters.FirstOrDefault(x => x.Name == "melody")?.Value);
                bool notes = melody.Ok && melody.Notes.Count > 0;
                return new QuickBlock(b.Name, b.Type, [.. b.Parts.Select(x => (x.At, x.Length))], notes ? melody.Notes.Min(n => n.Midi) : null, notes ? melody.Notes.Max(n => n.Midi) : null);
            }),
        ];
    }

    /// <summary>The key of a song: from the notes of its melodies and the chords of its chord lines (the time each pitch class sounds), or null when there is too little to say.</summary>
    /// <param name="doc">The parsed song.</param>
    /// <returns>The key.</returns>
    public static MusicalKey? KeyOf(AmpleDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        double[] weights = new double[12];
        double perBar = doc.Project?.BeatsPerBar ?? 4;
        foreach (BlockNode b in doc.Blocks.Where(x => !x.Skipped))
        {
            Melody melody = MelodyText.ParseMelody(b.Parameters.FirstOrDefault(x => x.Name == "melody")?.Value);
            if (melody.Ok) foreach (MelodyNote n in melody.Notes) weights[((n.Midi % 12) + 12) % 12] += Math.Max(0.01, n.Length);
            foreach (IReadOnlyList<ChordWord> bar in MelodyText.ParseChords(b.Parameters.FirstOrDefault(x => x.Name == "chords")?.Value))
            {
                if (bar.Count == 0) continue;
                foreach (ChordWord chord in bar)
                {
                    foreach (int pitchClass in MelodyText.ChordClasses(chord)) weights[((pitchClass % 12) + 12) % 12] += perBar / bar.Count / 3.0;
                }
            }
        }

        return KeyGuess.Of(weights);
    }

    /// <summary>Reads a song for a deck.</summary>
    /// <param name="path">The full path of the song file.</param>
    /// <param name="doc">The parsed song.</param>
    /// <returns>What the deck shows of it.</returns>
    public static DeckSongInfo Analyse(string path, AmpleDocument doc)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(doc);
        IReadOnlyList<QuickBlock> blocks = QuickBlocks(doc);
        QuickPlan plan = QuickStart.Make(blocks);
        int bars = blocks.SelectMany(b => b.Parts).Select(p => p.At + Math.Max(1, p.Length) - 1).DefaultIfEmpty(0).Max();
        string title = doc.Project?.Name is { Length: > 0 } name ? name : System.IO.Path.GetFileNameWithoutExtension(path);
        return new DeckSongInfo(path, title, doc.Project?.Tempo ?? 0, doc.Project?.BeatsPerBar ?? 4, bars, KeyOf(doc), plan.Sections, blocks);
    }
}
