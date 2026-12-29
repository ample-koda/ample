using System.Text.RegularExpressions;

namespace Ample.Serendipity;

/// <summary>
/// The answer of the model in the parts the bubble shows: a title, a short answer, and the rest to unfold (the same rules as splitTitle, splitAnswer and splitLong of
/// <c>web/lib/koda-context.mjs</c>). Nothing is left out: what is not in the short answer is in <see cref="More"/>. Pure.
/// </summary>
/// <param name="Title">The title the model gave, or an empty text.</param>
/// <param name="Text">The short answer.</param>
/// <param name="More">The rest, or an empty text.</param>
public sealed partial record KodaAnswer(string Title, string Text, string More)
{
    private const int LongTitle = 80, ShortAnswer = 260, FirstPart = 300;

    /// <summary>Takes an answer apart.</summary>
    /// <param name="answer">What the model wrote.</param>
    /// <returns>The parts.</returns>
    public static KodaAnswer Of(string? answer)
    {
        string text = KodaWork.Linked((answer ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal)).Trim();   // the bubble has no links
        string title = string.Empty;
        if (TitleLine().Match(text) is { Success: true } found && found.Groups[1].Value.Replace("**", string.Empty, StringComparison.Ordinal).Trim() is var named
            && named.Length is > 0 and <= LongTitle && text[found.Length..].Trim() is { Length: > 0 } after)
        {
            (title, text) = (named, after);
        }

        string[] lines = text.Split('\n');
        int cut = Array.FindIndex(lines, 1, l => l.Trim().Length == 0 || Structure().IsMatch(l));
        if (cut > 0) return new KodaAnswer(title, string.Join('\n', lines[..cut]).Trim(), string.Join('\n', lines[cut..]).Trim());

        // one long piece: the first sentences stay, the rest unfolds
        if (text.Length <= ShortAnswer) return new KodaAnswer(title, text, string.Empty);
        string[] sentences = SentenceEnd().Split(text);
        if (sentences.Length < 3) return new KodaAnswer(title, text, string.Empty);
        int keep = 0, length = 0;
        while (keep < sentences.Length - 1 && keep < 3 && (keep < 1 || length + sentences[keep].Length <= FirstPart)) length += sentences[keep++].Length + 1;
        return new KodaAnswer(title, string.Join(' ', sentences[..keep]), string.Join(' ', sentences[keep..]));
    }

    [GeneratedRegex(@"\A(?:#{1,3}\s+|title:\s*)([^\n]+)(?:\n|\z)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TitleLine();

    [GeneratedRegex(@"^\s*(?:[-*\u2022]\s+|\d+[.)]\s+|#{1,4}\s|\|.*\|\s*$|\*\*[^*]+\*\*:?\s*$)", RegexOptions.CultureInvariant)]
    private static partial Regex Structure();

    [GeneratedRegex(@"(?<=[.!?])\s+(?=[\p{Lu}`""'(])", RegexOptions.CultureInvariant)]
    private static partial Regex SentenceEnd();
}
