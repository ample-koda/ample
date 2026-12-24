using Ample.Tracker.Text;

namespace Ample.Tracker;

public sealed partial class TrackerTextMap
{
    private readonly Dictionary<int, TextSection> byNumber = [];
    private int lines;

    /// <summary>Makes it for a text and its statements.</summary>
    internal TrackerTextMap(string text, List<TextSection> sections, TrackerFormat format)
    {
        Text = text;
        Sections = sections;
        Format = format;
        foreach (TextSection s in sections)
        {
            int kind = KindOf(s.Keyword);
            if (kind < 0 || s.Result is null || s.Result.Number < 0) continue;
            int key = kind * 100000 + s.Result.Number;
            if (!byNumber.ContainsKey(key)) byNumber[key] = s;
        }
    }

    /// <summary>The text.</summary>
    internal string Text { get; }

    //js-skip
    /// <summary>Gets the bytes this map holds, about: its text, and an object for each section and row.</summary>
    public long Size => (2L * Text.Length) + (160L * Text.AsSpan().Count('\n')) + (400L * Sections.Count);

    /// <summary>Its statements in order.</summary>
    internal List<TextSection> Sections { get; }

    /// <summary>The format it was read for.</summary>
    internal TrackerFormat Format { get; }

    private static int KindOf(string keyword) => keyword switch
    {
        "pattern" => 0,
        "instrument" => 1,
        "sample" => 2,
        "sequence" => 3,
        "channel" => 4,
        "tuning" => 5,
        "plugin" => 6,
        "raw-periods" => 7,
        _ => -1,
    };

    /// <summary>The statement with a first word and a number as it is written; null when there is none.</summary>
    internal TextSection? Find(string keyword, int number)
    {
        int key = KindOf(keyword) * 100000 + number;
        return byNumber.GetValueOrDefault(key);
    }

    /// <summary>The first statement with this first word.</summary>
    internal TextSection? First(string keyword)
    {
        foreach (TextSection s in Sections)
        {
            if (s.Keyword == keyword) return s;
        }

        return null;
    }

    private static TextSpan? SpanOf(TextSection? s) => s is null ? null : new TextSpan(s.Start, s.End - s.Start);

    /// <inheritdoc/>
    public partial int LineOfRow(int pattern, int row)
    {
        TextSection? s = Find("pattern", pattern);
        if (s is null || row < 0 || row >= s.Result!.RowLines.Length || s.Result.RowLines[row] < 0) return -1;
        return s.Line + s.Result.RowLines[row];
    }

    /// <inheritdoc/>
    public partial TextSpan? SpanOfRow(int pattern, int row)
    {
        TextSection? s = Find("pattern", pattern);
        if (s is null || row < 0 || row >= s.Result!.RowStarts.Length || s.Result.RowStarts[row] < 0) return null;
        int from = s.Result.RowStarts[row], to = Lexer.LineEnd(s.Text, from), brace = s.Text.IndexOf('}', from);
        if (brace >= 0 && brace < to && to == s.Text.Length && s.Closed) to = brace;
        while (to > from && Lexer.IsSpace(s.Text[to - 1])) to--;
        return new TextSpan(s.Start + from, to - from);
    }

    /// <inheritdoc/>
    public partial TextSpan? SpanOfCell(int pattern, int row, int channel, TrackerColumn column)
    {
        TextSpan? span = SpanOfRow(pattern, row);
        if (span is null) return null;
        RowWords words = RowText.Read(Text, span.Value.Start, span.Value.Start + span.Value.Length);
        foreach (CellWords cell in words.Cells)
        {
            if (cell.Channel != channel) continue;
            int at = cell.From + 1 + Math.Min((int)column, 3);
            if (at >= cell.To) return null;
            Word w = words.Words[at];
            bool parameter = words.Words[cell.From + 1].Value is "PC" or "PCs";
            if (column == TrackerColumn.Effect && !parameter) return new TextSpan(w.Start, 1);
            if (column == TrackerColumn.Param && !parameter) return new TextSpan(w.Start + 1, w.End - w.Start - 1);
            return new TextSpan(w.Start, w.End - w.Start);
        }

        return null;
    }

    /// <inheritdoc/>
    public partial TextSpan? SpanOfPattern(int number) => SpanOf(Find("pattern", number));

    /// <inheritdoc/>
    public partial TextSpan? SpanOfInstrument(int number) => SpanOf(Find("instrument", number));

    /// <inheritdoc/>
    public partial TextSpan? SpanOfSample(int number) => SpanOf(Find("sample", number));

    /// <inheritdoc/>
    public partial TextSpan? SpanOfSequence(int number) => SpanOf(Find("sequence", number + 1));

    /// <inheritdoc/>
    public partial TextSpan? SpanOfChannel(int number) => SpanOf(Find("channel", number));

    /// <summary>The statement that a place is in, or null.</summary>
    internal TextSection? SectionAt(int offset)
    {
        int low = 0, high = Sections.Count - 1;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            TextSection s = Sections[middle];
            if (offset < s.Start) high = middle - 1;
            else if (offset > s.End) low = middle + 1;
            else return s;
        }

        return null;
    }

    /// <inheritdoc/>
    public partial TrackerPlace PlaceAt(int offset)
    {
        offset = Math.Clamp(offset, 0, Text.Length);
        TextSection? s = SectionAt(offset);
        int from = s is null ? 0 : s.Start, line = (s is null ? 1 : s.Line) + Lexer.CountLines(Text, from, offset);
        int start = offset == 0 ? -1 : Text.LastIndexOf('\n', offset - 1);
        TrackerPlace place = new TrackerPlace(line, offset - start);
        if (s is null || s.Result is null) return place;
        SectionResult r = s.Result;
        if (s.Keyword == "pattern")
        {
            place = place with { Pattern = r.Number };
            for (int row = 0; row < r.RowLines.Length; row++)
            {
                if (r.RowLines[row] < 0 || s.Line + r.RowLines[row] != line || offset < s.Start + r.RowStarts[row]) continue;
                return place with { Row = row, Channel = ChannelAt(s.Start + r.RowStarts[row], offset) };
            }

            return place;
        }

        if (s.Keyword != "sequence") return place with { Field = r.Number >= 0 ? $"{s.Keyword} {r.Number}" : s.Keyword };
        for (int i = 0; i < r.Orders.Count; i++)
        {
            if (offset >= s.Start + r.Orders[i].Start && offset <= s.Start + r.Orders[i].End) return place with { Field = "sequence", Sequence = r.Number - 1, Order = i };
        }

        return place with { Field = "sequence", Sequence = r.Number - 1 };
    }

    // The channel of the cell that a place of a row is in, or -1.
    private int ChannelAt(int start, int offset)
    {
        RowWords row = RowText.Read(Text, start, Lexer.LineEnd(Text, start));
        int found = -1;
        foreach (CellWords cell in row.Cells)
        {
            if (offset >= row.Words[cell.From].Start && cell.Channel > 0) found = cell.Channel;
        }

        return found;
    }

    /// <inheritdoc/>
    public partial int Lines => lines == 0 ? Counted() : lines;

    private int Counted()
    {
        lines = 1 + Lexer.CountLines(Text, 0, Text.Length);
        return lines;
    }
}
