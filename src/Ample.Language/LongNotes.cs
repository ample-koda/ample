namespace Ample.Language;

/// <summary>
/// A note of a <c>melody</c> that is longer than what is left of its bar. Up to ample 3 it stopped at the bar line without a word; from ample 4 on it sounds as long as it says, at most to the
/// end of the clip, its loop or its placement (<c>long-notes full</c>, the default). <c>long-notes ample-legacy-v0.3.2</c> keeps the cut. In the notes of the clip such a note is written as
/// tied pieces, one for each bar, as a note over a bar line is everywhere.
/// </summary>
public static class LongNotes
{
    /// <summary>The parameter.</summary>
    public const string Parameter = "long-notes";

    /// <summary>The word for a note as long as it says (the default from ample 4 on).</summary>
    public const string Full = "full";

    /// <summary>The word that keeps the cut of ample 3.</summary>
    public const string Legacy = "ample-legacy-v0.3.2";

    /// <summary>The version from which a clip that says nothing plays its notes in full.</summary>
    public const int FullFrom = 4;

    /// <summary>The rule. Where the bar lines are is known only with the song.</summary>
    public static readonly SoundWord Word = new(Parameter, Full, Legacy, FullFrom, new HashSet<string>(StringComparer.Ordinal) { "midi-clip" }, clip => Melody(clip).Length > 0)
    {
        DiffersInSong = (clip, song) => FirstOver(clip, song.Bars?.Invoke(clip) ?? ClipBars.Of(song.BeatsPerBar)) is not null,
    };

    /// <summary>The first note of the melody of a clip that is longer than what is left of its bar.</summary>
    /// <param name="clip">The clip.</param>
    /// <param name="meter">The bars of the clip.</param>
    /// <returns>The word of the note and its bar from 1, or null.</returns>
    public static (string Word, int Bar)? FirstOver(BlockNode clip, ClipBars meter)
    {
        ArgumentNullException.ThrowIfNull(clip);
        ArgumentNullException.ThrowIfNull(meter);
        bool legacyLengths = ClipShorthand.IsLegacyLengths(clip.Parameters.LastOrDefault(p => p.Name == "melody-lengths")?.Value);
        double at = 0;
        foreach (string word in ClipShorthand.MelodyWords(Melody(clip)))
        {
            ClipShorthand.MelodyWordKind kind = ClipShorthand.WordKind(word);
            if (kind is ClipShorthand.MelodyWordKind.Dynamic or ClipShorthand.MelodyWordKind.Hairpin or ClipShorthand.MelodyWordKind.BarLine) continue;
            string[] parts = word.Split(':');
            double beats = parts.Length > 1 ? ClipShorthand.LengthBeats(parts[1], legacyLengths) : 1;
            (int bar, long inBar) = meter.Place((long)Math.Round(at * NotePipeline.Beat));
            if (kind == ClipShorthand.MelodyWordKind.Note && inBar + (long)Math.Round(beats * NotePipeline.Beat) > meter.Length(bar)) return (word, bar);
            at += beats;
        }

        return null;
    }

    /// <summary>How much of a note fits before the end of a bar.</summary>
    /// <param name="meter">The bars of the clip.</param>
    /// <param name="bar">The bar the note starts in, from 1.</param>
    /// <param name="beat">Where in that bar, in beats.</param>
    /// <param name="beats">The length of the note.</param>
    /// <param name="last">The last bar it may sound in.</param>
    /// <returns>The length in beats.</returns>
    public static double Fit(ClipBars meter, int bar, double beat, double beats, int last)
    {
        ArgumentNullException.ThrowIfNull(meter);
        double room = meter.Beats(bar) - beat;
        for (int next = bar + 1; next <= last && room < beats; next++) room += meter.Beats(next);
        return Math.Min(beats, room);
    }

    /// <summary>The pieces of the notes of a melody, one for each bar a note sounds in.</summary>
    /// <param name="notes">The notes, each as long as it sounds.</param>
    /// <param name="meter">The bars of the clip.</param>
    /// <param name="firstBar">The number the first bar of the clip has in the notes.</param>
    /// <returns>The pieces. <c>Tie</c> is 0 for a note inside its bar, else a number of its own for every note; <c>More</c> marks the pieces after the first.</returns>
    public static IEnumerable<(int Bar, int Pitch, double Beat, double Beats, int Velocity, int Tie, bool More)> Pieces(
        IEnumerable<(int Bar, int Pitch, double Beat, double Beats, int Velocity)> notes, ClipBars meter, int firstBar = 1)
    {
        ArgumentNullException.ThrowIfNull(notes);
        ArgumentNullException.ThrowIfNull(meter);
        const double Least = 1e-6;   // a rest of a rounding is no piece
        int ties = 0;
        foreach ((int first, int pitch, double beat, double beats, int velocity) in notes)
        {
            double room = meter.Beats(first - firstBar + 1) - beat;
            if (beats <= room + Least)
            {
                yield return (first, pitch, beat, beats, velocity, 0, false);
                continue;
            }

            ties++;
            yield return (first, pitch, beat, room, velocity, ties, false);
            double left = beats - room;
            for (int bar = first + 1; left > Least; bar++)
            {
                double piece = Math.Min(left, meter.Beats(bar - firstBar + 1));
                yield return (bar, pitch, 0, piece, velocity, ties, true);
                left -= piece;
            }
        }
    }

    private static string Melody(BlockNode clip) => (clip.Parameters.LastOrDefault(p => p.Name == "melody")?.Value ?? string.Empty).Trim().Trim('"').Trim();
}
