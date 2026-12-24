using Ample.Tracker;

namespace Ample.Language;

/// <summary>
/// The body of <c>source { }</c> as an editor sees it: the text of the module without the indent of the song, and the way between a line and column of the song and a place in that
/// text. Lines and columns count from 0 here.
/// </summary>
internal sealed class TrackerSource
{
    private readonly int[] starts;
    private readonly int[] strips;

    private TrackerSource(BlockNode block, int firstLine, string text, int[] starts, int[] strips)
    {
        Block = block;
        FirstLine = firstLine;
        Text = text;
        this.starts = starts;
        this.strips = strips;
    }

    /// <summary>Gets the block.</summary>
    public BlockNode Block { get; }

    /// <summary>Gets the line of the song on which the text begins.</summary>
    public int FirstLine { get; }

    /// <summary>Gets the line of the song behind the text.</summary>
    public int EndLine => FirstLine + starts.Length;

    /// <summary>Gets the text, with a line feed between two lines.</summary>
    public string Text { get; }

    /// <summary>The body of a block, or null when it has none between braces.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="block">The block.</param>
    /// <returns>The body.</returns>
    public static TrackerSource? Of(AmpleDocument doc, BlockNode block)
    {
        if (block.Type != "tracker") return null;
        Parameter? body = block.Parameters.LastOrDefault(p => p.Name == "source");
        if (body is null || !RawBodies.IsWritten(block.Type, body)) return null;
        int first = body.Line + 1, last = Math.Min(body.EndLine, doc.Lines.Count - 1);
        // the closing brace is not part of the text; a body that is not closed ends with its last line
        if (last > body.Line && doc.Lines[last].Trim() == "}" && Indent(doc.Lines[last]) == body.BodyIndent - 2) last--;
        int count = Math.Max(0, last - first + 1);
        int[] starts = new int[count], strips = new int[count];
        List<string> lines = [];
        int at = 0;
        for (int i = 0; i < count; i++)
        {
            string raw = doc.Lines[first + i];
            strips[i] = Math.Min(body.BodyIndent, Indent(raw));
            starts[i] = at;
            lines.Add(raw[strips[i]..]);
            at += raw.Length - strips[i] + 1;
        }

        return new TrackerSource(block, first, string.Join('\n', lines), starts, strips);
    }

    /// <summary>Whether a line of the song belongs to the text.</summary>
    /// <param name="line">The line.</param>
    /// <returns>True when it does.</returns>
    public bool Holds(int line) => line >= FirstLine && line < EndLine;

    /// <summary>The place in the text of a place in the song.</summary>
    /// <param name="line">The line, one of this text.</param>
    /// <param name="column">The column.</param>
    /// <returns>The place in <see cref="Text"/>.</returns>
    public int Offset(int line, int column)
    {
        int i = line - FirstLine, end = i + 1 < starts.Length ? starts[i + 1] - 1 : Text.Length;
        return Math.Clamp(starts[i] + column - strips[i], starts[i], end);
    }

    /// <summary>The place in the song of a place in the text.</summary>
    /// <param name="offset">The place in <see cref="Text"/>.</param>
    /// <returns>The line and the column.</returns>
    public (int Line, int Column) InSong(int offset)
    {
        if (starts.Length == 0) return (FirstLine, 0);
        int i = Array.BinarySearch(starts, offset);
        if (i < 0) i = Math.Max(0, ~i - 1);
        return (FirstLine + i, offset - starts[i] + strips[i]);
    }

    /// <summary>A span of the text as a place in the song; it ends with the line on which it begins.</summary>
    /// <param name="span">The span.</param>
    /// <returns>The place, counted from 1.</returns>
    public Location At(TextSpan span)
    {
        (int line, int column) = InSong(span.Start);
        int stop = Text.IndexOf('\n', span.Start), length = Math.Min(span.Length, (stop < 0 ? Text.Length : stop) - span.Start);
        return new Location(line + 1, column + 1, column + 1 + Math.Max(0, length));
    }

    private static int Indent(string line) => line.Length - line.TrimStart().Length;
}
