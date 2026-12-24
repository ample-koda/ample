using System.Globalization;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>One note of the piano roll: bar (1-based), beat in the bar (0-based, quarter notes), length in beats, MIDI pitch and velocity (1-127).</summary>
/// <param name="Bar">The bar (1-based).</param>
/// <param name="Beat">The beat in the bar (0-based, quarter notes).</param>
/// <param name="Length">The length in beats.</param>
/// <param name="Pitch">The MIDI pitch.</param>
/// <param name="Velocity">The velocity (1 to 127).</param>
/// <param name="Marks">The marks as written (<c>;chord=1;tie=4</c>).</param>
/// <param name="Voice">The channel, bank, program and tie id as written (<c>:0:0:33</c>), empty for a plain note.</param>
public sealed record RollNote(int Bar, double Beat, double Length, int Pitch, int Velocity, string Marks = "", string Voice = "");

/// <summary>
/// The compact notes text of a midi-clip or a sequencer notes row: entries `bar:beat:length:pitch:velocity` separated by white space
/// (twin of web/lib/notes-model.mjs and of StructuredMidiNotes in Ample.Language), optionally with channel, bank, program and a tie id, and
/// `;key=value` marks. A note may run over its bar line here (the notes of a MIDI file do); any other entry the engine does not read is
/// returned in <c>Unread</c> exactly as written, and <see cref="Format"/> writes it back, so nothing is lost.
/// </summary>
public static class NotesText
{
    private const int MaxDecimals = 6;

    /// <summary>Reads a notes text. Surrounding quotes are dropped (the engine trims them as well).</summary>
    /// <param name="text">The notes text.</param>
    /// <returns>The notes, and the entries that are no note.</returns>
    public static (List<RollNote> Notes, List<string> Unread) Parse(string text)
    {
        List<RollNote> notes = [];
        List<string> unread = [];
        if (string.IsNullOrWhiteSpace(text)) return (notes, unread);
        string body = text.Trim();
        if (body.Length >= 2 && body[0] == '"' && body[^1] == '"') body = body[1..^1];
        foreach (string entry in body.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (TryRead(entry) is { } note) notes.Add(note);
            else unread.Add(entry);
        }

        return (notes, unread);
    }

    /// <summary>Writes the notes sorted by start, then pitch, followed by the unread entries untouched; numbers in invariant culture, no trailing zeros.</summary>
    public static string Format(IEnumerable<RollNote> notes, IEnumerable<string> unread)
    {
        IEnumerable<string> written = notes
            .OrderBy(n => n.Bar)
            .ThenBy(n => n.Beat)
            .ThenBy(n => n.Pitch)
            .Select(Entry);
        return string.Join(" ", written.Concat(unread.Where(u => !string.IsNullOrWhiteSpace(u))));
    }

    /// <summary>NT19b: the notes of the chords of the selected notes (the twin of <c>chordIndexes</c> of the web roll): every note with the same <c>;chord=N</c> mark as a
    /// selected one, and for a note without a mark the notes that start at the same moment.</summary>
    /// <param name="notes">The notes.</param>
    /// <param name="selected">The places of the selected notes.</param>
    /// <returns>The places of the notes of their chords.</returns>
    public static ISet<int> ChordOf(IReadOnlyList<RollNote> notes, IEnumerable<int> selected)
    {
        ArgumentNullException.ThrowIfNull(notes);
        ArgumentNullException.ThrowIfNull(selected);
        static string? MarkOf(RollNote n)
        {
            System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(n.Marks, ";chord=([0-9]+)", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1));
            return m.Success ? m.Groups[1].Value : null;
        }
        HashSet<int> picked = [];
        foreach (int index in selected.Where(i => i >= 0 && i < notes.Count))
        {
            string? mark = MarkOf(notes[index]);
            for (int i = 0; i < notes.Count; i++)
            {
                bool same = mark is not null ? MarkOf(notes[i]) == mark : MarkOf(notes[i]) is null && notes[i].Bar == notes[index].Bar && notes[i].Beat == notes[index].Beat;
                if (same) picked.Add(i);
            }
        }

