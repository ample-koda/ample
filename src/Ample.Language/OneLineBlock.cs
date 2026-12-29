using System.Text;

namespace Ample.Language;

/// <summary>
/// A block written on one line (<c>midi-clip a at 1 for 4 { notes "1:0:1:60:100" }</c>). The language does not read it: what edits a song works with the lines of a block. The message of the
/// parser names it and offers the same block over several lines, which this makes.
/// </summary>
public static class OneLineBlock
{
    /// <summary>The block of a line over several lines: the header with its brace, each setting on a line of its own, and the closing brace.</summary>
    /// <param name="line">The line, without the spaces around it.</param>
    /// <param name="spec">The templates.</param>
    /// <returns>The lines, or null when the line is no such block or its settings cannot be told apart.</returns>
    public static IReadOnlyList<string>? Spread(string line, SpecData spec)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(spec);
        int open = Next(line, 0, '{');
        if (open < 0 || !line.EndsWith('}') || Close(line, open) != line.Length - 1) return null;
        string[] header = line[..open].Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries);
        if (header.Length < 2 || !spec.Templates.TryGetValue(spec.TypeOf(header[0]), out TemplateSpec? template)) return null;
        HashSet<string> words = [.. template.Parameters.Keys, .. template.Sections.Select(s => s.Kind), "from"];
        List<string>? settings = Settings(line[(open + 1)..^1], words);
        return settings is null ? null : [line[..(open + 1)], .. settings.Select(s => "  " + s), "}"];
    }

    // a setting ends at a ; or where two spaces or more stand before the name of the next one. A name after one space may be a word of a value: then nothing is guessed
    private static List<string>? Settings(string body, HashSet<string> words)
    {
        List<string> all = [];
        StringBuilder now = new();
        int depth = 0, spaces = 2;
        bool quoted = false;
        for (int i = 0; i < body.Length; i++)
        {
            char c = body[i];
            if (c == '"') quoted = !quoted;
            else if (!quoted && c is '{' or '(' or '[') depth++;
            else if (!quoted && c is '}' or ')' or ']') depth--;
            else if (!quoted && c == '#') return null;   // a comment would take the rest of the line along
            if (quoted || depth > 0 || (c != ';' && !char.IsWhiteSpace(c)))
            {
                if (spaces > 0 && depth == 0 && !quoted && now.Length > 0 && words.Contains(Word(body, i)))
                {
                    if (spaces < 2) return null;
                    Take();
                }

                if (spaces > 0 && now.Length > 0) now.Append(' ', spaces);
                now.Append(c);
                spaces = 0;
                continue;
            }

            if (c == ';') Take();
            else spaces++;
        }

        Take();
        return quoted || depth != 0 ? null : all;

        void Take()
        {
            if (now.ToString().Trim() is { Length: > 0 } setting) all.Add(setting);
            now.Clear();
        }
    }

    private static string Word(string text, int at)
    {
        int end = at;
        while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] is '-' or '_')) end++;
        return text[at..end];
    }

    private static int Next(string text, int from, char wanted)
    {
        bool quoted = false;
        for (int i = from; i < text.Length; i++)
        {
            if (text[i] == '"') quoted = !quoted;
            else if (!quoted && text[i] == wanted) return i;
        }

        return -1;
    }

    private static int Close(string text, int open)
    {
        bool quoted = false;
        int depth = 0;
        for (int i = open; i < text.Length; i++)
        {
            if (text[i] == '"') quoted = !quoted;
            else if (!quoted && text[i] == '{') depth++;
            else if (!quoted && text[i] == '}' && --depth == 0) return i;
        }

        return -1;
    }
}
