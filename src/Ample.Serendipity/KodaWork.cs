using System.Text.RegularExpressions;

namespace Ample.Serendipity;

/// <summary>What the bubble says while Koda works: the question, the last steps and the time (pure, tested as a table). The web shows the same in its thought bubble.</summary>
internal static partial class KodaWork
{
    /// <summary>The most steps that stay in sight.</summary>
    public const int MostSteps = 3;

    private const int Most = 150;

    /// <summary>A line of the assistant's work in words for the bubble, or null when it says nothing new to the person.</summary>
    /// <param name="line">The line.</param>
    public static string? Step(AssistantLine line)
    {
        string text = line.Kind switch
        {
            "tool" => Tool(line.Text),
            "command" => "Runs a command",
            "assistant" or "thinking" => Plain(line.Text),
            "error" => line.Text,
            _ => string.Empty,   // the question itself, and lines about the copy
        };
        text = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return text.Length == 0 ? null : text.Length > Most ? text[..(Most - 1)] + "…" : text;
    }

    /// <summary>The time a question takes, as minutes and seconds.</summary>
    /// <param name="passed">The time since it was sent.</param>
    public static string Time(TimeSpan passed) => $"{(int)Math.Max(0, passed.TotalMinutes)}:{Math.Max(0, passed.Seconds):00}";

    /// <summary>A text of the model with the words of its links alone: "[song.amplet](song.amplet:1)" is "song.amplet".</summary>
    /// <param name="text">The text, as Markdown.</param>
    public static string Linked(string text) => Link().Replace(text, "$1");

    /// <summary>A text of the model without its marks for links, bold and code.</summary>
    /// <param name="text">The text, as Markdown.</param>
    public static string Plain(string text) => Code().Replace(Bold().Replace(Linked(text), "$1"), "$1");

    [GeneratedRegex(@"\[([^\[\]\r\n]+)\]\([^()\r\n]*\)", RegexOptions.CultureInvariant)]
    private static partial Regex Link();

    [GeneratedRegex(@"\*\*([^*\r\n]+)\*\*", RegexOptions.CultureInvariant)]
    private static partial Regex Bold();

    [GeneratedRegex("`([^`\r\n]+)`", RegexOptions.CultureInvariant)]
    private static partial Regex Code();

    // "ample.ample_edit {…}": the tool alone, in words
    private static string Tool(string text)
    {
        int at = text.IndexOf("ample_", StringComparison.Ordinal);
        if (at < 0) return text;
        string name = new([.. text[at..].TakeWhile(c => char.IsAsciiLetterOrDigit(c) || c == '_')]);
        return name switch
        {
            "ample_edit" => "Changes the song",
            "ample_check" => "Checks the song",
            "ample_build" => "Builds the song",
            "ample_listen" or "ample_analyze" or "ample_analyze_audio" => "Measures the sound",
            "ample_arrangement" or "ample_analyse" or "ample_song" or "ample_block" => "Reads the song",
            "ample_docs" or "ample_lookup" or "ample_block_types" => "Reads the documentation",
            "ample_assets" or "ample_sample_sources" or "ample_find_patterns" or "ample_beats" => "Looks for sounds and patterns",
            _ => "Uses " + name["ample_".Length..].Replace('_', ' '),
        };
    }
}
