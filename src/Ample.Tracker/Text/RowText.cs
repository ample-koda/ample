using System.Text;
using Ample.Tracker.Foundations;

namespace Ample.Tracker.Text;

/// <summary>One cell of a row as it is written: its channel and its columns, by word.</summary>
internal sealed class CellWords
{
    /// <summary>Makes it.</summary>
    internal CellWords(int channel, int from, int to)
    {
        Channel = channel;
        From = from;
        To = to;
    }

    /// <summary>The channel from 1; 0 when it cannot be read.</summary>
    internal int Channel { get; }

    /// <summary>The word with the channel.</summary>
    internal int From { get; }

    /// <summary>Behind the last word.</summary>
    internal int To { get; }
}

/// <summary>A row of a pattern as it is written.</summary>
internal sealed class RowWords
{
    /// <summary>Makes it.</summary>
    internal RowWords(List<Word> words, int row, int comment)
    {
        Words = words;
        Row = row;
        Comment = comment;
    }

    /// <summary>Its words, the bars and the comment too.</summary>
    internal List<Word> Words { get; }

    /// <summary>The number of the row; -1 when it cannot be read.</summary>
    internal int Row { get; }

    /// <summary>The word of the comment, or -1.</summary>
    internal int Comment { get; }

    /// <summary>Its cells.</summary>
    internal List<CellWords> Cells { get; } = [];

    /// <summary>Whether it is only a star.</summary>
    internal bool Star { get; set; }
}

/// <summary>Cuts rows into cells and writes them.</summary>
internal static class RowText
{
    /// <summary>The words of a row. A hash sign is a comment, but as the fourth column of a cell, with two hex digits behind it, it is
    /// an effect.</summary>
    internal static RowWords Read(string text, int from, int to)
    {
        List<Word> words = [];
        int p = Lexer.SkipSpace(text, from, to), inCell = -1, comment = -1;
        while (p < to)
        {
            int start = p;
            char c = text[p];
            if (c == '|')
            {
                p++;
                words.Add(new Word(WordKind.Bar, start, p, "|", false));
                inCell = 0;
            }
            else if (c == '#' && !(inCell == 4 && Lexer.IsHexPair(text, p + 1, to)))
            {
                p = to > start && text[to - 1] == '\r' ? to - 1 : to;
                comment = words.Count;
                words.Add(new Word(WordKind.Comment, start, p, text.Substring(start, p - start), words.Count == 0));
                break;
            }
            else
            {
                while (p < to && !Lexer.IsSpace(text[p]) && text[p] != '|') p++;
                words.Add(new Word(WordKind.Word, start, p, text.Substring(start, p - start), words.Count == 0));
                inCell++;
            }

            p = Lexer.SkipSpace(text, p, to);
        }

        int count = comment < 0 ? words.Count : comment, row = count > 0 ? Num.Int(words[0].Value, -1) : -1;
        RowWords made = new RowWords(words, row, comment);
        if (count == 2 && words[1].Value == "*")
        {
            made.Star = true;
            return made;
        }

        int first = 1;
        for (int i = 1; i <= count; i++)
        {
            if (i < count && words[i].Kind != WordKind.Bar) continue;
            if (i > first)
            {
                int channel = Num.Int(words[first].Value, 0);
                made.Cells.Add(new CellWords(channel < 1 ? 0 : channel, first, i));
            }

            first = i + 1;
        }

        return made;
    }

    /// <summary>The width of the numbers of the rows of a pattern.</summary>
    internal static int RowWidth(int rows) => Num.Text(Math.Max(rows - 1, 0)).Length;

    /// <summary>A row as it is written, without its line end; empty when nothing is in it.</summary>
    internal static string Write(TrackerPattern p, int row, int rowWidth, int channelWidth, TrackerFormat format)
    {
        StringBuilder text = new();
        for (int c = 0; c < p.Channels; c++)
        {
            string cell = CellText.Write(p.Cells[row * p.Channels + c], format);
            if (cell.Length == 0) continue;
            text.Append(text.Length == 0 ? $"  {Num.Text(row).PadLeft(rowWidth)}  " : " | ");
            text.Append(Num.Text(c + 1).PadLeft(channelWidth));
            text.Append(' ');
            text.Append(cell);
        }

        return text.ToString();
    }

    /// <summary>The width of the widest channel number that a pattern uses.</summary>
    internal static int ChannelWidth(TrackerPattern p)
    {
        int most = 0;
        for (int i = 0; i < p.Cells.Length; i++)
        {
            int c = i % p.Channels + 1;
            if (c > most && !CellText.IsEmpty(p.Cells[i])) most = c;
        }

        return Num.Text(most).Length;
    }
}
