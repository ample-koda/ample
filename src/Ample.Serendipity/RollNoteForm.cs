using System.Globalization;
using System.Text.RegularExpressions;

namespace Ample.Serendipity;

/// <summary>
/// The small window of a note (a double click): pitch, start, length, velocity and the marks the text of a note knows: pan, fine pitch, release and cutoff. Pure: the fields it
/// shows, what its answers mean, and how a change of one note goes to the others of a selection.
/// </summary>
public static partial class RollNoteForm
{
    private static readonly (string Key, string Mark, string Label, int Min, int Max, int Unset)[] Marks =
    [
        ("pan", "pan", "Pan (-100 to 100)", -100, 100, 0),
        ("fine", "fine", "Fine pitch (cents)", -100, 100, 0),
        ("rel", "rel", "Release (ms, empty: the sound's own)", 0, 5000, -1),
        ("cut", "cut", "Cutoff (0 to 100)", 0, 100, 100),
        ("slide", "slide", "Slide (1: yes, 0: no)", 0, 1, 0),
        ("port", "port", "Portamento (ms)", 0, 2000, 0),
    ];

    private static readonly string[] Names = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];

    [GeneratedRegex(@"^([A-Ga-g])([#b]?)(-?\d+)$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex NameForm();

    /// <summary>The fields of the window for a note.</summary>
    /// <param name="note">The note.</param>
    /// <param name="grid">The bars.</param>
    /// <returns>The fields.</returns>
    public static IReadOnlyList<ToolField> Fields(RollItem note, RollBars grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        int bar = grid.BarOf(note.Start);
        double beat = note.Start - grid.Start(bar) + 1;
        List<ToolField> fields =
        [
            new("pitch", "Pitch", PitchNames.Shown(note.Pitch)),
            new("bar", "Bar", bar.ToString(CultureInfo.InvariantCulture)),
            new("beat", "Beat", Number(beat)),
            new("length", "Length (beats)", Number(note.Length)),
            new("velocity", "Velocity (1 to 127)", note.Velocity.ToString(CultureInfo.InvariantCulture)),
        ];
        foreach ((string key, string mark, string label, int _, int _, int unset) in Marks)
        {
            int value = NoteExpressionLane.Get(note.Marks, mark, unset);
            fields.Add(new ToolField(key, label, value == unset && unset < 0 ? string.Empty : value.ToString(CultureInfo.InvariantCulture)));
        }

        return fields;
    }

    private static string Number(double value) => Math.Round(value, 6).ToString("0.######", CultureInfo.InvariantCulture);

    /// <summary>Reads a pitch typed as a number (0 to 127) or a name in the style the Studio shows ("C5", "f#3").</summary>
    /// <param name="text">The text.</param>
    /// <param name="style">The style of the names, or null for the one that holds now.</param>
    /// <returns>The pitch, or null.</returns>
    public static int? ReadPitch(string? text, string? style = null)
    {
        string t = (text ?? string.Empty).Trim();
        if (int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number)) return number is >= 0 and <= 127 ? number : null;
        Match m = NameForm().Match(t);
        if (!m.Success) return null;
        int semitone = Array.IndexOf(Names, char.ToUpperInvariant(m.Groups[1].Value[0]).ToString());
        if (m.Groups[2].Value == "#") semitone++;
        else if (m.Groups[2].Value == "b") semitone--;
        int octave = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
        int pitch = ((octave + 1 - ((style ?? PitchNames.Style()) == PitchNames.C5 ? 1 : 0)) * 12) + semitone;
        return pitch is >= 0 and <= 127 ? pitch : null;
    }

    private static double? ReadNumber(IReadOnlyDictionary<string, string> values, string key) =>
        values.TryGetValue(key, out string? text) && double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double n) && double.IsFinite(n) ? n : null;

    /// <summary>The note that the answers of the window make of a note. An answer that does not read leaves its value as it was.</summary>
    /// <param name="before">The note.</param>
    /// <param name="values">The answers by key.</param>
    /// <param name="grid">The bars.</param>
    /// <returns>The new note.</returns>
    public static RollItem Read(RollItem before, IReadOnlyDictionary<string, string> values, RollBars grid)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(grid);
        RollItem n = before;
        if (values.TryGetValue("pitch", out string? p) && ReadPitch(p) is { } pitch) n = n with { Pitch = pitch };
        double? bar = ReadNumber(values, "bar"), beat = ReadNumber(values, "beat");
        if (bar is not null || beat is not null)
        {
            int barNumber = bar is { } b ? (int)Math.Clamp(Math.Round(b), 1, 100000) : grid.BarOf(before.Start);
            double inBar = beat is { } e ? Math.Max(1, e) - 1 : before.Start - grid.Start(grid.BarOf(before.Start));
            n = n with { Start = Math.Max(0, RollTies.Settle(grid.Start(barNumber) + inBar)) };
        }

        if (ReadNumber(values, "length") is { } length && length >= RollEdits.MinLength) n = n with { Length = RollTies.Settle(n.Start, length).Length };
        else n = n with { Length = RollTies.Settle(n.Start, n.Length).Length };
        if (ReadNumber(values, "velocity") is { } velocity) n = n with { Velocity = Math.Clamp((int)Math.Round(velocity), 1, 127) };
        string marks = n.Marks;
        foreach ((string key, string mark, string _, int min, int max, int unset) in Marks)
        {
            if (!values.TryGetValue(key, out string? text)) continue;
            if (text.Length == 0 && unset < 0)
            {
                marks = NoteExpressionLane.Set(marks, mark, unset, unset);
                continue;
            }

            if (ReadNumber(values, key) is { } value) marks = NoteExpressionLane.Set(marks, mark, Math.Clamp((int)Math.Round(value), min, max), unset);
        }

        return n with { Marks = marks };
    }

    /// <summary>What the change of one note means for another note of the selection: the pitch and the start move by the same amount, the other values that changed are taken as they are.</summary>
    /// <param name="other">The other note.</param>
    /// <param name="before">The note of the window as it was.</param>
    /// <param name="after">The note of the window as it is now.</param>
    /// <param name="grid">The bars.</param>
    /// <returns>The other note, changed.</returns>
    public static RollItem Carry(RollItem other, RollItem before, RollItem after, RollBars grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        RollItem n = other;
        if (after.Pitch != before.Pitch) n = n with { Pitch = Math.Clamp(other.Pitch + (after.Pitch - before.Pitch), 0, 127) };
        if (Math.Abs(after.Start - before.Start) > 1e-9) n = n with { Start = Math.Max(0, RollTies.Settle(other.Start + (after.Start - before.Start))) };
        if (Math.Abs(after.Length - before.Length) > 1e-9) n = n with { Length = after.Length };
        if (after.Velocity != before.Velocity) n = n with { Velocity = after.Velocity };
        string marks = n.Marks;
        foreach ((string _, string mark, string _, int _, int _, int unset) in Marks)
        {
            int was = NoteExpressionLane.Get(before.Marks, mark, unset), now = NoteExpressionLane.Get(after.Marks, mark, unset);
            if (was != now) marks = NoteExpressionLane.Set(marks, mark, now, unset);
        }

        return n with { Marks = marks };
    }
}
