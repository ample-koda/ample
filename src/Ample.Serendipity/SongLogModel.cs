using System.Text.Json;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>One row of the song log: a level, where it happened, the text, how many times the same event came, and the line of the song it leads to (0 for none).</summary>
/// <param name="Level">error, warning, info, debug or trace.</param>
/// <param name="Where">line:col, and the component when it is not the song.</param>
/// <param name="Text">The message, its code and its context.</param>
/// <param name="Count">How many events were folded into this row.</param>
/// <param name="Line">The line of the song, or 0.</param>
/// <param name="Budget">Whether it is the notice that the budget of the log left events out.</param>
/// <param name="More">The hint and the stack under the row, or null.</param>
public sealed record SongLogRow(string Level, string Where, string Text, int Count, int Line, bool Budget, string? More);

/// <summary>
/// The log of the last build of a song as the song log tab shows it (the web module `log-view.mjs`): the events of assert, warn, log, debug and trace in the order
/// they happened, filtered by level, repeats folded into one row with a count, and the budget notice (AMP6007) shown whatever the filter. No window.
/// </summary>
public static class SongLogModel
{
    /// <summary>The levels, most important first.</summary>
    public static readonly IReadOnlyList<string> Levels = ["error", "warning", "info", "debug", "trace"];

    /// <summary>The code of the notice the sink adds when a budget left events out.</summary>
    public const string BudgetCode = "AMP6007";

    /// <summary>The name of a level.</summary>
    /// <param name="level">The level.</param>
    public static string Name(EventLevel level) => level switch
    {
        EventLevel.Error => "error",
        EventLevel.Warning => "warning",
        EventLevel.Info => "info",
        EventLevel.Debug => "debug",
        _ => "trace",
    };

    /// <summary>How many events there are of each level (the budget notice is not counted).</summary>
    /// <param name="events">The events.</param>
    public static IReadOnlyDictionary<string, int> Counts(IReadOnlyList<LogEvent> events)
    {
        Dictionary<string, int> counts = Levels.ToDictionary(l => l, _ => 0, StringComparer.Ordinal);
        foreach (LogEvent e in events.Where(e => e.Code != BudgetCode)) counts[Name(e.Level)]++;
        return counts;
    }

    /// <summary>The rows to show for the levels that are on.</summary>
    /// <param name="events">The events of the build.</param>
    /// <param name="shown">The levels that are on.</param>
    public static IReadOnlyList<SongLogRow> Rows(IReadOnlyList<LogEvent> events, ISet<string> shown)
    {
        List<SongLogRow> rows = [];
        Dictionary<string, int> byKey = new(StringComparer.Ordinal);
        foreach (LogEvent e in events.OrderBy(e => e.Seq))
        {
            string level = Name(e.Level);
            if (e.Code == BudgetCode)
            {
                rows.Add(new SongLogRow(level, string.Empty, e.Message, 1, 0, true, null));
                continue;
            }

            if (!shown.Contains(level)) continue;
            string where = WhereText(e.Site);
            string text = e.Message + (e.Code is { Length: > 0 } code ? $" [{code}]" : string.Empty) + (e.ContextJson is { Length: > 0 } ctx ? " " + ContextText(ctx) : string.Empty);
            string key = string.Join('\u0001', level, e.Code ?? string.Empty, e.Message, e.ContextJson ?? string.Empty, e.Site?.Origin ?? string.Empty, e.Site?.Line ?? 0, e.Site?.Col ?? 0);
            if (byKey.TryGetValue(key, out int at))
            {
                rows[at] = rows[at] with { Count = rows[at].Count + 1 };
                continue;
            }

            byKey[key] = rows.Count;
            rows.Add(new SongLogRow(level, where, text, 1, InSong(e.Site) ? e.Site!.Line : 0, false, More(e)));
        }

        return rows;
    }

    /// <summary>A sentence for an empty log, saying why it is empty.</summary>
    /// <param name="events">The events of the build (all levels).</param>
    /// <param name="built">Whether a build has run.</param>
    public static string EmptyText(IReadOnlyList<LogEvent> events, bool built)
    {
        if (!built) return "No log: the song is not built";
        if (events.Count > 0) return "No event of the levels that are on.";
        return "The last build logged nothing. log, debug and trace are kept only at the log level info, debug or trace set in the song.";
    }

    private static bool InSong(SourceSite? site) => site is { Line: > 0 } && (string.IsNullOrEmpty(site.Origin) || site.Origin == "song");

    private static string WhereText(SourceSite? site)
    {
        if (site is not { Line: > 0 }) return string.Empty;
        string at = $"{site.Line}:{Math.Max(1, site.Col)}";
        return InSong(site) ? at : $"{at} in {site.Origin.Replace("component:", string.Empty, StringComparison.Ordinal)}";
    }

    // a context that is one text is shown without its quotes, as the web does
    private static string ContextText(string json) => json[0] == '"' ? JsonSerializer.Deserialize<string>(json) ?? json : json;

    private static string? More(LogEvent e)
    {
        List<string> parts = [];
        if (e.Hint is { Length: > 0 } hint) parts.Add(hint);
        parts.AddRange(e.Stack.Select(f => "at " + f.Name + (f.Instance is { Length: > 0 } i ? " in " + i : string.Empty)));
        return parts.Count == 0 ? null : string.Join('\n', parts);
    }
}
