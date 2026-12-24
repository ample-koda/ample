using System.Globalization;
using System.Text.RegularExpressions;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>A row of a lyrics file: a timed line (a bar and its words) or a section tag ("[Verse]", not sung).</summary>
/// <param name="Bar">The bar the line starts at (1 first, may have decimals); 0 for a tag.</param>
/// <param name="Text">The words, or the tag with its brackets.</param>
/// <param name="Tag">Whether it is a tag.</param>
public sealed record LyricRow(double Bar, string Text, bool Tag = false);

/// <summary>A check of the lyrics: the row it is about (-1 for the whole), how bad, and what.</summary>
/// <param name="Row">The row.</param>
/// <param name="Severity">error, warning or info.</param>
/// <param name="Message">The message.</param>
public sealed record LyricCheck(int Row, string Severity, string Message);

/// <summary>
/// The pure part of the lyrics editor (plan/native-studio-gaps.md I4, the twin of <c>web/app/lyrics-model.js</c>):
/// one row per line, <c>[bar 9] words</c> or a tag line <c>[Verse]</c>; the checks against the block's part, sorting, the line sung at a bar, and .lrc and .srt.
/// </summary>
public static partial class LyricsModel
{
    /// <summary>The tags the editor offers.</summary>
    public static readonly IReadOnlyList<string> Tags = ["[Intro]", "[Verse]", "[Pre-Chorus]", "[Chorus]", "[Bridge]", "[Instrumental]", "[Outro]"];

    /// <summary>Reads a lyrics file: its rows and the numbers (1 first) of the lines it cannot read.</summary>
    /// <param name="text">The file.</param>
    public static (IReadOnlyList<LyricRow> Rows, IReadOnlyList<int> Bad) Parse(string? text)
    {
        List<LyricRow> rows = [];
        List<int> bad = [];
        string[] lines = (text ?? string.Empty).Replace("\r", string.Empty, StringComparison.Ordinal).Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string l = lines[i];
            if (l.Trim().Length == 0) continue;
            Match timed = TimedLine().Match(l);
            if (timed.Success && double.TryParse(timed.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double bar))
            {
                rows.Add(new LyricRow(bar, timed.Groups[2].Value));
                continue;
            }

            Match tag = TagLine().Match(l);
            if (tag.Success && !BarStart().IsMatch(l)) rows.Add(new LyricRow(0, "[" + tag.Groups[1].Value.Trim() + "]", true));
            else bad.Add(i + 1);
        }

