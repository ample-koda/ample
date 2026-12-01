using System.Globalization;

namespace Ample.Stairway;

/// <summary>One note of the piano roll: bar (1-based), beat in the bar (0-based, quarter notes), length in beats, MIDI pitch and velocity (1-127).</summary>
public sealed record RollNote(int Bar, double Beat, double Length, int Pitch, int Velocity);

/// <summary>
/// The compact notes text of a midi-clip or a sequencer notes row: entries `bar:beat:length:pitch:velocity` separated by white space
/// (twin of web/lib/notes-model.mjs and of StructuredMidiNotes in Ample.Language). Only the plain five-field form is read as a note;
/// every other entry (channel/bank/program fields, a tie id, `;key=value` extensions, anything this reader does not understand) is
/// returned in <c>Unread</c> exactly as written, and <see cref="Format"/> writes it back, so nothing is lost.
/// </summary>
public static class NotesText
{
    private const int MaxDecimals = 6;

    /// <summary>Reads a notes text. Surrounding quotes are dropped (the engine trims them as well).</summary>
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

    /// <summary>The start of a note in beats from the start of bar 1.</summary>
    public static double Start(RollNote n, double beatsPerBar) => ((n.Bar - 1) * beatsPerBar) + n.Beat;

    /// <summary>The text of one note.</summary>
    public static string Entry(RollNote n) =>
        string.Join(
            ":",
            n.Bar.ToString(CultureInfo.InvariantCulture),
            Number(n.Beat),
            Number(n.Length),
            n.Pitch.ToString(CultureInfo.InvariantCulture),
            n.Velocity.ToString(CultureInfo.InvariantCulture));

    /// <summary>A time value with at most six decimals and no trailing zeros ("0.5", "2", never "-0").</summary>
    public static string Number(double value)
    {
        double rounded = Math.Round(value, MaxDecimals, MidpointRounding.AwayFromZero);
        if (rounded == 0) rounded = 0;   // turns -0 into 0
        return rounded.ToString("0.######", CultureInfo.InvariantCulture);
    }

    private static RollNote? TryRead(string entry)
    {
        if (entry.Contains(';')) return null;   // extensions: kept as written
        string[] f = entry.Split(':');
        if (f.Length != 5) return null;   // channel/bank/program/tie forms and anything else: kept as written
        if (!int.TryParse(f[0], NumberStyles.None, CultureInfo.InvariantCulture, out int bar) || bar is < 1 or > 1_000_000) return null;
        if (!TryTime(f[1], out double beat) || !TryTime(f[2], out double length) || length <= 0) return null;
        if (!int.TryParse(f[3], NumberStyles.None, CultureInfo.InvariantCulture, out int pitch) || pitch is < 0 or > 127) return null;
        if (!int.TryParse(f[4], NumberStyles.None, CultureInfo.InvariantCulture, out int velocity) || velocity is < 1 or > 127) return null;
        return new RollNote(bar, beat, length, pitch, velocity);
    }

    /// <summary>A plain decimal: digits, optionally a dot and one to six digits (the engine's microbeat form). No sign, no exponent.</summary>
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