        return picked;
    }

    /// <summary>
    /// NT19 part 2: the pitches after a chord action on the chords of the selected notes (<see cref="ChordOf"/>), by the rule of the note steps
    /// (<see cref="Ample.Language.ChordVoicings"/>): inversion-up and inversion-down are inversion(1) and inversion(-1), drop2 is drop(2), close and open are
    /// voicing(close) and voicing(open). Notes outside those chords keep their pitch.
    /// </summary>
    /// <param name="notes">The notes of the roll.</param>
    /// <param name="selected">The places of the selected notes.</param>
    /// <param name="action">inversion-up, inversion-down, drop2, close or open.</param>
    /// <param name="beatsPerBar">The beats of a bar (notes that start together are a chord).</param>
    /// <returns>The pitch of every note, in the order of <paramref name="notes"/>.</returns>
    public static int[] Voiced(IReadOnlyList<RollNote> notes, IEnumerable<int> selected, string action, RollBars beatsPerBar)
    {
        ArgumentNullException.ThrowIfNull(notes);
        int[] pitches = [.. notes.Select(n => n.Pitch)];
        int[] places = [.. ChordOf(notes, selected).Order()];
        List<Ample.Language.PipeNote> chords =
        [
            .. places.Select(i => new Ample.Language.PipeNote(
                (long)Math.Round(Start(notes[i], beatsPerBar) * 1_000_000), 1, notes[i].Pitch, notes[i].Velocity, string.Empty, notes[i].Marks)),
        ];
        Func<int[], int[]?> voice = action switch
        {
            "inversion-up" => p => Ample.Language.ChordVoicings.Inversion(p, 1),
            "inversion-down" => p => Ample.Language.ChordVoicings.Inversion(p, -1),
            "drop2" => p => Ample.Language.ChordVoicings.Drop(p, [2]),
            "close" or "open" => p => Ample.Language.ChordVoicings.Voicing(p, action),
            _ => throw new ArgumentException($"There is no chord action \"{action}\".", nameof(action)),
        };
        List<Ample.Language.PipeNote> after = Ample.Language.ChordVoicings.Apply(chords, voice);
        for (int k = 0; k < places.Length; k++) pitches[places[k]] = after[k].Pitch;
        return pitches;
    }

    /// <summary>The start of a note in beats from the start of bar 1.</summary>
    public static double Start(RollNote n, RollBars beatsPerBar)
    {
        ArgumentNullException.ThrowIfNull(beatsPerBar);
        return beatsPerBar.Start(n.Bar) + n.Beat;
    }

    /// <summary>The text of one note.</summary>
    public static string Entry(RollNote n) =>
        string.Join(
            ":",
            n.Bar.ToString(CultureInfo.InvariantCulture),
            Number(n.Beat),
            Number(n.Length),
            n.Pitch.ToString(CultureInfo.InvariantCulture),
            n.Velocity.ToString(CultureInfo.InvariantCulture)) + n.Voice + n.Marks;

    /// <summary>A time value with at most six decimals and no trailing zeros ("0.5", "2", never "-0").</summary>
    public static string Number(double value)
    {
        double rounded = Math.Round(value, MaxDecimals, MidpointRounding.AwayFromZero);
        if (rounded == 0) rounded = 0;   // turns -0 into 0
        return rounded.ToString("0.######", CultureInfo.InvariantCulture);
    }

    // the times are read here and the rest by the engine's own reader (StructuredMidiNotes); an entry that one of them refuses is kept as written
    private static RollNote? TryRead(string entry)
    {
        // NT19b: the marks of a note (;chord=1, ;tie=4 ...) and its channel, bank and program are read and written back with it, so the roll can edit a note that has them
        int semicolon = entry.IndexOf(';', StringComparison.Ordinal);
        string marks = semicolon < 0 ? string.Empty : entry[semicolon..];
        string[] f = (semicolon < 0 ? entry : entry[..semicolon]).Split(':');
        if (f.Length < 5 || !TryTime(f[1], out double beat) || !TryTime(f[2], out double length) || length <= 0) return null;
        if (TwiceMarked(marks)) return null;
        string voice = string.Concat(f.Skip(5).Select(x => ":" + x));
        return StructuredMidiNotes.TryParse($"{f[0]}:0:1:{f[3]}:{f[4]}{voice}{marks}", out IReadOnlyList<StructuredMidiNote> read) && read is [var n]
            ? new RollNote(n.Bar, beat, length, n.Pitch, n.Velocity, marks, voice)
            : null;
    }

    // a mark that the roll edits stands once in a note; written twice (the engine takes the last), the note is kept as written, as in the web roll
    private static bool TwiceMarked(string marks) =>
        marks.Split(';').Select(m => m.Split('=')[0]).Where(EditedMarks.Contains).GroupBy(k => k, StringComparer.Ordinal).Any(g => g.Count() > 1);

    private static readonly HashSet<string> EditedMarks =
        new(["pan", "fine", "rel", "cut", "slide", "port", "bend", "x", "y", "pressure", "timbre", "gain", "grp", "tie"], StringComparer.Ordinal);

    // a plain decimal: digits, optionally a dot and one to six digits (the engine's microbeat form); no sign, no exponent
    private static bool TryTime(string text, out double value)
    {
        value = 0;
        if (text.Length == 0 || text.Length > 20) return false;
        int dot = text.IndexOf('.');
        string whole = dot < 0 ? text : text[..dot];
        string fraction = dot < 0 ? string.Empty : text[(dot + 1)..];
        if (whole.Length == 0 || !whole.All(char.IsAsciiDigit)) return false;
        if (whole.Length > 1 && whole[0] == '0') return false;
        if (dot >= 0 && (fraction.Length is < 1 or > MaxDecimals || !fraction.All(char.IsAsciiDigit))) return false;
        return double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);
    }
}
