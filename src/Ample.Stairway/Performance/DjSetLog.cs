using System.Globalization;
using System.Text;

namespace Ample.Stairway.Performance;

/// <summary>
/// The log of a DJ set (PF14): what was launched and handed over, with the time it happened at. With the recording of the master it becomes a new song: one audio block that plays the whole set,
/// and the log as comments above it (the set list), so a set can be listened to again and read. Pure, so it is tested without a recording.
/// </summary>
public sealed class DjSetLog
{
    /// <summary>The most lines the log keeps.</summary>
    public const int MaxLines = 2000;

    private readonly List<(double Seconds, string Text)> lines = [];

    /// <summary>Gets the lines so far (seconds into the set, what happened).</summary>
    public IReadOnlyList<(double Seconds, string Text)> Lines => lines;

    /// <summary>Adds what happened.</summary>
    /// <param name="seconds">The seconds into the set.</param>
    /// <param name="text">What happened (cleaned to one short line).</param>
    public void Note(double seconds, string text)
    {
        string clean = Line(text);
        if (clean.Length == 0 || lines.Count >= MaxLines) return;
        lines.Add((Math.Max(0, seconds), clean));
    }

    /// <summary>The time as <c>m:ss</c>.</summary>
    /// <param name="seconds">The seconds.</param>
    /// <returns>The text.</returns>
    public static string Clock(double seconds)
    {
        int s = (int)Math.Round(Math.Max(0, seconds));
        return (s / 60).ToString(CultureInfo.InvariantCulture) + ":" + (s % 60).ToString("00", CultureInfo.InvariantCulture);
    }

    /// <summary>The text of the new song: the set list as comments and one block that plays the recording.</summary>
    /// <param name="title">The name of the song (letters, digits and spaces are kept).</param>
    /// <param name="tempo">The tempo of the song that played on deck A.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <param name="relativeWav">The project path of the recording.</param>
    /// <param name="seconds">The length of the recording.</param>
    /// <returns>The song.</returns>
    public string SongText(string title, double tempo, double beatsPerBar, string relativeWav, double seconds)
    {
        double bpm = tempo > 0 ? tempo : 120;
        double secondsPerBar = Math.Max(1, beatsPerBar) * 60 / bpm;
        int bars = Math.Max(1, (int)Math.Ceiling(seconds / secondsPerBar));
        StringBuilder text = new();
        text.Append("composition \"").Append(Quote(title)).Append("\" { ample 2  tempo ").Append(bpm.ToString("0.###", CultureInfo.InvariantCulture)).Append("  master-seed 1 }\n\n");
        text.Append("# DJ set, recorded from the master of the Perform screen: both decks and the transitions as they were heard.\n");
        text.Append("# Set list (time into the recording):\n");
        foreach ((double at, string line) in lines) text.Append("#   ").Append(Clock(at)).Append("  ").Append(line).Append('\n');
        text.Append('\n');
        text.Append("import-audio dj-set at 1 for ").Append(bars.ToString(CultureInfo.InvariantCulture)).Append(" {\n  file ").Append(FileValue(relativeWav)).Append("\n}\n\n");
        text.Append("master master {\n  from dj-set.audio -> audio\n}\n");
        return text.ToString();
    }

    // one short line: white space folded, no line breaks, nothing that could close a comment or start a block
    private static string Line(string? text)
    {
        string t = PerformanceLayout.Clean((text ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Replace('{', '(').Replace('}', ')'));
        return t.Length > 120 ? t[..120] : t;
    }

    private static string Quote(string title)
    {
        string kept = new([.. (title ?? string.Empty).Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_')]);
        kept = PerformanceLayout.Clean(kept);
        return kept.Length == 0 ? "DJ set" : kept.Length > 60 ? kept[..60] : kept;
    }

    private static string FileValue(string path)
    {
        bool plain = path.Length > 0 && path.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '/' or ':' or '@' or '+' or '-');
        return plain ? path : "\"" + path.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
    }
}
