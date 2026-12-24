using System.Globalization;
using System.Text;
using Ample.Tracker;

namespace Ample.Serendipity.Tracker;

/// <summary>Cells on the clipboard: AMPLE's own rows, which can also be pasted in the source or in a chat, and OpenMPT's form, in both directions. The twin of
/// <c>web/lib/tracker-host/clipboard.mjs</c>.</summary>
public static class TrackerClipboard
{
    /// <summary>The longest text that is looked at.</summary>
    public const int MostCharacters = 4 << 20;

    /// <summary>The selection (or the cell under the cursor) as text.</summary>
    /// <param name="grid">The grid.</param>
    /// <param name="module">The module.</param>
    /// <returns>The text.</returns>
    public static string Copy(TrackerGridModel grid, TrackerModule module)
    {
        ArgumentNullException.ThrowIfNull(grid);
        return CellCodec.WriteBlock(module, grid.Range(whole: false));
    }

    /// <summary>The selection as OpenMPT writes it, for its own Paste. An instrument over 99 has no place there and is left out.</summary>
    /// <param name="grid">The grid.</param>
    /// <param name="module">The module.</param>
    /// <returns>The text.</returns>
    public static string CopyForOpenMpt(TrackerGridModel grid, TrackerModule module)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(module);
        TrackerSelection s = grid.Range(whole: false);
        TrackerFormat format = module.Profile.Format;
        StringBuilder text = new();
        text.Append("ModPlug Tracker ").Append((format == TrackerFormat.Mptm ? "MPT" : TrackerCells.FormatNames[(int)format]).PadLeft(3)).Append("\r\n");
        for (int row = s.Row1; row <= s.Row2; row++)
        {
            for (int channel = s.Channel1; channel <= s.Channel2; channel++)
            {
                TrackerCell cell = TrackerCells.At(module, s.Pattern, row, channel);
                string[] words = TrackerCells.Words(cell, format);
                bool parameter = TrackerNote.IsParameter(cell.Note);
                TrackerColumn from = channel == s.Channel1 ? s.Column1 : TrackerColumn.Note, to = channel == s.Channel2 ? s.Column2 : TrackerColumn.Param;
                text.Append('|');
                text.Append(Part(TrackerColumn.Note, (words[0] + " ")[..3]));
                text.Append(Part(TrackerColumn.Instrument, words[1].Length == 2 ? words[1] : ".."));
                text.Append(Part(TrackerColumn.Volume, words[2] == "..." || words[2][0] == '?' ? " .." : words[2]));
                string effect = words[3].Length != 3 || (words[3][0] == '.' && !parameter) ? "..." : words[3];
                text.Append(Part(TrackerColumn.Effect, effect[..1])).Append(Part(TrackerColumn.Param, effect[1..]));

                string Part(TrackerColumn column, string what) => column < from || column > to ? new string(' ', what.Length) : what;
            }

            text.Append("\r\n");
        }

