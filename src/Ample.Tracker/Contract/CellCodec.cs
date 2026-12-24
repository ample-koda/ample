namespace Ample.Tracker;

/// <summary>The one reader and writer of cells: used by the parser, the edits, the clipboard, hover and completion.</summary>
public static partial class CellCodec
{
    /// <summary>Reads the columns of a cell, without its channel number.</summary>
    /// <param name="text">The text, for example <c>C-5 01 v64 G04</c>.</param>
    /// <param name="format">The format whose letters hold.</param>
    /// <param name="cell">The cell; the columns that could be read when the result is not null.</param>
    /// <returns>Null, or what is wrong; its place gives the column inside <paramref name="text"/>.</returns>
    public static partial TrackerIssue? ReadCell(string text, TrackerFormat format, out TrackerCell cell);

    /// <summary>Writes the columns of a cell; the ones after the last one in use are left out.</summary>
    /// <param name="cell">The cell.</param>
    /// <param name="format">The format whose letters hold.</param>
    /// <returns>The text; empty for an empty cell.</returns>
    public static partial string WriteCell(TrackerCell cell, TrackerFormat format);

    /// <summary>The name of a note, <c>C-5</c>, or one of the signs <c>===</c>, <c>^^^</c>, <c>~~~</c>, <c>...</c>.</summary>
    /// <param name="note">The note byte.</param>
    /// <returns>Three characters.</returns>
    public static partial string NoteName(byte note);

    /// <summary>Reads the name of a note, also in the lower case.</summary>
    /// <param name="text">Three characters.</param>
    /// <returns>The note byte, or -1.</returns>
    public static partial int NoteOf(string text);

    /// <summary>Writes a selection as text: a first line <c>tracker-cells FORMAT ROWS CHANNELS COLUMNS</c>, then rows as in a pattern,
    /// from row 0 and channel 1.</summary>
    /// <param name="module">The module.</param>
    /// <param name="selection">The block.</param>
    /// <returns>The text.</returns>
    public static partial string WriteBlock(TrackerModule module, TrackerSelection selection);

    /// <summary>Reads a block that <see cref="WriteBlock"/> or OpenMPT made.</summary>
    /// <param name="text">The text.</param>
    /// <param name="format">The format that the cells are wanted in.</param>
    /// <returns>The block, or null when the text is none.</returns>
    public static partial TrackerCellBlock? ReadBlock(string text, TrackerFormat format);
}

/// <summary>Cells off a pattern, row by row, and the columns that were taken along (n, i, v, e, p).</summary>
public sealed record TrackerCellBlock(int Rows, int Channels, string Fields, IReadOnlyList<TrackerCell> Cells);
