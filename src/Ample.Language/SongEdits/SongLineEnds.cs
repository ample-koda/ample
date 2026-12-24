namespace Ample.Language;

/// <summary>
/// The line ends of a song around an edit that works on its lines. The edit sees a text with LF; the lines it left as they were keep their own end afterwards, and a line it
/// wrote gets the end the song uses (a song with any CRLF uses CRLF), so an edit never changes the end of a line it did not touch.
/// </summary>
public static class SongLineEnds
{
    private const string Windows = "\r\n";

    /// <summary>The text with LF at the end of every line.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The text to work on.</returns>
    public static string Plain(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Replace(Windows, "\n", StringComparison.Ordinal);
    }

    /// <summary>Makes an edit on the text with LF and gives its result the line ends of the text it was asked for.</summary>
    /// <param name="text">The song.</param>
    /// <param name="edit">The edit; it gets the text with LF.</param>
    /// <returns>The result; the very same text when the edit changed nothing.</returns>
    public static SongEditResult Keep(string text, Func<string, SongEditResult> edit)
    {
        ArgumentNullException.ThrowIfNull(edit);
        string plain = Plain(text);
        SongEditResult made = edit(plain);
        return made.Text is null ? made : made with { Text = made.Text == plain ? text : Like(text, made.Text) };
    }

    /// <summary>A new text of a song with the line ends of the old one.</summary>
    /// <param name="old">The song as it was.</param>
    /// <param name="next">The song as an edit gives it, with LF or CRLF.</param>
    /// <returns>The new text.</returns>
    public static string Like(string old, string next)
    {
        ArgumentNullException.ThrowIfNull(old);
        string plain = Plain(next);
        if (!old.Contains(Windows, StringComparison.Ordinal)) return plain;
        if (Plain(old).Count(c => c == '\n') == Count(old)) return plain.Replace("\n", Windows, StringComparison.Ordinal);

        // a song with both: the lines before and after the change keep their own ends, a line inside it takes the end of the same line there when it is still there
        string[] was = old.Split('\n'), now = plain.Split('\n');
        int first = 0, last = 0, shortest = Math.Min(was.Length, now.Length);
        string Was(int i) => was[i].EndsWith('\r') && i < was.Length - 1 ? was[i][..^1] : was[i];
        bool End(int i) => i < was.Length - 1 && was[i].EndsWith('\r');
        while (first < shortest && Was(first) == now[first]) first++;
        while (last < shortest - first && Was(was.Length - 1 - last) == now[^(last + 1)]) last++;
        Dictionary<string, Queue<int>> between = new(StringComparer.Ordinal);
        for (int i = first; i < was.Length - last; i++)
        {
            if (!between.TryGetValue(Was(i), out Queue<int>? at)) between[Was(i)] = at = new();
            at.Enqueue(i);
        }

        System.Text.StringBuilder made = new(plain.Length + now.Length);
        int seen = first - 1;
        for (int i = 0; i < now.Length; i++)
        {
            made.Append(now[i]);
            if (i == now.Length - 1) break;
            bool windows = true;
            if (i < first && i < was.Length - 1)
            {
                windows = End(i);
            }
            else if (now.Length - i <= last && was.Length - (now.Length - i) < was.Length - 1)
            {
                windows = End(was.Length - (now.Length - i));
            }
            else if (between.TryGetValue(now[i], out Queue<int>? at))
            {
                while (at.Count > 0 && at.Peek() <= seen) at.Dequeue();
                if (at.Count > 0 && at.Peek() < was.Length - 1)
                {
                    seen = at.Dequeue();
                    windows = End(seen);
                }
            }

            made.Append(windows ? Windows : "\n");
        }

        return made.ToString();
    }

    private static int Count(string text)
    {
        int n = 0;
        for (int at = text.IndexOf(Windows, StringComparison.Ordinal); at >= 0; at = text.IndexOf(Windows, at + 2, StringComparison.Ordinal)) n++;
        return n;
    }
}