        return text.ToString();
    }

    /// <summary>Reads what is on the clipboard.</summary>
    /// <param name="text">The text.</param>
    /// <param name="format">The format of the module it goes in.</param>
    /// <param name="problem">Why it is no block of cells, or null.</param>
    /// <returns>The block, or null.</returns>
    public static TrackerCellBlock? Read(string? text, TrackerFormat format, out string? problem)
    {
        problem = null;
        if (string.IsNullOrWhiteSpace(text)) problem = "There is nothing on the clipboard.";
        else if (text.Length > MostCharacters) problem = "The text on the clipboard is too long for cells.";
        if (problem is not null) return null;
        TrackerCellBlock? block = CellCodec.ReadBlock(text!, format);
        if (block is null) problem = "The clipboard has no tracker cells.";
        return block;
    }

    /// <summary>Pastes at the cursor.</summary>
    /// <param name="grid">The grid.</param>
    /// <param name="module">The module.</param>
    /// <param name="text">What is on the clipboard.</param>
    /// <param name="mode">overwrite, mix, mix-it, flood or insert, as the command has them.</param>
    /// <returns>The state, its selection on what was pasted, and the command.</returns>
    public static TrackerGridStep Paste(TrackerGridModel grid, TrackerModule module, string? text, string mode = "overwrite")
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(module);
        if (!grid.Record) return new TrackerGridStep(grid, null, "Record is off, so nothing is changed.");
        if (Read(text, module.Profile.Format, out string? problem) is not { } block) return new TrackerGridStep(grid, null, problem!);
        TrackerPattern pattern = module.Patterns[grid.Pattern];
        TrackerSelection to = grid.Range();
        int row = grid.Selection is null ? grid.Row : to.Row1, channel = grid.Selection is null ? grid.Channel : to.Channel1;
        int rows = mode == "flood" ? pattern.Rows - row : Math.Min(block.Rows, pattern.Rows - row), channels = Math.Min(block.Channels, pattern.Channels - channel + 1);
        List<string> lost = [];
        if (mode != "flood" && block.Rows > rows) lost.Add(Count(block.Rows - rows, "row"));
        if (block.Channels > channels) lost.Add(Count(block.Channels - channels, "channel"));
        TrackerGridModel next = grid with
        {
            Row = row,
            Channel = channel,
            Nibble = 0,
            Selection = new TrackerSelection(grid.Pattern, row, channel, TrackerColumn.Note, row + rows - 1, channel + channels - 1, TrackerColumn.Param),
        };
        string status = lost.Count == 0 ? "" : $"{string.Join(" and ", lost)} did not fit in the pattern.";
        return new TrackerGridStep(next, new TrackerEditCommand.Paste(grid.Pattern, row, channel, text!, mode, block.Fields), status);
    }

    /// <summary>Pastes at the cursor and goes on in the patterns of the next orders.</summary>
    /// <param name="grid">The grid.</param>
    /// <param name="module">The module.</param>
    /// <param name="text">What is on the clipboard.</param>
    /// <returns>The state and one command for all patterns.</returns>
    public static TrackerGridStep PasteOverflow(TrackerGridModel grid, TrackerModule module, string? text)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(module);
        if (!grid.Record) return new TrackerGridStep(grid, null, "Record is off, so nothing is changed.");
        if (Read(text, module.Profile.Format, out string? problem) is not { } block) return new TrackerGridStep(grid, null, problem!);
        Dictionary<(int Pattern, int Row, int Channel), TrackerCell> cells = [];
        int pattern = grid.Pattern, order = grid.Order, row = grid.Row, done = 0;
        for (; done < block.Rows; done++, row++)
        {
            if (row >= module.Patterns[pattern].Rows)
            {
                order = TrackerGridModel.NextOrder(module, grid.Sequence, order, 1);
                if (order < 0) break;
                pattern = module.Sequences[grid.Sequence].Orders[order];
                row = 0;
            }

            for (int c = 0; c < block.Channels && grid.Channel + c <= module.Patterns[pattern].Channels; c++)
            {
                (int, int, int) at = (pattern, row, grid.Channel + c);
                TrackerCell under = cells.TryGetValue(at, out TrackerCell written) ? written : TrackerCells.At(module, pattern, row, grid.Channel + c);
                cells[at] = Merged(under, block.Cells[(done * block.Channels) + c], block.Fields);
            }
        }

        List<TrackerCellText> list = [];
        foreach (((int p, int r, int c), TrackerCell cell) in cells) list.Add(new TrackerCellText(p, r, c, CellCodec.WriteCell(cell, module.Profile.Format)));
        string status = done == block.Rows ? "" : $"{Count(block.Rows - done, "row")} did not fit: the order list ends here.";
        return new TrackerGridStep(grid with { Nibble = 0 }, new TrackerEditCommand.SetMany([.. list]), status);
    }

    // the columns that were copied over what is there
    private static TrackerCell Merged(TrackerCell under, TrackerCell over, string fields) => new(
        fields.Contains('n', StringComparison.Ordinal) ? over.Note : under.Note,
        fields.Contains('i', StringComparison.Ordinal) ? over.Instrument : under.Instrument,
        fields.Contains('v', StringComparison.Ordinal) ? over.VolumeCommand : under.VolumeCommand,
        fields.Contains('v', StringComparison.Ordinal) ? over.Volume : under.Volume,
        fields.Contains('e', StringComparison.Ordinal) ? over.Effect : under.Effect,
        fields.Contains('p', StringComparison.Ordinal) ? over.Param : under.Param);

    private static string Count(int n, string what) => $"{n.ToString(CultureInfo.InvariantCulture)} {what}{(n == 1 ? "" : "s")}";
}
