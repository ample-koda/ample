using System.Globalization;
using Ample.Tracker;

namespace Ample.Serendipity.Tracker;

/// <summary>What a person fills in to find and replace cells, a box per column: empty for anything, a value, a range (<c>C-4..B-4</c>, <c>1..4</c>, <c>v20..40</c>,
/// <c>A00..A0F</c>), or a letter alone (<c>v</c>, <c>G</c>, <c>S8</c>). The twin of <c>web/lib/tracker-host/find-text.mjs</c>.</summary>
public static class TrackerFindText
{
    /// <summary>Reads what to find.</summary>
    /// <param name="note">The note box.</param>
    /// <param name="instrument">The instrument box.</param>
    /// <param name="volume">The volume box.</param>
    /// <param name="effect">The effect box.</param>
    /// <param name="problem">What is wrong, or null.</param>
    /// <returns>The question, or null.</returns>
    public static TrackerFind? Find(string note, string instrument, string volume, string effect, out string? problem)
    {
        problem = null;
        string? noteFrom = null, noteTo = null, volumeLetter = null, letter = null;
        int? from = null, to = null, volumeFrom = null, volumeTo = null, paramFrom = null, paramTo = null;
        (string low, string high) = Ends(note);
        if (low == "*") (low, high) = ("C-0", "B-9");
        if (low.Length > 0)
        {
            if (CellCodec.NoteOf(low) < 0 || CellCodec.NoteOf(high) < 0) problem = $"\"{note.Trim()}\" is no note. Write C-5, a range C-4..B-4, ===, or * for any note.";
            (noteFrom, noteTo) = (low.ToUpperInvariant(), high.ToUpperInvariant());
        }

        (low, high) = Ends(instrument);
        if (low == "*") (low, high) = ("1", "255");
        if (low.Length > 0 && problem is null)
        {
            (from, to) = (Whole(low, 255), Whole(high, 255));
            if (from is null || to is null || to < from) problem = $"\"{instrument.Trim()}\" is no instrument. Write 5, a range 1..4, or * for any.";
        }

        (low, high) = Ends(volume);
        if (low.Length > 0 && problem is null)
        {
            volumeLetter = low[..1].ToLowerInvariant();
            if (low.Length > 1)
            {
                volumeFrom = Whole(low[1..], 99);
                volumeTo = Whole(high.TrimStart(volumeLetter[0], char.ToUpperInvariant(volumeLetter[0])), 99);
            }

            if (!char.IsLetter(volumeLetter[0]) || (low.Length > 1 && (volumeFrom is null || volumeTo is null || volumeTo < volumeFrom)))
            {
                problem = $"\"{volume.Trim()}\" is no volume. Write v for any volume, v40, or v20..40.";
            }
        }

        (low, high) = Ends(effect);
        if (low.Length > 0 && problem is null)
        {
            (low, high) = (low.ToUpperInvariant(), high.ToUpperInvariant());
            letter = low[..1];
            if (low.Length == 2) letter = low;                                     // S8: a letter and the first digit
            if (low.Length == 3 && low[1..] != "XX")
            {
                paramFrom = Hex(low[1..]);
                paramTo = Hex(high.Length == 3 ? high[1..] : high);
                if (low[2] == 'X') (letter, paramFrom, paramTo) = (low[..2], 0, 0);
            }

            bool sub = letter.Length == 2 && Hex(letter[1..]) is null;
            if (low.Length > 3 || sub || (low.Length == 3 && low[1..] != "XX" && (paramFrom is null || paramTo is null || paramTo < paramFrom)))
            {
                problem = $"\"{effect.Trim()}\" is no effect. Write G for any G, G10, G10..G40, or S8 for every S8x.";
            }

            if (letter.Length == 2) (paramFrom, paramTo) = (null, null);
        }

        if (problem is null && noteFrom is null && from is null && volumeLetter is null && letter is null) problem = "Fill in what to find.";
        return problem is null ? new TrackerFind(noteFrom, noteTo, from, to, volumeLetter, volumeFrom, volumeTo, letter, paramFrom, paramTo) : null;
    }

