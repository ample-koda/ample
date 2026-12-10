namespace Ample.Serendipity;

/// <summary>
/// The pinned blocks of a song: lines <c>pin &lt;block&gt;</c> in the <c>view { }</c> block at the end of the song (and the older comment lines <c># view pin &lt;block&gt;</c>), the same
/// lines the web canvas writes (<c>web/lib/view-lines.mjs</c>). A pinned block cannot be dragged and Auto format places the others around it. A change touches only the pin
/// lines: groups, sizes, sections and anything else in the view block stay as they are.
/// </summary>
public static class SongPins
{
    private const string Legacy = "# view pin ";

    /// <summary>Reads the pinned blocks of a song text.</summary>
    /// <param name="text">The song.</param>
    /// <returns>The names.</returns>
    public static HashSet<string> Read(string text)
    {
        HashSet<string> pins = new(StringComparer.Ordinal);
        bool inView = false;
        int depth = 0;
        foreach (string raw in LineDiff.Lines(text ?? string.Empty))
        {
            string row = raw.Trim();
            if (!inView)
            {
                if (row == "view {")
                {
                    inView = true;
                    depth = 1;
                }
                else if (row.StartsWith(Legacy, StringComparison.Ordinal) && Unword(row[Legacy.Length..].Trim()) is { Length: > 0 } old)
                {
                    pins.Add(old);
                }

                continue;
            }

            if (row.EndsWith('{')) depth++;
            else if (row == "}" && --depth == 0)
            {
                inView = false;
                continue;
            }

            if (depth == 1 && row.StartsWith("pin ", StringComparison.Ordinal) && Unword(row[4..].Trim()) is { Length: > 0 } name) pins.Add(name);
        }

        return pins;
    }

    /// <summary>Pins or unpins blocks: adds or removes their <c>pin</c> lines in the view block (made at the end when there is none, removed when it ends up empty).</summary>
    /// <param name="text">The song.</param>
    /// <param name="blocks">The blocks.</param>
    /// <param name="on">Pin (true) or unpin.</param>
    /// <returns>The new text (the same text when nothing changes).</returns>
    public static string Set(string text, IEnumerable<string> blocks, bool on)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        string newline = (text ?? string.Empty).Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        List<string> lines = [.. LineDiff.Lines(text ?? string.Empty)];
        HashSet<string> wanted = new(blocks, StringComparer.Ordinal);
        // the older comment lines of the blocks that change go (the view block holds them from now on)
        lines.RemoveAll(l => l.Trim().StartsWith(Legacy, StringComparison.Ordinal) && wanted.Contains(Unword(l.Trim()[Legacy.Length..].Trim())));
        (int open, int close) = ViewRange(lines);
        HashSet<string> now = Read(string.Join("\n", lines));
        if (on)
        {
            List<string> add = [.. wanted.Where(b => !now.Contains(b)).Order(StringComparer.Ordinal)];
            if (add.Count == 0) return text ?? string.Empty;
            if (open < 0)
            {
                while (lines.Count > 0 && lines[^1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);
                lines.Add(string.Empty);
                lines.Add("view {");
                lines.AddRange(add.Select(b => "  pin " + Word(b)));
                lines.Add("}");
                lines.Add(string.Empty);
            }
            else
            {
                lines.InsertRange(close, add.Select(b => "  pin " + Word(b)));
            }
        }
        else
        {
            if (open < 0) return string.Join(newline, lines);
            for (int i = close - 1; i > open; i--)
            {
                string row = lines[i].Trim();
                if (row.StartsWith("pin ", StringComparison.Ordinal) && wanted.Contains(Unword(row[4..].Trim()))) lines.RemoveAt(i);
            }

            (open, close) = ViewRange(lines);
            if (open >= 0 && lines.Skip(open + 1).Take(close - open - 1).All(l => l.Trim().Length == 0))
            {
                lines.RemoveRange(open, close - open + 1);   // nothing left in the view block: it goes
                while (lines.Count > 1 && lines[^1].Trim().Length == 0 && lines[^2].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);
            }
        }

        return string.Join(newline, lines);
    }

    // the line of "view {" and of its closing brace, or (-1, -1)
    private static (int Open, int Close) ViewRange(List<string> lines)
    {
        for (int i = 0; i < lines.Count; i++)
        {
            if (lines[i].Trim() != "view {") continue;
            int depth = 1;
            for (int j = i + 1; j < lines.Count; j++)
            {
                string row = lines[j].Trim();
                if (row.EndsWith('{')) depth++;
                else if (row == "}" && --depth == 0) return (i, j);
            }

            return (-1, -1);   // an open block without its end is left alone
        }

        return (-1, -1);
    }

    // a bare word when it can be one, else a quoted string (as the web writes it)
    private static string Word(string name) =>
        name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '-') ? name : System.Text.Json.JsonSerializer.Serialize(name);

    private static string Unword(string word)
    {
        if (word.Length >= 2 && word[0] == '"' && word[^1] == '"')
        {
            try
            {
                return System.Text.Json.JsonSerializer.Deserialize<string>(word) ?? string.Empty;
            }
            catch (System.Text.Json.JsonException)
            {
                return string.Empty;
            }
        }

        int space = word.IndexOfAny([' ', '\t']);
        return space < 0 ? word : word[..space];
    }
}
