using System.Globalization;

namespace Ample.Language;

/// <summary>
/// A note of the compact notes of a midi-clip that ends after its bar (<c>1:3:2:60:100</c>), from ample 4: it is one note, as in a piano roll. The parser
/// reads it as the tied pieces that say the same (<c>1:3:1:60:100;tie=0 2:0:1:60:100;tie=0</c>), so every reader after it plays what it played for those,
/// and <see cref="Parameter.Written"/> keeps the text of the song. Twin: web/lib/over-bar-notes.mjs; both read spec-tests/over-bar-notes/cases.json.
/// </summary>
public static class OverBarNotes
{
    /// <summary>The first version in which a note may end after its bar. In an older song it is an error, as it was.</summary>
    public const int From = 4;

    private const int MaximumTie = 2_000_000;

    /// <summary>Writes the notes that end after their bar as tied pieces.</summary>
    /// <param name="value">The notes, in quotes or not.</param>
    /// <param name="ppq">The ticks of a quarter note.</param>
    /// <param name="meter">The bars of the clip.</param>
    /// <returns>The notes, every one inside its bar; null when an entry is not a note, or the pieces are more than a clip can hold.</returns>
    public static string? Tied(string value, int ppq, ClipBars meter) => Read(value, ppq, meter) is { } read
        ? Quote(value) + string.Join(' ', read.Select(p => p.Text)) + Quote(value)
        : null;

    /// <summary>For every note of <see cref="Tied"/>, in its order, the entry it comes from.</summary>
    /// <param name="value">The notes as the song has them.</param>
    /// <param name="ppq">The ticks of a quarter note.</param>
    /// <param name="meter">The bars of the clip.</param>
    /// <returns>The place of the entry, its text and the bar of the piece; empty where <see cref="Tied"/> is null.</returns>
    public static IReadOnlyList<(int Index, string Entry, int Bar)> Pieces(string value, int ppq, ClipBars meter) =>
        Read(value, ppq, meter) is { } read ? [.. read.Select(p => (p.Index, p.Entry, p.Bar))] : [];

    private static string Quote(string value) => value.TrimStart().StartsWith('"') ? "\"" : string.Empty;

    private static List<(int Index, string Entry, int Bar, string Text)>? Read(string value, int ppq, ClipBars meter)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(meter);
        string text = value.Trim().Trim('"');
        if (text.Length > StructuredMidiNotes.MaximumTextLength || ppq is < 1 or > StructuredMidiNotes.MicrobeatsPerBeat) return null;
        string[] entries = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (entries.Length > StructuredMidiNotes.MaximumNotes) return null;
        HashSet<int> ties = [];
        List<(string Entry, int Bar, long[]? Lengths)> read = [];
        int count = 0;
        foreach (string entry in entries)
        {
            long[]? lengths = null;
            if (!StructuredMidiNotes.TryParse(entry, ppq, out IReadOnlyList<StructuredMidiNote> one, meter))
            {
                if ((lengths = Lengths(entry, ppq, meter, StructuredMidiNotes.MaximumNotes - count)) is null) return null;
                if (!StructuredMidiNotes.TryParse(Piece(entry, 0, lengths, ppq), ppq, out one, meter)) return null;
            }

            if (one[0].TieId >= 0) ties.Add(one[0].TieId);
            count += lengths?.Length ?? 1;
            if (count > StructuredMidiNotes.MaximumNotes) return null;
            read.Add((entry, one[0].Bar, lengths));
        }

        int tie = 0;
        List<(int Index, string Entry, int Bar, string Text)> made = new(count);
        for (int index = 0; index < read.Count; index++)
        {
            (string entry, int bar, long[]? lengths) = read[index];
            if (lengths is null)
            {
                made.Add((index, entry, bar, entry));
                continue;
            }

            string mark = string.Empty;
            if (!HasTie(entry))
            {
                while (ties.Contains(tie)) tie++;
                if (tie > MaximumTie) return null;
                mark = ";tie=" + Number(tie++);
            }

            for (int i = 0; i < lengths.Length; i++) made.Add((index, entry, bar + i, Piece(entry, i, lengths, ppq) + mark));
        }