    /// <summary>Reads what a found cell gets: empty leaves a column, a full stop empties it, <c>+12</c> or <c>-1</c> adds.</summary>
    /// <param name="note">The note box.</param>
    /// <param name="instrument">The instrument box.</param>
    /// <param name="volume">The volume box.</param>
    /// <param name="effect">The effect box; a number with a sign goes to the parameter.</param>
    /// <param name="format">The format of the module.</param>
    /// <param name="problem">What is wrong, or null.</param>
    /// <returns>The change, or null.</returns>
    public static TrackerReplace? Replace(string note, string instrument, string volume, string effect, TrackerFormat format, out string? problem)
    {
        (string? noteText, int noteDelta) = Part(note);
        (string? instrumentText, int instrumentDelta) = Part(instrument);
        (string? volumeText, int volumeDelta) = Part(volume);
        (string? effectText, int paramDelta) = Part(effect);
        problem = null;
        int? number = null;
        if (instrumentText is not null)
        {
            number = instrumentText.Length == 0 ? 0 : Whole(instrumentText, 255);
            if (number is null) problem = $"\"{instrument.Trim()}\" is no instrument from 1 to 255.";
        }

        string[] words = [noteText is { Length: > 0 } ? noteText : "...", "..", volumeText is { Length: > 0 } ? volumeText : "...", effectText is { Length: > 0 } ? effectText : "..."];
        problem ??= TrackerCells.Read(words, format, out _);
        bool nothing = noteText is null && instrumentText is null && volumeText is null && effectText is null && noteDelta == 0 && instrumentDelta == 0 && volumeDelta == 0 && paramDelta == 0;
        if (problem is null && nothing) problem = "Fill in what a found cell gets.";
        return problem is null ? new TrackerReplace(noteText, noteDelta, number, instrumentDelta, volumeText, volumeDelta, effectText, paramDelta) : null;
    }

    /// <summary>The cells that a question finds, for the number next to the button and for "Find next".</summary>
    /// <param name="module">The module.</param>
    /// <param name="find">The question.</param>
    /// <param name="selection">Only in here, or null.</param>
    /// <param name="pattern">Only in this pattern, or null.</param>
    /// <returns>The places, by pattern, row and channel.</returns>
    public static IReadOnlyList<(int Pattern, int Row, int Channel)> Matches(TrackerModule module, TrackerFind find, TrackerSelection? selection = null, int? pattern = null)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(find);
        List<(int, int, int)> found = [];
        for (int p = 0; p < module.Patterns.Length; p++)
        {
            if ((pattern ?? selection?.Pattern ?? p) != p) continue;
            TrackerPattern grid = module.Patterns[p];
            for (int i = 0; i < grid.Cells.Length; i++)
            {
                int row = i / grid.Channels, channel = (i % grid.Channels) + 1;
                if (selection is { } s && (row < s.Row1 || row > s.Row2 || channel < s.Channel1 || channel > s.Channel2)) continue;
                if (Fits(grid.Cells[i], find, module.Profile.Format)) found.Add((p, row, channel));
            }
        }

        return found;
    }

    private static bool Fits(TrackerCell cell, TrackerFind find, TrackerFormat format)
    {
        if (cell.IsEmpty || TrackerNote.IsParameter(cell.Note)) return false;
        if (find.NoteFrom is not null && (cell.Note < CellCodec.NoteOf(find.NoteFrom) || cell.Note > CellCodec.NoteOf(find.NoteTo ?? find.NoteFrom))) return false;
        if (find.InstrumentFrom is { } low && (cell.Instrument < low || cell.Instrument > (find.InstrumentTo ?? low))) return false;
        if (find.VolumeLetter is null && find.EffectLetter is null) return true;
        string[] words = TrackerCells.Words(cell, format);
        if (find.VolumeLetter is not null && (cell.VolumeCommand == VolumeCommand.None || words[2][..1] != find.VolumeLetter)) return false;
        if (find.VolumeFrom is { } quiet && (cell.Volume < quiet || cell.Volume > (find.VolumeTo ?? quiet))) return false;
        if (find.EffectLetter is not null && (cell.Effect == TrackerEffect.None || !words[3].StartsWith(find.EffectLetter, StringComparison.Ordinal))) return false;
        return find.ParamFrom is not { } small || (cell.Param >= small && cell.Param <= (find.ParamTo ?? small));
    }

    private static (string Low, string High) Ends(string text)
    {
        string trimmed = (text ?? "").Trim();
        int dots = trimmed.IndexOf("..", StringComparison.Ordinal);
        return dots <= 0 || trimmed == "..." ? (trimmed, trimmed) : (trimmed[..dots].Trim(), trimmed[(dots + 2)..].Trim());
    }

    // a text, or a number that is added
    private static (string? Text, int Delta) Part(string text)
    {
        string trimmed = (text ?? "").Trim();
        if (trimmed.Length == 0) return (null, 0);
        if (trimmed == ".") return ("", 0);
        bool signed = trimmed.Length > 1 && trimmed[0] is '+' or '-';
        return signed && int.TryParse(trimmed, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int delta) && Math.Abs((long)delta) <= 999 ? (null, delta) : (trimmed, 0);
    }

    private static int? Whole(string text, int most) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n <= most ? n : null;

    private static int? Hex(string text) => text.Length <= 2 && int.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int n) ? n : null;
}
