using System.Globalization;
using System.Text;
using Ample.Tracker.Formats;
using Ample.Tracker.Foundations;

namespace Ample.Tracker.Text;

/// <summary>Blocks of cells as text, for the clipboard: AMPLE's own form and that of OpenMPT.</summary>
internal static class CellBlocks
{
    private const string First = "tracker-cells";
    private const string MptFirst = "ModPlug Tracker ";

    /// <summary>The columns that a selection takes along from a channel; those between its first and its last column in all
    /// channels.</summary>
    internal static string Fields(TrackerSelection s)
    {
        if (s.Channel1 != s.Channel2) return "nivep";
        const string all = "nivep";
        int from = (int)s.Column1, to = (int)s.Column2;
        return from <= to ? all.Substring(from, to - from + 1) : all.Substring(to, from - to + 1);
    }

    /// <summary>Whether a column of a channel is in a selection.</summary>
    internal static bool Takes(TrackerSelection s, int channel, TrackerColumn column)
    {
        if (channel < s.Channel1 || channel > s.Channel2) return false;
        if (channel == s.Channel1 && column < s.Column1) return false;
        return channel != s.Channel2 || column <= s.Column2;
    }

    /// <summary>A selection with its first corner above and left of the second, inside a pattern.</summary>
    internal static TrackerSelection Sorted(TrackerSelection s, int rows, int channels)
    {
        bool turn = s.Channel1 > s.Channel2 || (s.Channel1 == s.Channel2 && s.Column1 > s.Column2);
        int left = turn ? s.Channel2 : s.Channel1, right = turn ? s.Channel1 : s.Channel2;
        TrackerColumn from = turn ? s.Column2 : s.Column1, to = turn ? s.Column1 : s.Column2;
        if (right > channels) to = TrackerColumn.Param;
        if (left < 1) from = TrackerColumn.Note;
        return new TrackerSelection(
            s.Pattern, Math.Clamp(Math.Min(s.Row1, s.Row2), 0, rows - 1), Math.Clamp(left, 1, channels), from, Math.Clamp(Math.Max(s.Row1, s.Row2), 0, rows - 1),
            Math.Clamp(right, 1, channels), to);
    }

    /// <summary>A cell with only the columns of a selection.</summary>
    internal static TrackerCell Cut(TrackerSelection s, int channel, TrackerCell c) => new TrackerCell(
        Takes(s, channel, TrackerColumn.Note) ? c.Note : (byte)0,
        Takes(s, channel, TrackerColumn.Instrument) ? c.Instrument : (byte)0,
        Takes(s, channel, TrackerColumn.Volume) ? c.VolumeCommand : VolumeCommand.None,
        Takes(s, channel, TrackerColumn.Volume) ? c.Volume : (ushort)0,
        Takes(s, channel, TrackerColumn.Effect) ? c.Effect : TrackerEffect.None,
        Takes(s, channel, TrackerColumn.Param) ? c.Param : (ushort)0);

