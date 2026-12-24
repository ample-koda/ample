using Ample.Tracker.Foundations;
using Ample.Tracker.Text;

namespace Ample.Tracker.Editing;

/// <summary>Changes single cells, and blocks that are pasted.</summary>
internal static class CellEdits
{
    /// <summary>A cell with nothing in it.</summary>
    internal static readonly TrackerCell Nothing = new TrackerCell(0, 0, VolumeCommand.None, 0, TrackerEffect.None, 0);

    /// <summary>A place for a sentence.</summary>
    internal static TrackerPlace At(int pattern, int row, int channel) => TrackerPlace.None with { Pattern = pattern, Row = row, Channel = channel };

    private static List<Word> Words(string text)
    {
        List<Word> words = [];
        foreach (string part in text.Split(' '))
        {
            if (part.Length > 0) words.Add(new Word(WordKind.Word, 0, 0, part, false));
        }

        return words;
    }

    /// <summary>A cell of its text; null and refused when it is not good.</summary>
    internal static TrackerCell? Read(EditState state, string text, TrackerPlace place)
    {
        List<Word> words = Words(text);
        CellRead read = CellText.Read(words, 0, words.Count, state.Format);
        if (read.Code.Length == 0) return read.Cell;
        state.Refuse("AMP7093", read.Message, place);
        return null;
    }

    private static bool IsThere(EditState state, int pattern, int row, int channel)
    {
        TrackerPattern? p = state.Pattern(pattern);
        return p is not null && state.HasRow(p, row) && state.HasChannel(channel);
    }

    private static string Column(string? text, string now, string nothing) => text is null ? now : text.Trim().Length == 0 ? nothing : text.Trim();

    /// <summary>Sets columns of a cell; null leaves one, an empty text clears it.</summary>
    internal static void Set(EditState state, int pattern, int row, int channel, string? note, string? instrument, string? volume, string? effect)
    {
        if (!IsThere(state, pattern, row, channel)) return;
        TrackerPattern p = state.Now.Patterns[pattern];
        int at = row * p.Channels + channel - 1;
        TrackerCell now = p.Cells[at];
        string[] columns = ["...", "..", "...", "..."];
        List<Word> words = Words(CellText.Write(now, state.Format));
        for (int i = 0; i < words.Count; i++) columns[i] = words[i].Value;
        int asked = note is null ? now.Note : CellText.NoteOf(Column(note, "...", "..."));
        if (note is not null && TrackerNote.IsParameter((byte)Math.Max(0, asked)) != TrackerNote.IsParameter(now.Note))
        {
            // The numbers of a parameter cell mean something else than the columns of a note.
            columns = ["...", "..", "...", "..."];
        }

        string text = $"{Column(note, columns[0], "...")} {Column(instrument, columns[1], "..")} {Column(volume, columns[2], "...")} {Column(effect, columns[3], "...")}";
        TrackerCell? made = Read(state, text, At(pattern, row, channel));
        if (made is null) return;
        TrackerCell[] cells = [.. p.Cells];
        cells[at] = made.Value;
        state.SetCells(pattern, cells);
    }

    /// <summary>Sets whole cells.</summary>
    internal static void SetMany(EditState state, ReadOnlySpan<TrackerCellText> all)
    {
        for (int i = 0; i < all.Length && !state.Refused; i++)
        {
            if (!IsThere(state, all[i].Pattern, all[i].Row, all[i].Channel)) return;
            TrackerCell? made = Read(state, all[i].Text, At(all[i].Pattern, all[i].Row, all[i].Channel));
            if (made is null) return;
            TrackerPattern p = state.Now.Patterns[all[i].Pattern];
            TrackerCell[] cells = [.. p.Cells];
            cells[all[i].Row * p.Channels + all[i].Channel - 1] = made.Value;
            state.SetCells(all[i].Pattern, cells);
        }
    }

