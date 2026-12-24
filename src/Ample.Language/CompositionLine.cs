using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>
/// Reads the first line of a song: <c>composition "name" { ample 2  takes float  tempo 120  meter 3/4  master-seed 7 }</c>. The settings in the braces may come in any order
/// (owner, 2026-11-24: "meter 3/4" written after the master-seed made the whole line unreadable, and the song fell back to the default tempo); each may appear once,
/// tempo and master-seed are required, ample, takes and meter are optional. The parser and the formatter both read the line here (the formatter writes the usual order).
/// From ample 4 on a tempo and a meter may be written again with the place where they begin (<c>tempo 140 at 17</c>, <c>tempo 90 at 33 over 4</c>,
/// <c>meter 7/8 at 9</c>): see <see cref="SongTimeline"/>.
/// </summary>
public static partial class CompositionLine
{
    /// <summary>What a composition line says. The raw texts are as written (the parser checks their ranges); the indexes are columns in the line (0-based).</summary>
    /// <param name="Word">project or composition.</param>
    /// <param name="Name">The quoted name, with its quotes.</param>
    /// <param name="Tempo">The tempo as written.</param>
    /// <param name="Seed">The master seed as written.</param>
    /// <param name="Ample">The AMPLE version as written, or null.</param>
    /// <param name="AmpleIndex">The column of the AMPLE version, or -1.</param>
    /// <param name="MeterTop">The top number of the meter as written, or null.</param>
    /// <param name="MeterBottom">The bottom number of the meter as written, or null.</param>
    /// <param name="Takes">The take format as written (<c>takes float</c>, <c>takes 16</c>, <c>takes float ample-legacy-v0.2.2</c>), or null.</param>
    /// <param name="TakesIndex">The column of the take format, or -1.</param>
    /// <param name="Strict">strict as written (<c>strict on</c>, <c>strict off</c>), or null: the project decides.</param>
    /// <param name="StrictIndex">The column of the strict value, or -1.</param>
    /// <param name="Features">What is written inside <c>features { ... }</c> in the braces, or null: the feature switches of the song, as in a <c>features</c> line.</param>
    /// <param name="FeaturesIndex">The column of the text inside the features braces, or -1.</param>
    public sealed record Parts(string Word, string Name, string Tempo, string Seed, string? Ample, int AmpleIndex, string? MeterTop, string? MeterBottom, string? Takes = null, int TakesIndex = -1,
        string? Strict = null, int StrictIndex = -1, string? Features = null, int FeaturesIndex = -1)
    {
        /// <summary>Gets the later tempos and meters of the line (the entries with <c>at</c>), as written and in the order of the line.</summary>
        public IReadOnlyList<TimelineText> Timeline { get; init; } = [];

        /// <summary>Gets the column of the tempo at bar 1 in the line (0-based), or -1: what changes only the number uses it.</summary>
        public int TempoIndex { get; init; } = -1;
    }

