using System.Globalization;

namespace Ample.Serendipity;

/// <summary>
/// The size lines of the <c>view { }</c> block of a song (<c>size "llama:llama" 0.75</c>), the same lines web/lib/view-lines.mjs writes; the Delay Llama avatar keeps its size
/// there (plan/native-studio-gaps.md S2), 1 when there is no line. A change touches only that size line: pins, groups, sections and the rest of the view block stay.
/// </summary>
public static class ViewSizes
{
    /// <summary>The smallest size of a llama.</summary>
    public const double MinLlama = 0.5;

    /// <summary>The largest size of a llama.</summary>
    public const double MaxLlama = 1.25;

    /// <summary>The key of the size of the llama of a block.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The key.</returns>
    public static string LlamaKey(string block) => "llama:" + block;

    /// <summary>A size held between the limits of a llama, in steps of 0.05.</summary>
    /// <param name="scale">The size.</param>
    /// <returns>The size it gets.</returns>
    public static double SnapLlama(double scale) => double.IsFinite(scale) ? Math.Clamp(Math.Round(scale * 20) / 20, MinLlama, MaxLlama) : 1;

    /// <summary>The size written for a key, or null when there is no line.</summary>
    /// <param name="text">The song.</param>
    /// <param name="key">The key.</param>
    /// <returns>The size.</returns>
    public static double? Read(string text, string key)
    {
        List<string> lines = [.. LineDiff.Lines(text ?? string.Empty)];
        (int open, int close) = ViewRange(lines);
        for (int i = open + 1; open >= 0 && i < close; i++)
        {
            if (Parse(lines[i]) is { } entry && entry.Key == key) return entry.Scale;
        }

        return null;
    }

    /// <summary>Writes (or with null, or 1, removes) the size of a key in the view block; the view block is made at the end when there is none and goes when it ends up empty.</summary>
    /// <param name="text">The song.</param>
    /// <param name="key">The key.</param>
    /// <param name="scale">The size, or null.</param>
    /// <returns>The new text.</returns>
    public static string Set(string text, string key, double? scale)
    {
        string newline = (text ?? string.Empty).Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        List<string> lines = [.. LineDiff.Lines(text ?? string.Empty)];
        (int open, int close) = ViewRange(lines);
        string? written = scale is { } s && Math.Abs(s - 1) > 1e-9 ? "  size " + Word(key) + " " + s.ToString("0.###", CultureInfo.InvariantCulture) : null;
        int at = -1;
        for (int i = open + 1; open >= 0 && i < close; i++)
        {
            if (Parse(lines[i]) is { } entry && entry.Key == key) { at = i; break; }
        }

        if (at >= 0)
        {
            if (written is null) lines.RemoveAt(at);
            else lines[at] = written;
        }
        else if (written is not null)
        {
            if (open < 0)
            {
                while (lines.Count > 0 && lines[^1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);
                lines.AddRange([string.Empty, "view {", written, "}", string.Empty]);
            }
            else
            {
                lines.Insert(close, written);
            }
        }
        else
        {
            return text ?? string.Empty;
        }

        (open, close) = ViewRange(lines);
        if (open >= 0 && lines.Skip(open + 1).Take(close - open - 1).All(l => l.Trim().Length == 0))
        {
            lines.RemoveRange(open, close - open + 1);   // nothing left in the view block: it goes
            while (lines.Count > 1 && lines[^1].Trim().Length == 0 && lines[^2].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);
        }

        return string.Join(newline, lines);
    }

    private static (string Key, double Scale)? Parse(string raw)
    {
        string row = raw.Trim();
        if (!row.StartsWith("size ", StringComparison.Ordinal)) return null;
        string rest = row[5..].Trim();
        string key;
        if (rest.StartsWith('"'))
        {
            int end = rest.IndexOf('"', 1);
            if (end < 0) return null;
            key = rest[1..end];
            rest = rest[(end + 1)..].Trim();
        }
        else
        {
            int space = rest.IndexOf(' ', StringComparison.Ordinal);
            if (space < 0) return null;
            key = rest[..space];
            rest = rest[(space + 1)..].Trim();
        }

        return double.TryParse(rest, NumberStyles.Float, CultureInfo.InvariantCulture, out double scale) && double.IsFinite(scale) && scale > 0 ? (key, scale) : null;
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

            return (-1, -1);
        }

        return (-1, -1);
    }

    // a bare word when it can be one, else a quoted string (as the web writes it)
    private static string Word(string name) =>
        name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '-') ? name : System.Text.Json.JsonSerializer.Serialize(name);
}
