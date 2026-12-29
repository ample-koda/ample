using System.Globalization;

namespace Ample.Language;

/// <summary>
/// The marks of a note: the <c>;key=value</c> pairs after a note entry (<c>;pan=5</c>, <c>;tie=1000000</c>, <c>;chord=3</c>).
/// One table says which marks the language knows, in which order they are written and what a copy of a note (an echo repeat,
/// a ratchet piece) does with them. A mark that is not in the table survives every step that only moves or changes notes,
/// and it is copied with the note.
/// JavaScript twin: <c>NOTE_MARKS</c> and its functions in web/lib/note-pipeline.mjs.
/// </summary>
public static class NoteMarks
{
    /// <summary>What a copy of a note (an echo repeat, a ratchet piece, a repeat lap) does with a mark.</summary>
    public enum OnCopy
    {
        /// <summary>The copy has the same mark.</summary>
        Keep,

        /// <summary>The copy does not have the mark (a tie: every copy is struck).</summary>
        Drop,

        /// <summary>The copy gets a new number (a chord: a repeat of a chord is a chord of its own).</summary>
        Renumber,
    }

    /// <summary>Gets the known marks, in the order they are written; a mark that is not here is written after them, in the order it stood.</summary>
    public static IReadOnlyList<(string Key, OnCopy Copy)> Known { get; } =
    [
        ("pan", OnCopy.Keep), ("fine", OnCopy.Keep), ("rel", OnCopy.Keep), ("cut", OnCopy.Keep), ("slide", OnCopy.Keep), ("port", OnCopy.Keep), ("bend", OnCopy.Keep),
        ("x", OnCopy.Keep), ("y", OnCopy.Keep), ("pressure", OnCopy.Keep), ("timbre", OnCopy.Keep), ("gain", OnCopy.Keep),
        ("pitchcurve", OnCopy.Keep), ("xcurve", OnCopy.Keep), ("ycurve", OnCopy.Keep), ("pressurecurve", OnCopy.Keep), ("timbrecurve", OnCopy.Keep),
        ("chord", OnCopy.Renumber), ("tie", OnCopy.Drop),
    ];

    /// <summary>Gets the place of a mark in the written order (unknown marks come last).</summary>
    /// <param name="key">The mark.</param>
    /// <returns>The place.</returns>
    public static int Order(string key)
    {
        for (int i = 0; i < Known.Count; i++) if (Known[i].Key == key) return i;
        return int.MaxValue;
    }

    /// <summary>Reads the pairs of an extension text like <c>;pan=5;tie=1</c>.</summary>
    /// <param name="ext">The text.</param>
    /// <returns>The pairs in the order they stand.</returns>
    public static List<(string Key, string Value)> Pairs(string ext) =>
        [.. ext.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(x => { int eq = x.IndexOf('=', StringComparison.Ordinal); return eq < 0 ? (x, string.Empty) : (x[..eq], x[(eq + 1)..]); })];

    /// <summary>Gets a mark of an extension text, or null.</summary>
    /// <param name="ext">The text.</param>
    /// <param name="key">The mark.</param>
    /// <returns>The value, or null.</returns>
    public static string? Get(string ext, string key) => Find(ext, key, out int start, out int length) ? ext.Substring(start, length) : null;

    // where the value of the first mark with a key stands in an extension text, read as Pairs reads it (an entry without '=' has an empty value),
    // without making the pairs: a note step asks the chord of every note, and the lists made per ask were half of all memory a rebuild made
    private static bool Find(string ext, string key, out int start, out int length)
    {
        int at = 0;
        while (at < ext.Length)
        {
            int end = ext.IndexOf(';', at);
            if (end < 0) end = ext.Length;
            if (end > at)
            {
                int eq = ext.IndexOf('=', at, end - at);
                int keyEnd = eq < 0 ? end : eq;
                if (ext.AsSpan(at, keyEnd - at).SequenceEqual(key))
                {
                    start = eq < 0 ? end : eq + 1;
                    length = end - start;
                    return true;
                }
            }

            at = end + 1;
        }

        start = 0;
        length = 0;
        return false;
    }