    /// <summary>One entry of the timeline as written.</summary>
    /// <param name="Key">tempo or meter.</param>
    /// <param name="Value">What follows the word, for example <c>140 at 17</c>.</param>
    /// <param name="Index">The column of the value in the line (0-based).</param>
    public readonly record struct TimelineText(string Key, string Value, int Index)
    {
        /// <summary>The entry with one space between its words.</summary>
        /// <returns>The text.</returns>
        public override string ToString() => Key + " " + string.Join(' ', Value.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries));
    }

    // where a later tempo or meter begins, and how many bars a tempo takes to get there: read as words here, checked in SongTimeline
    private const string Place = "(?:[ \\t]+at[ \\t]+[0-9.:/+-]+(?:[ \\t]+over[ \\t]+[0-9.]+)?)?";

    // one entry of a timeline block
    [GeneratedRegex("^(?<key>tempo|meter)\\s+(?<value>[0-9./]+" + Place + ")\\s*;?\\s*$", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex Entry();

    [GeneratedRegex("^(project|composition)\\s*(\"(?:[^\"\\\\]|\\\\.)*\")\\s*\\{(?<body>.*)\\}\\s*$", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex Shape();

    [GeneratedRegex(
        "\\G[\\s;]*(?:(?<key>ample)\\s+(?<value>\\d+)|(?<key>tempo)\\s+(?<value>\\d+(?:\\.\\d+)?" + Place + ")|(?<key>meter)\\s+(?<value>\\d+/\\d+" + Place + ")"
            + "|(?<key>master-seed)\\s+(?<value>\\d+)"
            + "|(?<key>takes)\\s+(?<value>[A-Za-z0-9-]+(?:[ \\t]+ample-legacy-v[0-9][0-9.]*)?)"
            + "|(?<key>strict)\\s+(?<value>[A-Za-z0-9-]+)|(?<key>features)\\s*\\{(?<value>[^{}]*)\\})"
            + "(?=[\\s;]|$)",
        RegexOptions.None,
        matchTimeoutMilliseconds: 2000)]
    private static partial Regex Setting();

    /// <summary>Reads a composition line (already trimmed); null when it is not one: a setting that is not known, given twice, or no tempo or master-seed.</summary>
    /// <param name="line">The line.</param>
    /// <param name="requireSpace">True for the parser (a space after the word, as before); the formatter also reads <c>composition"x"</c>.</param>
    public static Parts? Read(string line, bool requireSpace = true)
    {
        if (Settings(line, requireSpace) is not var (shape, found, timeline)) return null;
        if (!found.TryGetValue("tempo", out (string Value, int Index) tempo) || !found.TryGetValue("master-seed", out (string Value, int Index) seed)) return null;
        string? meter = found.TryGetValue("meter", out (string Value, int Index) m) ? m.Value : null;
        (string Value, int Index)? ample = found.TryGetValue("ample", out (string Value, int Index) a) ? a : null;
        (string Value, int Index)? takes = found.TryGetValue("takes", out (string Value, int Index) k) ? k : null;
        (string Value, int Index)? strict = found.TryGetValue("strict", out (string Value, int Index) s) ? s : null;
        (string Value, int Index)? features = found.TryGetValue("features", out (string Value, int Index) f) ? f : null;
        return new Parts(
            shape.Groups[1].Value,
            shape.Groups[2].Value,
            tempo.Value,
            seed.Value,
            ample?.Value,
            ample?.Index ?? -1,
            meter?.Split('/')[0],
            meter?.Split('/')[1],
            takes?.Value,
            takes?.Index ?? -1,
            strict?.Value,
            strict?.Index ?? -1,
            features?.Value,
            features?.Index ?? -1)
        { Timeline = timeline, TempoIndex = tempo.Index };
    }

    /// <summary>Reads a line of a <c>timeline { }</c> block: <c>tempo 140 at 17</c> or <c>meter 7/8 at 9</c>; null when it is something else.</summary>
    /// <param name="line">The line as written, without its comment.</param>
    /// <returns>The entry with its column in the line, or null.</returns>
    public static TimelineText? ReadEntry(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        string trimmed = line.TrimStart();
        Match m = Entry().Match(trimmed);
        return m.Success ? new TimelineText(m.Groups["key"].Value, m.Groups["value"].Value, line.Length - trimmed.Length + m.Groups["value"].Index) : null;
    }

    /// <summary>
    /// The required settings a composition line leaves out (<c>tempo</c>, <c>master-seed</c>, in that order): empty when nothing is missing, null when the
    /// line is not a composition line for another reason (no braces, a setting that is not known, one given twice).
    /// </summary>
    /// <param name="line">The line (already trimmed).</param>
    public static IReadOnlyList<string>? Missing(string line)
    {
        if (Settings(line, true) is not var (_, found, _)) return null;
        return [.. Required.Where(key => !found.ContainsKey(key))];
    }

    /// <summary>The settings a composition line must have.</summary>
    public static IReadOnlyList<string> Required { get; } = ["tempo", "master-seed"];

    /// <summary>The value the quick fix writes for a missing required setting: the one of the start line (tempo 92, master-seed 424242).</summary>
    /// <param name="key">tempo or master-seed.</param>
    public static string StartValue(string key) => key == "tempo" ? "92" : "424242";

    // the shape of the line and its settings (value and column), or null: no composition line, a setting that is not known or one given twice
    private static (Match Shape, Dictionary<string, (string Value, int Index)> Found, List<TimelineText> Timeline)? Settings(string line, bool requireSpace)
    {
        Match shape = Shape().Match(line);
        if (!shape.Success) return null;
        if (requireSpace && shape.Groups[2].Index == shape.Groups[1].Length) return null;
        Group body = shape.Groups["body"];
        Dictionary<string, (string Value, int Index)> found = new(StringComparer.Ordinal);
        List<TimelineText> timeline = [];
        int at = 0;
        string text = body.Value;
        while (true)
        {
            Match setting = Setting().Match(text, at);
            if (!setting.Success) break;
            string key = setting.Groups["key"].Value;
            string value = setting.Groups["value"].Value;
            int column = body.Index + setting.Groups["value"].Index;
            // only an entry with a place has an "a" in its value (digits, points and a slash otherwise)
            if (key is "tempo" or "meter" && value.Contains('a', StringComparison.Ordinal))
            {
                timeline.Add(new TimelineText(key, value, column));
            }
            else if (!found.TryAdd(key, (value, column)))
            {
                return null;   // given twice
            }

            at = setting.Index + setting.Length;
        }

        return text[at..].Trim(' ', '\t', ';').Length > 0 ? null : (shape, found, timeline);
    }

    /// <summary>Writes the line in the usual order: ample, takes, strict, tempo with its later tempos, meter with its later meters, master-seed.</summary>
    /// <param name="parts">What the line says.</param>
    public static string Format(Parts parts)
    {
        string ample = parts.Ample is null ? string.Empty : "ample " + parts.Ample + "  ";
        string meter = parts.MeterTop is null ? string.Empty : "meter " + parts.MeterTop + "/" + parts.MeterBottom + "  ";
        string takes = parts.Takes is null ? string.Empty : "takes " + parts.Takes + "  ";
        string strict = parts.Strict is null ? string.Empty : "strict " + parts.Strict + "  ";
        string features = parts.Features is null ? string.Empty : "  features { " + parts.Features.Trim() + " }";
        return $"{parts.Word} {parts.Name} {{ {ample}{takes}{strict}tempo {parts.Tempo}  {Later("tempo")}{meter}{Later("meter")}master-seed {parts.Seed}{features} }}";

        // the entries of a kind in the order they are written
        string Later(string key) => string.Concat(parts.Timeline.Where(t => t.Key == key).Select(t => t + "  "));
    }
}