    /// <summary>A selection as text.</summary>
    internal static string Write(TrackerModule m, TrackerSelection selection)
    {
        TrackerPattern p = m.Patterns[Math.Clamp(selection.Pattern, 0, m.Patterns.Length - 1)];
        TrackerSelection s = Sorted(selection, p.Rows, p.Channels);
        int rows = s.Row2 - s.Row1 + 1, channels = s.Channel2 - s.Channel1 + 1;
        TrackerCell[] cells = new TrackerCell[rows * channels];
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < channels; c++) cells[r * channels + c] = Cut(s, s.Channel1 + c, p.Cells[(s.Row1 + r) * p.Channels + s.Channel1 + c - 1]);
        }

        TrackerPattern part = new TrackerPattern(rows, channels, [.. cells]);
        TrackerFormat format = m.Profile.Format;
        StringBuilder text = new();
        text.Append(CultureInfo.InvariantCulture, $"{First} {TextWords.Formats[(int)format]} {Num.Text(rows)} {Num.Text(channels)} {Fields(s)}\n");
        int rowWidth = RowText.RowWidth(rows), channelWidth = RowText.ChannelWidth(part);
        for (int r = 0; r < rows; r++)
        {
            string line = RowText.Write(part, r, rowWidth, channelWidth, format);
            if (line.Length > 0) text.Append(line + "\n");
        }

        return text.ToString();
    }

    /// <summary>The cells of a text; null when it is no block.</summary>
    internal static TrackerCellBlock? Read(string text, TrackerFormat format)
    {
        string[] lines = text.Replace("\r", "", StringComparison.Ordinal).Split('\n');
        int first = 0;
        while (first < lines.Length && lines[first].Trim().Length == 0) first++;
        if (first == lines.Length) return null;
        if (lines[first].StartsWith(MptFirst, StringComparison.Ordinal)) return Mpt(lines, first, format);
        string[] head = lines[first].Trim().Split(' ');
        if (head.Length != 5 || head[0] != First) return null;
        int from = Array.IndexOf(TextWords.Formats, head[1]), rows = Num.Int(head[2], 0), channels = Num.Int(head[3], 0);
        if (from < 0 || rows < 1 || rows > ModelLimits.Rows || channels < 1 || channels > ModelLimits.Channels || head[4].Length == 0) return null;
        TrackerCell[] cells = new TrackerCell[rows * channels];
        for (int i = first + 1; i < lines.Length; i++)
        {
            RowWords row = RowText.Read(lines[i], 0, lines[i].Length);
            if (row.Row < 0 || row.Row >= rows) continue;
            foreach (CellWords c in row.Cells)
            {
                if (c.Channel < 1 || c.Channel > channels) continue;
                cells[row.Row * channels + c.Channel - 1] = Fit(CellText.Read(row.Words, c.From + 1, c.To, (TrackerFormat)from).Cell, format);
            }
        }

        return new TrackerCellBlock(rows, channels, head[4], cells);
    }

    // A cell in another format: what that format does not have is left out.
    private static TrackerCell Fit(TrackerCell c, TrackerFormat format)
    {
        if (!EffectLetters.Has(format, c.Effect) || (c.Effect == TrackerEffect.None && EffectLetters.IsNumbered(format))) c = c with { Effect = TrackerEffect.None, Param = 0 };
        if (!EffectLetters.HasVolume(format, c.VolumeCommand)) c = c with { VolumeCommand = VolumeCommand.None, Volume = 0 };
        else if (c.VolumeCommand != VolumeCommand.None && c.VolumeCommand != VolumeCommand.Raw) c = c with { Volume = (ushort)Math.Min(c.Volume, EffectLetters.VolumeMax(format, c.VolumeCommand)) };
        return c;
    }

    // OpenMPT's form: a line with the format in three letters, then rows in which every cell stands behind a bar with fixed columns:
    // note 3, instrument 2, volume 3, effect 3. A dot is nothing that is written, a space nothing that was copied.
    private static TrackerCellBlock? Mpt(string[] lines, int first, TrackerFormat format)
    {
        string kind = lines[first].Substring(MptFirst.Length, lines[first].Length - MptFirst.Length).Trim().ToLowerInvariant();
        TrackerFormat from = kind == "mod" ? TrackerFormat.Mod : kind == "s3m" ? TrackerFormat.S3m : kind == "xm" ? TrackerFormat.Xm : kind == "it" ? TrackerFormat.It : TrackerFormat.Mptm;
        List<string> rows = [];
        int channels = 0;
        for (int i = first + 1; i < lines.Length && rows.Count < ModelLimits.Rows; i++)
        {
            if (!lines[i].StartsWith('|')) break;
            rows.Add(lines[i]);
            channels = Math.Max(channels, Math.Min(ModelLimits.Channels, lines[i].Split('|').Length - 1));
        }

        if (rows.Count == 0 || channels == 0) return null;
        TrackerCell[] cells = new TrackerCell[rows.Count * channels];
        for (int r = 0; r < rows.Count; r++)
        {
            string[] parts = rows[r].Split('|');
            for (int c = 1; c < parts.Length && c <= channels; c++) cells[r * channels + c - 1] = Fit(MptCell(parts[c].PadRight(11), from), format);
        }

        return new TrackerCellBlock(rows.Count, channels, "nivep", cells);
    }

    private static TrackerCell MptCell(string text, TrackerFormat format)
    {
        string note = text.Substring(0, 3), instrument = text.Substring(3, 2), volume = text.Substring(5, 3), effect = text.Substring(8, 3);
        List<Word> words = [];
        if (note.StartsWith("PC", StringComparison.Ordinal))
        {
            Put(words, note.Trim(), "PC");
            Put(words, instrument, "..");
            Put(words, volume, "...");
            Put(words, effect, "...");
        }
        else
        {
            Put(words, CellText.NoteOf(note) < 0 ? "..." : note, "...");
            Put(words, instrument, "..");
            Put(words, volume, "...");
            Put(words, effect == " .." ? "..." : effect, "...");
        }

        return CellText.Read(words, 0, words.Count, format).Cell;
    }

    private static void Put(List<Word> words, string text, string nothing)
    {
        string word = text.Trim();
        bool empty = word.Length == 0 || word == "." || word == ".." || word == "...";
        words.Add(new Word(WordKind.Word, 0, 0, empty ? nothing : word, false));
    }
}
