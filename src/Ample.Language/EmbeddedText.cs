using System.Text;
using Ample.Tracker;

namespace Ample.Language;

/// <summary>
/// The body of <c>source { }</c> or <c>sequence { }</c> in a song as a text of its own, and the way back: a change of that text becomes a change of the song, with the indent the
/// song has there. The lines are those that the parser reads (<c>Parser.Tracker.cs</c>). The twin of <c>web/lib/tracker-host/embedded-text.mjs</c>.
/// </summary>
public sealed class EmbeddedText
{
    private readonly (int Song, int Length, int Strip)[] lines;
    private readonly int[] starts;
    private readonly string pad;
    private readonly string newLine;

    private EmbeddedText(string text, (int Song, int Length, int Strip)[] lines, int firstLine, string pad, string newLine)
    {
        Text = text;
        this.lines = lines;
        FirstLine = firstLine;
        this.pad = pad;
        this.newLine = newLine;
        starts = new int[lines.Length];
        for (int i = 1; i < lines.Length; i++) starts[i] = starts[i - 1] + lines[i - 1].Length + 1;
    }

    /// <summary>The text without the indent of the song, with a line feed behind every line.</summary>
    public string Text { get; }

    /// <summary>The 0-based line of the song on which it begins.</summary>
    public int FirstLine { get; }

    /// <summary>Finds a body.</summary>
    /// <param name="song">The song.</param>
    /// <param name="headerLine">The 0-based line on which the block begins.</param>
    /// <param name="name">The word before the brace: <c>source</c> or <c>sequence</c>.</param>
    /// <returns>The body, or null when the block has none.</returns>
    public static EmbeddedText? Find(string song, int headerLine, string name)
    {
        ArgumentNullException.ThrowIfNull(song);
        List<(int At, string Text)> all = Lines(song);
        if (headerLine < 0 || headerLine >= all.Count) return null;
        if (OneLineBlock.Read(all[headerLine].Text) is not null) return null;   // a block on one line holds no text of its own
        int outer = IndentOf(all[headerLine].Text), open = -1;
        for (int i = headerLine + 1; i < all.Count && open < 0; i++)
        {
            string trimmed = all[i].Text.Trim();
            if (trimmed == "}" && IndentOf(all[i].Text) == outer) return null;
            if (trimmed.StartsWith(name, StringComparison.Ordinal) && trimmed[name.Length..].TrimStart().StartsWith('{')) open = i;
        }

        if (open < 0) return null;
        int indent = IndentOf(all[open].Text), end = all.Count;
        for (int i = open + 1; i < all.Count; i++)
        {
            if (RawBodies.Closes(all[i].Text, all[open].Text) || (name == "source" && RawBodies.IsOutside(all[i].Text, indent)))
            {
                end = i;
                break;
            }
        }

        StringBuilder text = new();
        List<(int, int, int)> lines = [];
        for (int i = open + 1; i < end; i++)
        {
            string line = all[i].Text;
            int strip = Math.Min(indent + 2, IndentOf(line));
            lines.Add((all[i].At + strip, line.Length - strip, strip));
            text.Append(line, strip, line.Length - strip).Append('\n');
        }

        // the place behind the last line, where new lines are put
        int behind = end < all.Count ? all[end].At : song.Length;
        lines.Add((behind, 0, 0));
        return new EmbeddedText(text.ToString(), [.. lines], open + 1, new string(' ', indent + 2), song.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n");
    }

    /// <summary>The song with one line in the place of a body and its braces.</summary>
    /// <param name="song">The song.</param>
    /// <param name="headerLine">The 0-based line on which the block begins.</param>
    /// <param name="name">The word before the brace.</param>
    /// <param name="statement">The line, without its indent.</param>
    /// <returns>The song, or null when the block has no such body.</returns>
    public static string? Replace(string song, int headerLine, string name, string statement)
    {
        if (Find(song, headerLine, name) is not { } part) return null;
        List<(int At, string Text)> all = Lines(song);
        (int At, string Text) open = all[part.FirstLine - 1];
        int end = part.lines[^1].Song, stop = end;   // behind the last line of the body stands its closing brace
        int line = all.FindIndex(l => l.At == end);
        if (line >= 0 && RawBodies.Closes(all[line].Text, open.Text)) stop = all[line].At + all[line].Text.Length;
        else if (stop > 0 && song[stop - 1] == '\n') stop -= stop > 1 && song[stop - 2] == '\r' ? 2 : 1;
        return song[..(open.At + IndentOf(open.Text))] + statement + song[stop..];
    }

    /// <summary>The place in the song of a place in the body.</summary>
    /// <param name="offset">The place in <see cref="Text"/>.</param>
    /// <returns>The place in the song.</returns>
    public int SongOffset(int offset)
    {
        int line = LineAt(offset);
        return lines[line].Song + Math.Min(offset - starts[line], lines[line].Length);
    }

    /// <summary>The changes of the song for changes of the body.</summary>
    /// <param name="patches">Changes of <see cref="Text"/>, sorted and apart.</param>
    /// <returns>Changes of the song, sorted and apart.</returns>
    public IReadOnlyList<TextPatch> ToSong(IReadOnlyList<TextPatch> patches)
    {
        ArgumentNullException.ThrowIfNull(patches);
        List<TextPatch> result = [];
        foreach (TextPatch p in patches)
        {
            int from = SongOffset(p.Start), to = SongOffset(p.Start + p.Length), first = LineAt(p.Start), last = LineAt(p.Start + p.Length);
            string[] pieces = p.Replacement.Split('\n');
            StringBuilder text = new();
            // a line that begins here needs the indent that it does not have yet; an empty one stays empty
            bool begins = p.Start == starts[first] && lines[first].Strip < pad.Length;
            for (int i = 0; i < pieces.Length; i++)
            {
                string piece = pieces[i].EndsWith('\r') ? pieces[i][..^1] : pieces[i];
                if (i > 0) text.Append(newLine);
                if (i == pieces.Length - 1 && i > 0 && piece.Length == 0) text.Append(' ', lines[last].Strip);      // what comes behind keeps its own indent
                else if (piece.Length > 0 && (i > 0 || begins)) text.Append(i > 0 ? pad : pad[lines[first].Strip..]);
                text.Append(piece);
            }

            result.Add(new TextPatch(from, to - from, text.ToString()));
        }

        return result;
    }

    private static List<(int At, string Text)> Lines(string song)
    {
        List<(int, string)> all = [];
        for (int at = 0; at <= song.Length;)
        {
            int end = song.IndexOf('\n', at);
            if (end < 0) end = song.Length;
            int stop = end > at && song[end - 1] == '\r' ? end - 1 : end;
            all.Add((at, song[at..stop]));
            at = end + 1;
        }

        return all;
    }

    private static int IndentOf(string line) => line.Length - line.TrimStart().Length;

    private int LineAt(int offset)
    {
        int line = Array.BinarySearch(starts, offset);
        return line >= 0 ? line : Math.Max(0, ~line - 1);
    }
}
