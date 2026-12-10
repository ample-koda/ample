using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Ample.Serendipity;

/// <summary>A setting of a project template: a {{name}} in its source and the value it has when nothing is chosen.</summary>
/// <param name="Name">The name.</param>
/// <param name="Label">What it is called.</param>
/// <param name="Default">Its value.</param>
public sealed record TemplateSetting(string Name, string Label, string Default);

/// <summary>A project template read from its file.</summary>
/// <param name="Id">Its id.</param>
/// <param name="Name">Its name.</param>
/// <param name="Say">What it is.</param>
/// <param name="Source">The blocks.</param>
/// <param name="Settings">Its settings.</param>
/// <param name="Path">The project path of its file.</param>
/// <param name="Tags">Its tags (the chips of its card in the Templates panel), or null for none.</param>
public sealed record ProjectTemplate(
    string Id, string Name, string Say, string Source, IReadOnlyList<TemplateSetting> Settings, string Path, IReadOnlyList<string>? Tags = null);

/// <summary>
/// Putting a project template into a song (plan/native-studio-gaps.md I10, the twin of <c>web/lib/template-model.mjs</c>): reading and checking a template file, filling
/// its settings, moving its bars, giving its blocks free names (the links follow) and adding it at the end of the song.
/// </summary>
public static partial class TemplateInsert
{
    /// <summary>The blocks of a text: type, name, first and last line (0 first; a block ends where its braces close).</summary>
    /// <param name="text">The text.</param>
    public static IReadOnlyList<(string Type, string Name, int Start, int End)> BlockRanges(string? text)
    {
        string[] lines = (text ?? string.Empty).Split('\n');
        List<(string, string, int, int)> output = [];
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].Length > 0 && char.IsWhiteSpace(lines[i][0])) continue;
            Match header = Header().Match(lines[i]);
            if (!header.Success) continue;
            int depth = Count(lines[i], '{') - Count(lines[i], '}');
            int end = i;
            while (depth > 0 && end + 1 < lines.Length)
            {
                end++;
                depth += Count(lines[end], '{') - Count(lines[end], '}');
            }

            output.Add((header.Groups[1].Value, header.Groups[2].Value, i, end));
            i = end;
        }

        return output;
    }

    /// <summary>What is wrong with a template read from a file (empty when it is fine).</summary>
    /// <param name="template">The JSON.</param>
    public static IReadOnlyList<string> Problems(JsonObject? template)
    {
        if (template is null) return ["not an object"];
        List<string> output = [];
        if (template["format"] is not JsonValue f || !f.TryGetValue(out int format) || format != 1) output.Add("format must be 1");
        string id = Str(template, "id");
        if (id.Length == 0 || !id.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-')) output.Add("id must be letters, digits and -");
        if (Str(template, "name").Trim().Length == 0) output.Add("name is empty");
        string source = Str(template, "source");
        if (source.Trim().Length == 0) output.Add("source is empty");
        JsonArray settings = template["settings"] as JsonArray ?? [];
        if (template["settings"] is not null and not JsonArray) output.Add("settings must be a list");
        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (JsonNode? s in settings)
        {
            string name = s is JsonObject o ? Str(o, "name") : string.Empty;
            if (name.Length == 0 || !name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-')) output.Add("a setting has no name");
            else names.Add(name);
        }

        foreach (Match m in Placeholder().Matches(source))
        {
            if (!names.Contains(m.Groups[1].Value)) output.Add("{{" + m.Groups[1].Value + "}} has no setting");
        }

        return output;
    }

    /// <summary>A template from the text of its file, or null when it is not a valid template.</summary>
    /// <param name="json">The file.</param>
    /// <param name="path">Its project path.</param>
    public static ProjectTemplate? Read(string? json, string path)
    {
        JsonObject? t;
        try
        {
            t = JsonNode.Parse(json ?? string.Empty) as JsonObject;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }

        if (Problems(t).Count > 0) return null;
        List<TemplateSetting> settings = [.. (t!["settings"] as JsonArray ?? []).OfType<JsonObject>().Select(s =>
            new TemplateSetting(Str(s, "name"), Str(s, "label") is { Length: > 0 } l ? l : Str(s, "name"), Str(s, "default")))];
        List<string> tags = [.. (t!["tags"] as JsonArray ?? []).OfType<JsonValue>().Select(v => v.TryGetValue(out string? s) ? s.Trim() : string.Empty).Where(s => s.Length > 0)];
        return new ProjectTemplate(Str(t, "id"), Str(t, "name").Trim(), Str(t, "say"), Str(t, "source"), settings, path, tags);
    }

    /// <summary>The source with the settings filled in; a setting without a value keeps its default.</summary>
    /// <param name="source">The source.</param>
    /// <param name="settings">The settings.</param>
    /// <param name="values">The chosen values.</param>
    public static string Fill(string source, IReadOnlyList<TemplateSetting> settings, IReadOnlyDictionary<string, string>? values = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return Placeholder().Replace(source ?? string.Empty, m =>
        {
            string key = m.Groups[1].Value;
            if (values is not null && values.TryGetValue(key, out string? v)) return v;
            return settings.FirstOrDefault(s => s.Name == key)?.Default ?? string.Empty;
        });
    }

    /// <summary>Every bar of the blocks moved by an offset: "at 1 for 8" in a header (all its parts) and the bars of an auto(…) curve; points in seconds stay.</summary>
    /// <param name="source">The source.</param>
    /// <param name="offset">The bars to move.</param>
    public static string ShiftBars(string? source, int offset)
    {
        string text = source ?? string.Empty;
        if (offset == 0) return text;
        return string.Join('\n', text.Split('\n').Select(line =>
        {
            if (line.Length > 0 && !char.IsWhiteSpace(line[0]) && Header().IsMatch(line))
            {
                return PartBar().Replace(line, m => m.Groups[1].Value + (int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) + offset).ToString(CultureInfo.InvariantCulture));
            }

            return AutoCurve().Replace(line, m => "auto(" + AutoPointBar().Replace(m.Groups[1].Value, p =>
            {
                double bar = double.Parse(p.Groups[2].Value, CultureInfo.InvariantCulture) + offset;
                return p.Groups[1].Value + (Math.Round(bar * 1e6) / 1e6).ToString(CultureInfo.InvariantCulture);
            }) + ")");
        }));
    }

    /// <summary>The blocks under names that are free in a song: a taken name gets -2, -3 and so on, and the links inside the source follow.</summary>
    /// <param name="source">The source.</param>
    /// <param name="taken">The names the song has.</param>
    public static (string Source, IReadOnlyDictionary<string, string> Map) RenameBlocks(string? source, IEnumerable<string> taken)
    {
        string text = source ?? string.Empty;
        HashSet<string> used = new(taken ?? [], StringComparer.Ordinal);
        Dictionary<string, string> map = new(StringComparer.Ordinal);
        IReadOnlyList<(string Type, string Name, int Start, int End)> ranges = BlockRanges(text);
        foreach (var (_, name, _, _) in ranges)
        {
            string free = name;
            for (int i = 2; used.Contains(free); i++) free = name + "-" + i.ToString(CultureInfo.InvariantCulture);
            used.Add(free);
            map[name] = free;
        }

        string[] lines = text.Split('\n');
        foreach (var (type, name, start, _) in ranges)
        {
            if (map[name] == name) continue;
            string head = lines[start];
            int at = head.IndexOf(name, head.IndexOf(type, StringComparison.Ordinal) + type.Length, StringComparison.Ordinal);
            if (at >= 0) lines[start] = head[..at] + map[name] + head[(at + name.Length)..];
        }

        for (int i = 0; i < lines.Length; i++)
        {
            Match m = FromLine().Match(lines[i]);
            if (!m.Success || !map.TryGetValue(m.Groups[2].Value, out string? to) || to == m.Groups[2].Value) continue;
            lines[i] = lines[i][..m.Groups[2].Index] + to + lines[i][(m.Groups[2].Index + m.Groups[2].Length)..];
        }

        return (string.Join('\n', lines), map);
    }

    /// <summary>The song text with the blocks added at the end, a blank line between.</summary>
    /// <param name="text">The song.</param>
    /// <param name="source">The blocks.</param>
    public static string Append(string? text, string? source) => (text ?? string.Empty).TrimEnd() + "\n\n" + (source ?? string.Empty).Trim() + "\n";

    /// <summary>
    /// The song with a template put in: the settings filled, the bars moved so it starts at <paramref name="atBar"/>, the blocks under free names. A template with a master
    /// keeps its master only when the song has none (two masters would refuse the build); the song's master is not linked here.
    /// </summary>
    /// <param name="songText">The song.</param>
    /// <param name="template">The template.</param>
    /// <param name="values">The chosen settings.</param>
    /// <param name="atBar">The bar it starts at (1 first).</param>
    public static (string Text, IReadOnlyDictionary<string, string> Map, bool DroppedMaster) Insert(
        string songText, ProjectTemplate template, IReadOnlyDictionary<string, string>? values, int atBar)
    {
        ArgumentNullException.ThrowIfNull(template);
        string source = ShiftBars(Fill(template.Source, template.Settings, values), Math.Max(1, atBar) - 1);
        bool songHasMaster = BlockRanges(songText).Any(r => r.Type == "master");
        bool dropped = false;
        if (songHasMaster && BlockRanges(source).Any(r => r.Type == "master"))
        {
            List<string> lines = [.. source.Split('\n')];
            foreach (var (type, _, start, end) in BlockRanges(source).Reverse())
            {
                if (type != "master") continue;
                lines.RemoveRange(start, end - start + 1);
                dropped = true;
            }

            source = string.Join('\n', lines).Trim();
        }

        (string renamed, IReadOnlyDictionary<string, string> map) = RenameBlocks(source, BlockRanges(songText).Select(r => r.Name));
        return (Append(songText, renamed), map, dropped);
    }

    private static int Count(string line, char c) => line.Count(x => x == c);

    private static string Str(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue(out string? s) ? s : string.Empty;

    // the header of a block, as web/lib/block-header.mjs reads it: type, name, an optional class word, then a placement, a flag, a freeze or the brace
    private const string HeaderPattern = @"^([A-Za-z][\w-]*)\s+([A-Za-z][\w-]*)(?:\s+(?:stable|pinned|live)(?:@[\d.]+)?)?"
        + @"(?=\s+(?:at|bake|lock|refresh|disabled|freeze)(?![\w-])|\s*\{)";

    [GeneratedRegex(HeaderPattern, RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Header();

    [GeneratedRegex(@"(\bat\s+|,\s*)(\d{1,6})(?=\s+for\b)", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex PartBar();

    [GeneratedRegex(@"\bauto\(([^)]*)\)", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex AutoCurve();

    [GeneratedRegex(@"(^|,\s*)(\d{1,6}(?:\.\d+)?)(?=\s*:)", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex AutoPointBar();

    [GeneratedRegex(@"\{\{([\w-]+)\}\}", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"^(\s*from\s+)([A-Za-z][\w-]*)\.([\w-]+)\s*->", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex FromLine();
}
