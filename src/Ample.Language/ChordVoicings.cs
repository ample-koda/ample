namespace Ample.Language;

/// <summary>
/// The chord steps of the note pipeline (plan/note-tools/NT19-chords.md): <c>inversion</c>, <c>drop</c> and <c>voicing</c> change the pitches of the
/// tones of each chord and nothing else. The JS twin is <c>voiceChords</c> in web/lib/note-pipeline.mjs; both read the corpus
/// spec-tests/note-pipelines/chord-voicings.json.
/// </summary>
public static class ChordVoicings
{
    /// <summary>
    /// Applies a voicing to every chord. A chord is the notes of one <see cref="NoteMarks.GroupKey"/> (the chord mark, or the start); a chord of one tone is
    /// left as it is. A tied piece (a note whose <c>tie</c> mark an earlier note has) is not a tone of its own: it takes the move of that earlier note. The
    /// tones go to <paramref name="voice"/> from low to high (a doubled pitch in the order of the list); a tone it moves outside 0..127 stays where it was.
    /// </summary>
    /// <param name="notes">The notes.</param>
    /// <param name="voice">Takes the pitches of a chord from low to high and gives the new pitches in the same order, or null to leave the chord.</param>
    /// <returns>The notes with the new pitches, in the same order.</returns>
    public static List<PipeNote> Apply(IReadOnlyList<PipeNote> notes, Func<int[], int[]?> voice)
    {
        ArgumentNullException.ThrowIfNull(notes);
        ArgumentNullException.ThrowIfNull(voice);
        int[] delta = new int[notes.Count];
        int[] order = [.. Enumerable.Range(0, notes.Count).OrderBy(i => notes[i].At).ThenBy(i => i)];
        Dictionary<string, int> headOfTie = new(StringComparer.Ordinal);
        int[] follows = new int[notes.Count];
        Array.Fill(follows, -1);
        foreach (int i in order)
        {
            if (NoteMarks.Get(notes[i].Ext, "tie") is not { } tie) continue;
            if (headOfTie.TryGetValue(tie, out int head)) follows[i] = head;
            else headOfTie[tie] = i;
        }

        Dictionary<string, List<int>> chords = new(StringComparer.Ordinal);
        List<string> keys = [];
        foreach (int i in order)
        {
            if (follows[i] >= 0) continue;
            string key = NoteMarks.GroupKey(notes[i]);
            if (!chords.TryGetValue(key, out List<int>? members))
            {
                chords[key] = members = [];
                keys.Add(key);
            }

            members.Add(i);
        }

        foreach (string key in keys)
        {
            List<int> members = chords[key];
            if (members.Count < 2) continue;
            int[] tones = [.. members.OrderBy(i => notes[i].Pitch).ThenBy(i => i)];
            int[] pitches = [.. tones.Select(i => notes[i].Pitch)];
            if (voice((int[])pitches.Clone()) is not { } moved || moved.Length != pitches.Length) continue;
            for (int k = 0; k < tones.Length; k++) delta[tones[k]] = moved[k] is >= 0 and <= 127 ? moved[k] - pitches[k] : 0;
        }

        // a piece follows its head: the first note of its tie, which is earlier in the order, so its move is known
        foreach (int i in order) if (follows[i] >= 0) delta[i] = delta[follows[i]];
        List<PipeNote> result = new(notes.Count);
        for (int i = 0; i < notes.Count; i++)
        {
            int pitch = notes[i].Pitch + delta[i];
            result.Add(delta[i] == 0 || pitch is < 0 or > 127 ? notes[i] : notes[i] with { Pitch = pitch });
        }

        return result;
    }

    /// <summary><c>inversion(n)</c>: the lowest tone goes up an octave, <paramref name="n"/> times; a negative n takes the highest tone down.</summary>
    /// <param name="pitches">The tones from low to high.</param>
    /// <param name="n">How many times (-12..12).</param>
    /// <returns>The new pitches, in the order of the tones.</returns>
    public static int[] Inversion(int[] pitches, int n)
    {
        ArgumentNullException.ThrowIfNull(pitches);
        int[] p = (int[])pitches.Clone();
        for (int step = 0; step < Math.Abs(n); step++)
        {
            int at = 0;
            for (int k = 1; k < p.Length; k++)
            {
                if (n > 0 ? p[k] < p[at] : p[k] >= p[at]) at = k;
            }

            p[at] += n > 0 ? 12 : -12;
        }

        return p;
    }

    /// <summary><c>drop(k, ...)</c>: the k-th tone from the top goes down an octave (2 is drop-2); a chord with fewer tones than a k is left as it is.</summary>
    /// <param name="pitches">The tones from low to high.</param>
    /// <param name="from">The places from the top (2..8).</param>
    /// <returns>The new pitches, or null to leave the chord.</returns>
    public static int[]? Drop(int[] pitches, IReadOnlyList<int> from)
    {
        ArgumentNullException.ThrowIfNull(pitches);
        ArgumentNullException.ThrowIfNull(from);
        if (from.Any(k => k > pitches.Length)) return null;
        int[] p = (int[])pitches.Clone();
        foreach (int k in from.Distinct()) p[pitches.Length - k] -= 12;
        return p;
    }

    /// <summary>
    /// <c>voicing(close)</c>: every tone moves by octaves into the octave above the lowest tone; <c>voicing(open)</c>: the second, fourth, ... tone from the
    /// bottom goes up an octave.
    /// </summary>
    /// <param name="pitches">The tones from low to high.</param>
    /// <param name="mode">close or open.</param>
    /// <returns>The new pitches, in the order of the tones.</returns>
    public static int[] Voicing(int[] pitches, string mode)
    {
        ArgumentNullException.ThrowIfNull(pitches);
        int[] p = (int[])pitches.Clone();
        int low = pitches[0];
        for (int k = 1; k < p.Length; k++) p[k] = mode == "close" ? low + ((p[k] - low) % 12) : k % 2 == 1 ? p[k] + 12 : p[k];
        return p;
    }
}
