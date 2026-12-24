using Ample.Language.Highlighting;

namespace Ample.Serendipity;

/// <summary>Which colouring a text file gets in the editor (todo V3).</summary>
public enum TextLanguage
{
    /// <summary>The AMPLE song language (songs, components, sequences).</summary>
    Ample,

    /// <summary>A lyrics file: the [bar N], [Section] and LRC time tags.</summary>
    Lyrics,

    /// <summary>A tracker text (.ampletracker): the words of a module.</summary>
    Tracker,
}

/// <summary>
/// The language of a text file by its extension (todo V3): a sequence (.ampleseq, .seq) and a component (.amplec) are AMPLE text, a lyrics file (.lyr, .lrc,
/// .amplelrc) has its own small colouring; every other text file keeps the AMPLE colouring it had.
/// </summary>
public static class TextLanguages
{
    private static readonly HashSet<string> LyricsExtensions = new(StringComparer.OrdinalIgnoreCase) { ".lyr", ".lrc", ".amplelrc" };

    /// <summary>The language of a path.</summary>
    /// <param name="path">The path.</param>
    /// <returns>The language.</returns>
    public static TextLanguage Of(string path) => System.IO.Path.GetExtension(path ?? string.Empty) is var extension && LyricsExtensions.Contains(extension) ? TextLanguage.Lyrics
        : string.Equals(extension, ".ampletracker", StringComparison.OrdinalIgnoreCase) ? TextLanguage.Tracker : TextLanguage.Ample;

    /// <summary>Whether a path is a lyrics file.</summary>
    /// <param name="path">The path.</param>
    /// <returns>True for .lyr, .lrc and .amplelrc.</returns>
    public static bool IsLyrics(string path) => Of(path) == TextLanguage.Lyrics;

    /// <summary>
    /// Colours one line of a lyrics file: the tags at the start of the line ([bar 3] and LRC times as numbers, [Verse] and other sections as keywords),
    /// a line that starts with # as a comment; the words stay plain.
    /// </summary>
    /// <param name="line">The line.</param>
    /// <param name="tokens">Gets the tokens (cleared first).</param>
    internal static void TokenizeLyricsLine(string line, List<HighlightPiece> tokens)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        tokens.Clear();
        if (string.IsNullOrEmpty(line)) return;
        int i = 0;
        while (i < line.Length && char.IsWhiteSpace(line[i])) i++;
        if (i < line.Length && line[i] == '#')
        {
            tokens.Add(new HighlightPiece(i, line.Length - i, HighlightKind.Comment));
            return;
        }

        // a line may start with several tags: [bar 1] [Verse] words
        while (i < line.Length && line[i] == '[')
        {
            int end = line.IndexOf(']', i + 1);
            if (end < 0) return;
            string inside = line.Substring(i + 1, end - i - 1).Trim();
            bool timed = inside.StartsWith("bar ", StringComparison.OrdinalIgnoreCase) || (inside.Length > 0 && char.IsAsciiDigit(inside[0]));
            tokens.Add(new HighlightPiece(i, end - i + 1, timed ? HighlightKind.Number : HighlightKind.Keyword));
            i = end + 1;
            while (i < line.Length && char.IsWhiteSpace(line[i])) i++;
        }
    }
}