    /// <summary>Sets or removes a mark. The other marks stay as they were; a new one goes to its place in the written order.</summary>
    /// <param name="ext">The text.</param>
    /// <param name="key">The mark.</param>
    /// <param name="value">The new value, or null to remove it.</param>
    /// <returns>The new text.</returns>
    public static string With(string ext, string key, string? value)
    {
        List<(string Key, string Value)> pairs = Pairs(ext);
        pairs.RemoveAll(p => p.Key == key);
        if (value is not null)
        {
            int at = pairs.FindIndex(p => Order(p.Key) > Order(key));
            pairs.Insert(at < 0 ? pairs.Count : at, (key, value));
        }

        return string.Concat(pairs.Select(p => ";" + p.Key + "=" + p.Value));
    }

    /// <summary>The marks of a copy of a note: the ones that do not go with a copy (a tie) are taken away.</summary>
    /// <param name="ext">The text of the note.</param>
    /// <returns>The text for the copy.</returns>
    public static string ForCopy(string ext)
    {
        List<(string Key, string Value)> pairs = Pairs(ext);
        pairs.RemoveAll(p => Known.Any(k => k.Key == p.Key && k.Copy == OnCopy.Drop));
        return string.Concat(pairs.Select(p => ";" + p.Key + "=" + p.Value));
    }

    /// <summary>Gets the chord a note belongs to (1 or more), or 0 when it has no chord mark.</summary>
    /// <param name="note">The note.</param>
    /// <returns>The chord number.</returns>
    public static int ChordOf(PipeNote note) =>
        Find(note.Ext, "chord", out int start, out int length)
        && int.TryParse(note.Ext.AsSpan(start, length), NumberStyles.None, CultureInfo.InvariantCulture, out int id) && id > 0 ? id : 0;

    /// <summary>The key that says which notes belong together for a step that works on chords: the chord mark, or the start when there is none.</summary>
    /// <param name="note">The note.</param>
    /// <returns>The key.</returns>
    public static string GroupKey(PipeNote note) => ChordOf(note) is var id and > 0 ? "c" + id.ToString(CultureInfo.InvariantCulture) : "t" + note.At.ToString(CultureInfo.InvariantCulture);

    /// <summary>The highest chord number of a list of notes (0 when there is none).</summary>
    /// <param name="notes">The notes.</param>
    /// <returns>The number.</returns>
    public static int MaxChord(IEnumerable<PipeNote> notes) => notes.Select(ChordOf).DefaultIfEmpty(0).Max();

    /// <summary>
    /// The entry rule: notes without a chord mark that start together (two or more) become a chord. The groups are numbered in the order of their start, after the highest number
    /// that is there already. A note that starts alone gets no mark.
    /// </summary>
    /// <param name="notes">The notes entering a pipeline.</param>
    /// <returns>The notes, with the marks.</returns>
    public static List<PipeNote> Assign(IReadOnlyList<PipeNote> notes)
    {
        List<PipeNote> result = [.. notes];
        int next = MaxChord(notes) + 1;
        foreach (IGrouping<long, int> group in Enumerable.Range(0, notes.Count).Where(i => ChordOf(notes[i]) == 0).GroupBy(i => notes[i].At).OrderBy(g => g.Key))
        {
            if (group.Count() < 2) continue;
            foreach (int i in group) result[i] = notes[i] with { Ext = With(notes[i].Ext, "chord", next.ToString(CultureInfo.InvariantCulture)) };
            next++;
        }

        return result;
    }

    /// <summary>Moves the chord numbers of notes up, so that two sources never share a chord (merge, concat, replace, the laps of a repeat).</summary>
    /// <param name="notes">The notes.</param>
    /// <param name="offset">The number to add.</param>
    /// <returns>The notes.</returns>
    public static List<PipeNote> Shift(IEnumerable<PipeNote> notes, int offset) =>
        [.. notes.Select(n => ChordOf(n) is var id and > 0 && offset != 0 ? n with { Ext = With(n.Ext, "chord", (id + offset).ToString(CultureInfo.InvariantCulture)) } : n)];

    // a tie has a number of at most 2000000 (StructuredMidiNotes); the ones from 1000000 on are for the pieces that WriteNotes and a bake make
    private const int OwnTies = 1_000_000;