    /// <summary>Writes a note as a keyboard gives it and moves on.</summary>
    internal static void Type(EditState state, int pattern, int row, int channel, string note, int instrument, string? volume, int jump)
    {
        if (!state.Within("The instrument", instrument, 0, 255)) return;
        int n = CellText.NoteOf(note.Trim());
        if (n < 1 || TrackerNote.IsParameter((byte)n))
        {
            state.Bad($"{note} is no note. Notes are C-0 to B-9, === is key off, ^^^ cut, ~~~ fade.");
            return;
        }

        bool real = TrackerNote.IsNote((byte)n);
        Set(state, pattern, row, channel, note, real && instrument > 0 ? Num.Text(instrument) : null, volume, null);
        if (state.Refused) return;
        int next = Math.Clamp(row + jump, 0, state.Now.Patterns[pattern].Rows - 1);
        state.Selection = new TrackerSelection(pattern, next, channel, TrackerColumn.Note, next, channel, TrackerColumn.Note);
    }

    // Whether a pasted column goes in: overwrite always, mix only where nothing is, mix-it where something is pasted.
    private static bool Goes(string mode, bool under, bool over) => mode == "mix" ? !under : mode != "mix-it" || over;

    /// <summary>A cell with columns of another one over it.</summary>
    internal static TrackerCell Over(TrackerCell under, TrackerCell over, string fields, string mode)
    {
        if (TrackerNote.IsParameter(under.Note) || TrackerNote.IsParameter(over.Note))
        {
            // The columns of a parameter belong together.
            bool whole = fields.Contains('n') && Goes(mode, !CellText.IsEmpty(under), !CellText.IsEmpty(over));
            return whole ? over : under;
        }

        bool note = fields.Contains('n') && Goes(mode, under.Note != 0, over.Note != 0);
        bool instrument = fields.Contains('i') && Goes(mode, under.Instrument != 0, over.Instrument != 0);
        bool volume = fields.Contains('v') && Goes(mode, under.VolumeCommand != VolumeCommand.None, over.VolumeCommand != VolumeCommand.None);
        bool hasUnder = under.Effect != TrackerEffect.None || under.Param != 0, hasOver = over.Effect != TrackerEffect.None || over.Param != 0;
        bool effect = fields.Contains('e') && Goes(mode, hasUnder, hasOver), param = fields.Contains('p') && Goes(mode, hasUnder, hasOver);
        return new TrackerCell(
            note ? over.Note : under.Note, instrument ? over.Instrument : under.Instrument, volume ? over.VolumeCommand : under.VolumeCommand, volume ? over.Volume : under.Volume,
            effect ? over.Effect : under.Effect, param ? over.Param : under.Param);
    }

    /// <summary>Writes a block with its first cell at a place.</summary>
    internal static void Paste(EditState state, int pattern, int row, int channel, string block, string mode, string fields)
    {
        if (!IsThere(state, pattern, row, channel) || state.Choice("How to paste", mode, ["overwrite", "mix", "mix-it", "flood", "insert"]) < 0) return;
        TrackerCellBlock? b = CellBlocks.Read(block, state.Format);
        if (b is null)
        {
            state.Bad("This text is no block of cells.");
            return;
        }

        string both = "";
        foreach (string f in new string[] { "n", "i", "v", "e", "p" })
        {
            if (fields.Contains(f, StringComparison.Ordinal) && b.Fields.Contains(f, StringComparison.Ordinal)) both += f;
        }

        if (both.Length == 0)
        {
            state.Bad("The columns are one or more of n, i, v, e and p, and the block has to have them.");
            return;
        }

        TrackerPattern p = state.Now.Patterns[pattern];
        TrackerCell[] cells = [.. p.Cells];
        int channels = Math.Min(b.Channels, p.Channels - channel + 1), last = mode == "flood" ? p.Rows - 1 : Math.Min(p.Rows - 1, row + b.Rows - 1);
        for (int c = 0; c < channels; c++)
        {
            int at = channel - 1 + c;
            for (int r = p.Rows - 1; r >= row && mode == "insert"; r--) cells[r * p.Channels + at] = r - b.Rows >= row ? cells[(r - b.Rows) * p.Channels + at] : Nothing;
            for (int r = row; r <= last; r++)
            {
                TrackerCell over = b.Cells[(r - row) % b.Rows * b.Channels + c];
                cells[r * p.Channels + at] = Over(cells[r * p.Channels + at], over, both, mode);
            }
        }

        state.SetCells(pattern, cells);
        state.Selection = new TrackerSelection(pattern, row, channel, TrackerColumn.Note, last, channel + channels - 1, TrackerColumn.Param);
    }
}
