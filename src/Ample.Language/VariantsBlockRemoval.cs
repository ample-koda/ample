using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>A link to the output of a removed <c>variants</c> block that could not be connected to anything (the block had no input).</summary>
/// <param name="File">The file the text came from (the name the caller gave).</param>
/// <param name="Line">The line of the link in the text that <see cref="VariantsBlockRemoval.RemoveVariantsBlocks"/> returned (1 based).</param>
/// <param name="Text">The line, trimmed.</param>
public sealed record VariantsLinkReport(string File, int Line, string Text);

/// <summary>
/// The step that deletes the <c>variants</c> block (owner, 2026-12-17, plan/open-followups.md V1). The block builds nothing, so a song plays the same
/// without it once what read its <c>pick</c> reads what fed the block.
/// It is no step of <see cref="AmpleVersions.Steps"/> (a step changes one block and removes none): every migration from before ample 4 calls it before the steps
/// (<see cref="AmpleMigration"/>), which refuses the song when a link is left that nothing feeds.
/// </summary>
public static class VariantsBlockRemoval
{
    private static readonly Regex Header = new(@"^[ \t]*variants[ \t]+(?<name>""[^""]*""|[^\s{]+)[^{#]*\{", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));

    private static readonly Regex Input = new(@"^\s*from\s+(?<source>[^>#]+?)\s*->\s*block\s*(?:#.*)?$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));

    /// <summary>
    /// Deletes every <c>variants</c> block. A link <c>from name.pick -> X</c> (or <c>from name -> X</c>) in another block becomes <c>from S -> X</c>, where S is
    /// what fed the block (<c>from S -> block</c>). A link of a block that had no input is left as it is and reported.
    /// </summary>
    /// <param name="text">The text of the song. Line endings are kept; text without a variants block comes back as the same string.</param>
    /// <param name="file">The name of the file, copied into each report.</param>
    /// <returns>The new text and the links that could not be connected.</returns>
    public static (string Text, IReadOnlyList<VariantsLinkReport> Reports) RemoveVariantsBlocks(string text, string file = "")
    {
        ArgumentNullException.ThrowIfNull(text);
        List<string> lines = [.. text.Split('\n')];
        List<string> loose = [];
        bool changed = false;
        while (true)
        {
            // a header inside a block comment is text
            string[] code = Comments.BlankBlocks(string.Join('\n', lines), out _).Split('\n');
            int start = Array.FindIndex(code, l => Header.IsMatch(l));
            if (start < 0) break;
            string name = Header.Match(lines[start]).Groups["name"].Value;
            int end = EndOf(lines, start);
            string? source = null;
            for (int i = start + 1; i < end && source is null; i++)
            {
                Match input = Input.Match(lines[i]);
                if (input.Success) source = input.Groups["source"].Value.Trim();
            }

            int count = end - start + 1;
            if (end + 1 < lines.Count && string.IsNullOrWhiteSpace(lines[end + 1])) count++;   // the empty line that separated it
            lines.RemoveRange(start, count);
            changed = true;
            if (source is null)
            {
                loose.Add(name);
                continue;
            }

            for (int i = 0; i < lines.Count; i++)
            {
                if (!lines[i].TrimStart().StartsWith("from", StringComparison.Ordinal)) continue;
                lines[i] = Regex.Replace(lines[i], @"(?<![\w.])" + Regex.Escape(name) + @"\.pick(?!\w)", source.Replace("$", "$$", StringComparison.Ordinal),
                    RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
                lines[i] = Regex.Replace(lines[i], @"(?<![\w.])" + Regex.Escape(name) + @"(?=\s*->)", source.Replace("$", "$$", StringComparison.Ordinal),
                    RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
            }
        }

        if (!changed) return (text, []);
        List<VariantsLinkReport> reports = [];
        for (int i = 0; i < lines.Count; i++)
        {
            if (!lines[i].TrimStart().StartsWith("from", StringComparison.Ordinal)) continue;
            if (loose.Any(n => Regex.IsMatch(lines[i], @"(?<![\w.])" + Regex.Escape(n) + @"(?:\.pick(?!\w)|(?=\s*->))", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2))))
            {
                reports.Add(new VariantsLinkReport(file, i + 1, lines[i].Trim()));
            }
        }

        return (string.Join('\n', lines), reports);
    }

    // the line of the brace that closes the block that opens on <start> (the braces of the text before a # comment are counted)
    private static int EndOf(List<string> lines, int start)
    {
        int depth = 0;
        for (int i = start; i < lines.Count; i++)
        {
            foreach (char c in CodeOf(lines[i]))
            {
                if (c == '{') depth++;
                else if (c == '}') depth--;
            }

            if (depth <= 0) return i;
        }

        return lines.Count - 1;
    }

    // the line without its # comment and without the text of its "..." strings (a # or a brace inside a string is text, not a comment or a brace)
    private static string CodeOf(string line)
    {
        System.Text.StringBuilder code = new(line.Length);
        bool inString = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (Quotes.Escape(line, ref i, inString)) continue;
            if (inString)
            {
                if (c == '"') inString = false;
                continue;
            }

            // quotes-ok: the rule is asked a few lines above, where the text is walked
            if (c == '"') inString = true;
            else if (c == '#') break;
            else code.Append(c);
        }

        return code.ToString();
    }
}