    /// <summary>Gives every pass of a repeat tie numbers of its own, so that a pass does not go on with the notes of the pass before it. The first pass keeps its numbers; the next ones
    /// count on from the highest, or take the lowest free numbers when that would go too high (notes of a bake).</summary>
    /// <param name="notes">The notes of one pass.</param>
    /// <param name="times">How often they are played.</param>
    /// <returns>The notes of a pass, counted from 0.</returns>
    public static Func<int, IEnumerable<PipeNote>> TiesPerPass(IReadOnlyList<PipeNote> notes, int times)
    {
        ArgumentNullException.ThrowIfNull(notes);
        int[] ids = [.. notes.Select(TieOf).Where(id => id > 0).Distinct().Order()];
        if (ids.Length == 0) return _ => notes;
        int highest = ids[^1];
        if ((long)highest * times < OwnTies) return pass => Renumber(pass, id => id + (pass * highest));
        Dictionary<int, int> places = ids.Select((id, place) => (id, place)).ToDictionary(x => x.id, x => x.place);
        List<int> free = [];
        for (int id = 1; free.Count < (long)ids.Length * (times - 1); id++)
        {
            if (!places.ContainsKey(id)) free.Add(id);
        }

        return pass => Renumber(pass, id => free[((pass - 1) * ids.Length) + places[id]]);

        IEnumerable<PipeNote> Renumber(int pass, Func<int, int> to) => pass == 0 ? notes
            : notes.Select(n => TieOf(n) is var id and > 0 ? n with { Ext = With(n.Ext, "tie", to(id).ToString(CultureInfo.InvariantCulture)) } : n);
    }

    private static int TieOf(PipeNote note) =>
        Find(note.Ext, "tie", out int start, out int length)
        && int.TryParse(note.Ext.AsSpan(start, length), NumberStyles.None, CultureInfo.InvariantCulture, out int id) ? id : 0;

    /// <summary>
    /// The chord number of copy number <paramref name="copy"/> (1 or more) of a chord: the copies of all chords come after the highest number there was, copy by copy, each copy in the order of the
    /// chords (so the numbers are the same in both languages and do not depend on the order of the notes).
    /// </summary>
    /// <param name="ids">The chord numbers of the notes before the step, ascending and without doubles.</param>
    /// <param name="id">The chord of the note.</param>
    /// <param name="copy">The number of the copy.</param>
    /// <returns>The new chord number.</returns>
    public static int CopyId(IReadOnlyList<int> ids, int id, int copy) => (ids.Count == 0 ? 0 : ids[^1]) + ((copy - 1) * ids.Count) + ids.ToList().IndexOf(id) + 1;

    /// <summary>The distinct chord numbers of notes, ascending.</summary>
    /// <param name="notes">The notes.</param>
    /// <returns>The numbers.</returns>
    public static List<int> ChordIds(IEnumerable<PipeNote> notes) => [.. notes.Select(ChordOf).Where(id => id > 0).Distinct().Order()];

    /// <summary>A copy of a note of chord <paramref name="chord"/> (an echo repeat, a ratchet piece) with the chord number of that copy; a note without a chord stays as it is.</summary>
    /// <param name="copy">The copy.</param>
    /// <param name="chord">The chord of the note it was made from (0 for none).</param>
    /// <param name="ids">The chord numbers before the step (see <see cref="CopyId"/>).</param>
    /// <param name="number">The number of the copy, from 1.</param>
    /// <returns>The copy.</returns>
    public static PipeNote Renumbered(PipeNote copy, int chord, IReadOnlyList<int> ids, int number) =>
        chord > 0 ? copy with { Ext = With(copy.Ext, "chord", CopyId(ids, chord, number).ToString(CultureInfo.InvariantCulture)) } : copy;

    /// <summary>Takes the chord mark from notes (an arpeggio plays them one after the other: they are no chord any more).</summary>
    /// <param name="note">The note.</param>
    /// <returns>The note.</returns>
    public static PipeNote WithoutChord(PipeNote note) => ChordOf(note) > 0 ? note with { Ext = With(note.Ext, "chord", null) } : note;
}
