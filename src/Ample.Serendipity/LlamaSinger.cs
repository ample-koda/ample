using Ample.Language;

namespace Ample.Serendipity;

/// <summary>A note the llama sings: from and to in quarter beats of the song (beat 0 is the start of bar 1), the pitch and the velocity.</summary>
/// <param name="From">The start.</param>
/// <param name="To">The end.</param>
/// <param name="Pitch">The pitch.</param>
/// <param name="Velocity">The velocity.</param>
public sealed record SungNote(double From, double To, int Pitch, int Velocity);

/// <summary>
/// What a Delay Llama block sings when (plan/native-studio-gaps.md S2): the notes of the midi-clip on its <c>notes</c> input, placed where the clip starts in the song, so
/// the avatar and the llama of the window can sing along with the song without a live voice. Only literal notes (<c>notes 1:0:1:60:100</c>) and a <c>melody</c> line are
/// read; a clip made of chords or a note pipeline gives no notes here (the llama then only grooves).
/// </summary>
public static class LlamaSinger
{
    /// <summary>The notes the llama of a block sings, in song beats, in order.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="block">The delay-llama block.</param>
    /// <returns>The notes.</returns>
    public static IReadOnlyList<SungNote> Notes(AmpleDocument? doc, string block)
    {
        if (doc?.Blocks.FirstOrDefault(b => b.Name == block) is not { } llama) return [];
        List<SungNote> notes = [];
        foreach (FromLine link in llama.Froms.Where(f => !f.Disabled && f.Input == "notes"))
        {
            if (doc.Blocks.FirstOrDefault(b => b.Name == link.Block) is not { Type: "midi-clip" } clip) continue;
            RollBars bars = RollBars.Of(doc.Project, clip);
            IReadOnlyList<Part> parts = clip.Parts.Count > 0 ? clip.Parts : [new Part(1, 9999, string.Empty)];
            string? written = clip.Parameters.FirstOrDefault(p => p.Name == "notes")?.Value;
            string? melody = clip.Parameters.FirstOrDefault(p => p.Name == "melody")?.Value;
            List<(double Beat, double Length, int Pitch, int Velocity)> own = [];
            if (!string.IsNullOrWhiteSpace(written))
            {
                foreach ((int bar, double beat, double length, int pitch, int velocity) in SequenceReads.NotesOf(written.Trim('"')))
                    own.Add((bars.Start(bar) + beat, length, pitch, velocity));
            }
            else if (MelodyText.ParseMelody(melody) is { Ok: true } m)
            {
                foreach (MelodyNote n in m.Notes) own.Add((n.At, n.Length, n.Midi, MelodyText.EffectiveVelocity(n, m.Marks)));
            }

            foreach (Part part in parts)
            {
                double start = SongPlaces.QuartersAt(doc.Project, part.At), end = SongPlaces.QuartersAt(doc.Project, part.At + part.Length);
                foreach ((double beat, double length, int pitch, int velocity) in own)
                {
                    double from = start + beat;
                    if (from >= end) continue;
                    notes.Add(new SungNote(from, Math.Min(end, from + Math.Max(0.05, length)), pitch, velocity));
                    if (notes.Count >= 20_000) return notes;
                }
            }
        }

        notes.Sort((a, b) => a.From.CompareTo(b.From));
        return notes;
    }

    /// <summary>The note that sounds at a beat of the song (the last one that started), or null.</summary>
    /// <param name="notes">The notes, in order.</param>
    /// <param name="beat">The beat.</param>
    /// <returns>The note.</returns>
    public static SungNote? At(IReadOnlyList<SungNote> notes, double beat)
    {
        ArgumentNullException.ThrowIfNull(notes);
        int lo = 0, hi = notes.Count - 1, found = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (notes[mid].From <= beat) { found = mid; lo = mid + 1; }
            else hi = mid - 1;
        }

        for (int i = found; i >= 0 && i > found - 8; i--)
        {
            if (beat < notes[i].To) return notes[i];
        }

        return null;
    }

    /// <summary>What the llama shows at a beat of the song: the note's pitch and level with the vowel and mouth of the block (a curve sits in the middle), or quiet.</summary>
    /// <param name="notes">The notes.</param>
    /// <param name="beat">The beat.</param>
    /// <param name="vowel">The vowel value as written.</param>
    /// <param name="mouth">The mouth value as written.</param>
    /// <returns>The state.</returns>
    public static LlamaState StateAt(IReadOnlyList<SungNote> notes, double beat, string? vowel, string? mouth)
    {
        SungNote? n = At(notes, beat);
        double v = LlamaPad.VowelOf(vowel), m = LlamaPad.MouthOf(mouth);
        return n is null ? new LlamaState(null, v, m) : new LlamaState(n.Pitch, v, m, 0.35 + (0.65 * n.Velocity / 127.0));
    }
}
