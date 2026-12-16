using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>
/// Reads the first line of a song: <c>composition "name" { ample 2  takes float  tempo 120  meter 3/4  master-seed 7 }</c>. The settings in the braces may come in any order
/// (owner, 2026-11-24: "meter 3/4" written after the master-seed made the whole line unreadable, and the song fell back to the default tempo); each may appear once,
/// tempo and master-seed are required, ample, takes and meter are optional. The parser and the formatter both read the line here (the formatter writes the usual order).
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
        string? Strict = null, int StrictIndex = -1, string? Features = null, int FeaturesIndex = -1);

    [GeneratedRegex("^(project|composition)\\s*(\"(?:[^\"\\\\]|\\\\.)*\")\\s*\\{(?<body>.*)\\}\\s*$", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex Shape();

    [GeneratedRegex(
        "\\G[\\s;]*(?:(?<key>ample)\\s+(?<value>\\d+)|(?<key>tempo)\\s+(?<value>\\d+(?:\\.\\d+)?)|(?<key>meter)\\s+(?<value>\\d+/\\d+)|(?<key>master-seed)\\s+(?<value>\\d+)"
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
        if (Settings(line, requireSpace) is not var (shape, found)) return null;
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
            features?.Index ?? -1);
    }

    /// <summary>
    /// The required settings a composition line leaves out (<c>tempo</c>, <c>master-seed</c>, in that order): empty when nothing is missing, null when the
    /// line is not a composition line for another reason (no braces, a setting that is not known, one given twice).
    /// </summary>
    /// <param name="line">The line (already trimmed).</param>
    public static IReadOnlyList<string>? Missing(string line)
    {
        if (Settings(line, true) is not var (_, found)) return null;
        return [.. Required.Where(key => !found.ContainsKey(key))];
    }

    /// <summary>The settings a composition line must have.</summary>
    public static IReadOnlyList<string> Required { get; } = ["tempo", "master-seed"];

    /// <summary>The value the quick fix writes for a missing required setting: the one of the start line (tempo 92, master-seed 424242).</summary>
    /// <param name="key">tempo or master-seed.</param>
    public static string StartValue(string key) => key == "tempo" ? "92" : "424242";

    // the shape of the line and its settings (value and column), or null: no composition line, a setting that is not known or one given twice
    private static (Match Shape, Dictionary<string, (string Value, int Index)> Found)? Settings(string line, bool requireSpace)
    {
        Match shape = Shape().Match(line);
        if (!shape.Success) return null;
        if (requireSpace && shape.Groups[2].Index == shape.Groups[1].Length) return null;
        Group body = shape.Groups["body"];
        Dictionary<string, (string Value, int Index)> found = new(StringComparer.Ordinal);
        int at = 0;
        string text = body.Value;
        while (true)
        {
            Match setting = Setting().Match(text, at);
            if (!setting.Success) break;
            string key = setting.Groups["key"].Value;
            if (!found.TryAdd(key, (setting.Groups["value"].Value, body.Index + setting.Groups["value"].Index))) return null;   // given twice
            at = setting.Index + setting.Length;
        }

        return text[at..].Trim(' ', '\t', ';').Length > 0 ? null : (shape, found);
    }

    /// <summary>Writes the line in the usual order: ample, takes, strict, tempo, meter, master-seed.</summary>
    /// <param name="parts">What the line says.</param>
    public static string Format(Parts parts)
    {
        string ample = parts.Ample is null ? string.Empty : "ample " + parts.Ample + "  ";
        string meter = parts.MeterTop is null ? string.Empty : "meter " + parts.MeterTop + "/" + parts.MeterBottom + "  ";
        string takes = parts.Takes is null ? string.Empty : "takes " + parts.Takes + "  ";
        string strict = parts.Strict is null ? string.Empty : "strict " + parts.Strict + "  ";
        string features = parts.Features is null ? string.Empty : "  features { " + parts.Features.Trim() + " }";
        return $"{parts.Word} {parts.Name} {{ {ample}{takes}{strict}tempo {parts.Tempo}  {meter}master-seed {parts.Seed}{features} }}";
    }
}