        return made;
    }

    /// <summary>Whether an entry is a note that is only wrong because it ends after its bar.</summary>
    /// <param name="entry">One entry.</param>
    /// <param name="ppq">The ticks of a quarter note.</param>
    /// <param name="meter">The bars of the clip.</param>
    /// <returns>True for such a note.</returns>
    public static bool Is(string entry, int ppq, ClipBars meter) =>
        !StructuredMidiNotes.TryParse(entry, ppq, out _, meter) && Tied(entry, ppq, meter) is not null;

    // the lengths of the pieces of an entry, in ticks: at least two, or null when it is not a note over a bar line
    private static long[]? Lengths(string entry, int ppq, ClipBars meter, int most)
    {
        string[] fields = Fields(entry);
        if (fields.Length < 5 || !int.TryParse(fields[0], NumberStyles.None, CultureInfo.InvariantCulture, out int bar) || bar is < 1 or > 1_000_000) return null;
        if (Ticks(fields[1], ppq) is not { } start || Ticks(fields[2], ppq) is not { } left || left < 1) return null;
        long room = BarTicks(meter, bar, ppq) - start;
        if (room < 1 || left <= room) return null;
        List<long> lengths = [];
        while (left > 0)
        {
            if (lengths.Count >= most || bar + lengths.Count > 1_000_000) return null;
            long take = Math.Min(left, lengths.Count == 0 ? room : BarTicks(meter, bar + lengths.Count, ppq));
            lengths.Add(take);
            left -= take;
        }

        return [.. lengths];
    }

    private static string Piece(string entry, int index, long[] lengths, int ppq)
    {
        string[] fields = Fields(entry);
        int bar = int.Parse(fields[0], NumberStyles.None, CultureInfo.InvariantCulture) + index;   // Lengths read it
        fields[0] = Number(bar);
        if (index > 0) fields[1] = "0";
        fields[2] = Text(lengths[index], ppq);
        int marks = entry.IndexOf(';', StringComparison.Ordinal);
        return string.Join(':', fields) + (marks < 0 ? string.Empty : entry[marks..]);
    }

    private static string[] Fields(string entry)
    {
        int marks = entry.IndexOf(';', StringComparison.Ordinal);
        return (marks < 0 ? entry : entry[..marks]).Split(':');
    }

    private static bool HasTie(string entry) => Fields(entry).Length == 9 || entry.Contains(";tie=", StringComparison.Ordinal);

    // as StructuredMidiNotes rounds it
    private static long BarTicks(ClipBars meter, int bar, int ppq) => (long)Math.Round(meter.Beats(bar) * ppq);

    // whole ticks, or beats with up to six decimals; at most a thousand million beats, so nothing here overflows
    private static long? Ticks(string text, int ppq)
    {
        if (ppq != StructuredMidiNotes.MicrobeatsPerBeat) return Whole(text);
        int dot = text.IndexOf('.', StringComparison.Ordinal);
        string whole = dot < 0 ? text : text[..dot], fraction = dot < 0 ? string.Empty : text[(dot + 1)..];
        if ((dot >= 0 && fraction.Length is 0 or > 6) || (whole.Length > 1 && whole[0] == '0') || Whole(whole) is not { } beats) return null;
        if (fraction.Any(c => !char.IsAsciiDigit(c))) return null;
        return (beats * ppq) + (fraction.Length == 0 ? 0 : Whole(fraction.PadRight(6, '0')));
    }

    private static long? Whole(string text) =>
        text.Length <= 10 && long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out long number) ? number : null;

    private static string Text(long ticks, int ppq)
    {
        long part = ppq == StructuredMidiNotes.MicrobeatsPerBeat ? ticks % ppq : 0;
        if (part == 0) return Number(ppq == StructuredMidiNotes.MicrobeatsPerBeat ? ticks / ppq : ticks);
        return Number(ticks / ppq) + "." + part.ToString("D6", CultureInfo.InvariantCulture).TrimEnd('0');
    }

    private static string Number(long number) => number.ToString(CultureInfo.InvariantCulture);
}