        return (rows, bad);
    }

    /// <summary>Writes rows back, one per line, with a line break at the end; a bar keeps every decimal it has.</summary>
    /// <param name="rows">The rows.</param>
    public static string Format(IEnumerable<LyricRow> rows) =>
        string.Join('\n', (rows ?? []).Select(r => r.Tag ? r.Text : "[bar " + r.Bar.ToString(CultureInfo.InvariantCulture) + "] " + r.Text)) + "\n";

    /// <summary>True when the timed rows are in time order (tags do not count).</summary>
    /// <param name="rows">The rows.</param>
    public static bool IsSorted(IReadOnlyList<LyricRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        double last = double.MinValue;
        foreach (LyricRow r in rows.Where(r => !r.Tag))
        {
            if (r.Bar < last) return false;
            last = r.Bar;
        }

        return true;
    }

    /// <summary>The rows sorted by bar; a tag stays before the timed line after it (a tag at the end stays at the end); same bars keep their order.</summary>
    /// <param name="rows">The rows.</param>
    public static IReadOnlyList<LyricRow> SortByTime(IReadOnlyList<LyricRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        List<(double Bar, List<LyricRow> Items)> groups = [];
        List<LyricRow> pending = [];
        foreach (LyricRow r in rows)
        {
            if (r.Tag)
            {
                pending.Add(r);
                continue;
            }

            groups.Add((r.Bar, [.. pending, r]));
            pending = [];
        }

        return [.. groups.OrderBy(g => g.Bar).SelectMany(g => g.Items), .. pending];
    }

    /// <summary>The checks of the lyrics against the part of the block (its first part) and the tempo, as the web's <c>lyricChecks</c>.</summary>
    /// <param name="rows">The rows.</param>
    /// <param name="partStart">The first bar of the block's part (1 when it has none).</param>
    /// <param name="partEnd">The bar after it, or null.</param>
    /// <param name="tempo">The tempo.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <param name="first5s">Whether the block asks for the first5s check.</param>
    public static IReadOnlyList<LyricCheck> Checks(IReadOnlyList<LyricRow> rows, double partStart, double? partEnd, double tempo, double beatsPerBar, bool first5s,
        ProjectInfo? map = null)
    {
        ArgumentNullException.ThrowIfNull(rows);
        List<LyricCheck> output = [];
        double Seconds(double bar) => SongPlaces.Changes(map) ? SongPlaces.SecondsAt(map, bar) : (bar - 1) * beatsPerBar * 60 / (tempo > 0 ? tempo : 120);
        List<(LyricRow Row, int Index)> timed = [.. rows.Select((r, i) => (r, i)).Where(x => !x.r.Tag)];
        for (int k = 0; k < timed.Count; k++)
        {
            (LyricRow r, int i) = timed[k];
            LyricRow? prev = k > 0 ? timed[k - 1].Row : null;
            LyricRow? next = k + 1 < timed.Count ? timed[k + 1].Row : null;
            if (r.Text.Trim().Length == 0) output.Add(new LyricCheck(i, "warning", $"line {i + 1} has no text"));
            if (prev is not null && r.Bar < prev.Bar) output.Add(new LyricCheck(i, "error", $"line {i + 1} (bar {Num(r.Bar)}) comes before the line above it (bar {Num(prev.Bar)})"));
            else if (prev is not null && r.Bar == prev.Bar) output.Add(new LyricCheck(i, "info", $"lines {timed[k - 1].Index + 1} and {i + 1} start on the same bar"));
            if (r.Bar < partStart) output.Add(new LyricCheck(i, "warning", $"line {i + 1} starts before the lyrics part (bar {Num(partStart)})"));
            if (partEnd is double end && r.Bar >= end) output.Add(new LyricCheck(i, "warning", $"line {i + 1} starts after the lyrics part ends (bar {Num(end)})"));
            if (r.Text.Length > 60) output.Add(new LyricCheck(i, "info", $"line {i + 1} is long ({r.Text.Length} characters): hard to sing in one go"));
            int words = r.Text.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries).Length;
            if (next is not null && next.Bar > r.Bar)
            {
                double dt = Seconds(next.Bar) - Seconds(r.Bar);
                if (words / dt > 4) output.Add(new LyricCheck(i, "warning", $"line {i + 1}: {words} words in {dt.ToString("0.0", CultureInfo.InvariantCulture)} s is more than 4 words per second"));
            }
        }

        for (int i = 0; i < rows.Count; i++)
        {
            if (rows[i].Tag && rows[i].Text.Trim('[', ']', ' ').Length == 0) output.Add(new LyricCheck(i, "warning", $"line {i + 1} is an empty tag"));
        }

        if (first5s && timed.Count > 0)
        {
            double s = Seconds(timed[0].Row.Bar) - Seconds(partStart);
            string sec = s.ToString("0.0", CultureInfo.InvariantCulture);
            output.Add(s > 5
                ? new LyricCheck(timed[0].Index, "warning", $"first5s check: the first line starts {sec} s into the part (limit 5 s)")
                : new LyricCheck(timed[0].Index, "info", $"first5s check passed ({sec} s)"));
        }

        if (timed.Count == 0) output.Add(new LyricCheck(-1, "warning", "there are no lyric lines yet"));
        return output;
    }

    /// <summary>The row being sung at a bar: the last timed row that starts at or before it; -1 before the first.</summary>
    /// <param name="rows">The rows.</param>
    /// <param name="bar">The bar.</param>
    public static int CurrentRow(IReadOnlyList<LyricRow> rows, double bar)
    {
        ArgumentNullException.ThrowIfNull(rows);
        int found = -1;
        for (int i = 0; i < rows.Count; i++)
        {
            if (!rows[i].Tag && rows[i].Bar <= bar && (found < 0 || rows[i].Bar >= rows[found].Bar)) found = i;
        }

        return found;
    }

    /// <summary>The bar a new line at the end gets: two bars after the last timed line, or the start of the block's placement.</summary>
    /// <param name="rows">The rows.</param>
    /// <param name="partStart">The bar the block is placed at.</param>
    public static double NextBar(IReadOnlyList<LyricRow> rows, double partStart) =>
        (rows ?? []).LastOrDefault(r => !r.Tag) is { } last ? last.Bar + 2 : partStart;

    /// <summary>A time as an .lrc stamp mm:ss.xx (hundredths rounded first, so 59.995 s is 01:00.00).</summary>
    /// <param name="seconds">The time.</param>
    public static string LrcTime(double seconds)
    {
        long cs = (long)Math.Max(0, Math.Round(seconds * 100, MidpointRounding.AwayFromZero));
        long m = cs / 6000;
        double s = (cs % 6000) / 100.0;
        return m.ToString("00", CultureInfo.InvariantCulture) + ":" + s.ToString("00.00", CultureInfo.InvariantCulture);
    }

    /// <summary>The timed rows as .lrc text (seconds from the start of the song).</summary>
    /// <param name="rows">The rows.</param>
    /// <param name="tempo">The tempo.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    public static string ExportLrc(IEnumerable<LyricRow> rows, double tempo, double beatsPerBar, ProjectInfo? map = null) =>
        string.Join('\n', (rows ?? []).Where(r => !r.Tag).Select(r => "[" + LrcTime(
            SongPlaces.Changes(map) ? SongPlaces.SecondsAt(map, r.Bar) : (r.Bar - 1) * beatsPerBar * 60 / (tempo > 0 ? tempo : 120)) + "] " + r.Text)) + "\n";

    /// <summary>Reads pasted .lrc lines ([mm:ss.xx] words) or .srt blocks; the times become bars at the tempo (two decimals).</summary>
    /// <param name="text">The pasted text.</param>
    /// <param name="tempo">The tempo.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    public static IReadOnlyList<LyricRow> Import(string? text, double tempo, double beatsPerBar, ProjectInfo? map = null)
    {
        double Bar(double s) => WebRounding.HalfUp(
            SongPlaces.Changes(map) ? SongPlaces.BarsAt(map, s) : (s * (tempo > 0 ? tempo : 120) / (beatsPerBar * 60)) + 1, 2);
        string[] lines = (text ?? string.Empty).Replace("\r", string.Empty, StringComparison.Ordinal).Split('\n');
        List<LyricRow> rows = [];
        for (int i = 0; i < lines.Length; i++)
        {
            Match lrc = LrcLine().Match(lines[i]);
            if (lrc.Success && double.TryParse(lrc.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out double min)
                && double.TryParse(lrc.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double sec))
            {
                rows.Add(new LyricRow(Bar((min * 60) + sec), WithoutTags(lrc.Groups[3].Value).Trim()));
                continue;
            }

            Match srt = SrtTime().Match(lines[i]);
            if (!srt.Success) continue;
            double at = (double.Parse(srt.Groups[1].Value, CultureInfo.InvariantCulture) * 3600) + (double.Parse(srt.Groups[2].Value, CultureInfo.InvariantCulture) * 60)
                + double.Parse(srt.Groups[3].Value, CultureInfo.InvariantCulture) + double.Parse("0." + srt.Groups[4].Value, CultureInfo.InvariantCulture);
            List<string> words = [];
            for (int k = i + 1; k < lines.Length && lines[k].Trim().Length > 0; k++) words.Add(lines[k].Trim());
            rows.Add(new LyricRow(Bar(at), string.Join(' ', words)));
        }

        return rows;
    }

    // text without markup, also a tag that only appears after another is removed ("<<b>b>")
    private static string WithoutTags(string text)
    {
        for (string next = Markup().Replace(text, string.Empty); next != text; next = Markup().Replace(text, string.Empty)) text = next;
        return text;
    }

    private static string Num(double v) => WebRounding.HalfUp(v, 2).ToString(CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^\[bar\s+(\d+\.?\d*|\.\d+)\]\s*(.*)\z", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex TimedLine();

    [GeneratedRegex(@"^\s*\[([^\]]+)\]\s*\z", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex TagLine();

    [GeneratedRegex(@"^\s*\[bar\b", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex BarStart();

    [GeneratedRegex(@"^\s*\[(\d{1,4}):(\d{1,2}(?:\.\d+)?)\]\s*(.*)\z", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex LrcLine();

    [GeneratedRegex(@"^\s*(\d{1,4}):(\d{1,2}):(\d{1,2})[,.](\d{1,6})\s*-->", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex SrtTime();

    [GeneratedRegex("<[^>]*>", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Markup();
}
