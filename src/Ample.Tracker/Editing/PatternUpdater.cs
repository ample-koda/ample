using Ample.Tracker.Foundations;
using Ample.Tracker.Text;

namespace Ample.Tracker.Editing;

/// <summary>Changes the rows of a pattern in its text, one by one.</summary>
internal sealed class PatternUpdater
{
    private readonly TextSection s;
    private readonly TrackerPattern old;
    private readonly TrackerPattern now;
    private readonly TrackerFormat before;
    private readonly TrackerFormat after;
    private readonly PatchList patches;
    private readonly string newline;
    private readonly int brace;
    private readonly int close;

    /// <summary>Makes it for the statement of a pattern.</summary>
    internal PatternUpdater(TextSection s, TrackerPattern old, TrackerPattern now, TrackerFormat before, TrackerFormat after, PatchList patches, string newline)
    {
        this.s = s;
        this.old = old;
        this.now = now;
        this.before = before;
        this.after = after;
        this.patches = patches;
        this.newline = newline;
        brace = PatternParser.Brace(s.Text);
        close = ClosingLine();
    }

    /// <summary>Whether the rows stand on lines of their own, between the brace and the closing brace.</summary>
    internal bool CanRows => close > 0;

    // The start of the line with the closing brace; -1 when there is none, or when there is a row behind the opening one.
    private int ClosingLine()
    {
        if (brace < 0) return -1;
        int end = Lexer.LineEnd(s.Text, brace), p = Lexer.SkipSpace(s.Text, brace + 1, end);
        if (p < end && s.Text[p] != '#') return -1;
        for (int at = end + 1; at < s.Text.Length; at = Lexer.LineEnd(s.Text, at) + 1)
        {
            p = Lexer.SkipSpace(s.Text, at, s.Text.Length);
            if (p < s.Text.Length && s.Text[p] == '}') return at;
        }

        return -1;
    }

    /// <summary>The first line, when it says something else.</summary>
    internal void Head(int from, int to)
    {
        if (SoundWriter.PatternHead(1, old) != SoundWriter.PatternHead(1, now))
        {
            patches.Put(s.Start, brace + 1, SoundWriter.PatternHead(to, now));
            return;
        }

        Word at = s.Result!.At!;
        if (from != to) patches.Put(s.Start + at.Start, at.End - at.Start, Num.Text(to));
    }

    private bool SameRow(int row)
    {
        if (row >= old.Rows || row >= now.Rows || before != after) return false;
        for (int c = 0; c < Math.Max(old.Channels, now.Channels); c++)
        {
            bool one = c < old.Channels, two = c < now.Channels;
            if (one && two && old.Cells[row * old.Channels + c] != now.Cells[row * now.Channels + c]) return false;
            if (one != two && !CellText.IsEmpty(one ? old.Cells[row * old.Channels + c] : now.Cells[row * now.Channels + c])) return false;
        }

        return true;
    }

    /// <summary>The rows that say something else.</summary>
    internal void Rows()
    {
        int[] starts = s.Result!.RowStarts;
        int next = close, rowWidth = RowText.RowWidth(now.Rows), channelWidth = RowText.ChannelWidth(now);
        List<int> places = [];
        for (int row = Math.Max(starts.Length, now.Rows) - 1; row >= 0; row--)
        {
            if (row < starts.Length && starts[row] >= 0) next = LineStart(starts[row]);
            places.Add(next);
        }

        for (int row = 0; row < places.Count; row++)
        {
            bool written = row < starts.Length && starts[row] >= 0;
            if (SameRow(row) || (!written && row >= now.Rows)) continue;
            string line = row < now.Rows ? RowText.Write(now, row, rowWidth, channelWidth, after) : "";
            int place = places[places.Count - 1 - row];
            if (written) Row(row, place, starts[row], line, rowWidth);
            else if (line.Length > 0) patches.Put(s.Start + place, 0, line + newline);
        }
    }

    private int LineStart(int at) => at == 0 ? 0 : s.Text.LastIndexOf('\n', at - 1) + 1;

    // A row that is written gets other cells, or goes; its comment stays.
    private void Row(int row, int place, int start, string line, int rowWidth)
    {
        int end = Lexer.LineEnd(s.Text, start);
        RowWords words = RowText.Read(s.Text, start, end);
        int count = words.Comment < 0 ? words.Words.Count : words.Comment, last = words.Words[count - 1].End;
        if (line.Length > 0)
        {
            if (s.Text.Substring(place, last - place) != line) patches.Put(s.Start + place, last - place, line);
            return;
        }

        if (words.Comment < 0) patches.Put(s.Start + place, Math.Min(end + 1, s.Text.Length) - place, "");
        else if (row >= now.Rows) patches.Put(s.Start + place, words.Words[words.Comment].Start - place, "  ");
        else if (!words.Star) patches.Put(s.Start + place, last - place, $"  {Num.Text(row).PadLeft(rowWidth)}  *");
    }
}
