using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Language;

namespace Ample.Serendipity;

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
/// "Save selection as template" (plan/native-studio-gaps.md B11), in the format the web Studio writes and reads (web/lib/template-model.mjs, web/app/project-templates.js): a JSON
/// file in the folder <c>templates</c> of the project with <c>format</c> 1, an <c>id</c> made from the name, the <c>name</c>, a note (<c>say</c>), <c>tags</c>, the <c>source</c> (the
/// chosen blocks as written, without the links from blocks that were not chosen) and <c>settings</c>: a value has a <c>name</c>, a <c>label</c> and a <c>default</c>, a switch of a
/// block also <c>kind</c> "switch" and <c>off</c>, the text in its header when it is off.
/// </summary>
public static class ProjectTemplates
{
    /// <summary>The folder of the templates in a project.</summary>
    public const string Folder = "templates";

    /// <summary>Makes the id of a template from its name, as the web does: lower case letters and digits joined by "-", or "template".</summary>
    /// <param name="name">The name.</param>
    /// <returns>The id.</returns>
    public static string IdOf(string name)
    {
        StringBuilder id = new();
        bool dash = false;
        foreach (char c in (name ?? string.Empty).ToLowerInvariant())
        {
            if (c is >= 'a' and <= 'z' or >= '0' and <= '9')
            {
                if (dash && id.Length > 0) id.Append('-');
                id.Append(c);
                dash = false;
            }
            else
            {
                dash = true;
            }
        }

        return id.Length == 0 ? "template" : id.ToString();
    }

    /// <summary>Makes chosen values and blocks of a source settings, under the names the web gives them (<c>block-parameter</c>, <c>use-block</c>).</summary>
    /// <param name="source">The source.</param>
    /// <param name="values">The block, the parameter and the label of each value that can be changed when the template is used; an empty label is the parameter.</param>
    /// <param name="switches">The block and the label of each block that can be switched on or off; an empty label is the block. It starts as it is now.</param>
    /// <returns>The source with a place for each setting, and the settings; or the reason it cannot be made.</returns>
    public static (string? Source, IReadOnlyList<TemplateSetting> Settings, string? Error) WithSettings(
        string source, IReadOnlyList<(string Block, string Parameter, string Label)> values, IReadOnlyList<(string Block, string Label)> switches)
    {
        Dictionary<(string, string), string> written = TemplateEdits.Values(source).ToDictionary(v => (v.Block, v.Parameter), v => v.Value);
        Dictionary<string, bool> on = new(StringComparer.Ordinal);
        foreach ((string block, bool now) in TemplateEdits.Switches(source)) on.TryAdd(block, now);
        List<(string Block, string Parameter, string Name)> places = [];
        List<(string Block, string Name)> heads = [];
        List<TemplateSetting> settings = [];
        foreach ((string block, string parameter, string label) in values)
        {
            if (!written.TryGetValue((block, parameter), out string? value)) continue;
            places.Add((block, parameter, block + "-" + parameter));
            settings.Add(new(places[^1].Name, label.Trim() is { Length: > 0 } l ? l : parameter, value));
        }

        foreach ((string block, string label) in switches)
        {
            if (!on.TryGetValue(block, out bool now)) continue;
            heads.Add((block, "use-" + block));
            settings.Add(new(heads[^1].Name, label.Trim() is { Length: > 0 } l ? l : block, now ? string.Empty : TemplateSetting.OffText, TemplateSetting.OffText));
        }

        SongEditResult made = TemplateEdits.MakeSettings(source, places, heads);
        return (made.Text, settings, made.Error);
    }

    /// <summary>Makes the text of a template file.</summary>
    /// <param name="name">The name people read.</param>
    /// <param name="say">A note about it.</param>
    /// <param name="tags">Tags.</param>
    /// <param name="source">The source (from <see cref="TemplateEdits.Extract"/>, with the places of the settings).</param>
    /// <param name="settings">The settings (from <see cref="WithSettings"/>), or null for none.</param>
    /// <returns>The id and the JSON text (indented, with a line end at the end, as the web writes it), or the reason it cannot be made.</returns>
    public static (string? Id, string? Json, string? Error) Make(
        string name, string say, IEnumerable<string> tags, string source, IReadOnlyList<TemplateSetting>? settings = null)
    {
        if (string.IsNullOrWhiteSpace(name)) return (null, null, "Give the template a name.");
        if (string.IsNullOrWhiteSpace(source)) return (null, null, "Choose the blocks first: a template is made from the chosen blocks.");
        string id = IdOf(name);
        JsonObject template = new()
        {
            ["format"] = 1,
            ["id"] = id,
            ["name"] = name.Trim(),
            ["say"] = (say ?? string.Empty).Trim(),
            ["tags"] = new JsonArray([.. (tags ?? []).Select(t => t.Trim()).Where(t => t.Length > 0).Select(t => (JsonNode)t)]),
            ["source"] = SongLineEnds.Plain(source),
            ["settings"] = new JsonArray([.. (settings ?? []).Select(s => (JsonNode)Written(s))]),
        };
        string json = template.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        return (id, json.Replace("\r\n", "\n", StringComparison.Ordinal) + "\n", null);
    }

    /// <summary>The project-relative path of a template file.</summary>
    /// <param name="id">The id.</param>
    /// <returns>The path ("templates/id.json").</returns>
    public static string PathOf(string id) => Folder + "/" + id + ".json";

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

        output.AddRange(TemplateEdits.SettingsIn(source).Where(name => !names.Contains(name)).Select(name => "{{" + name + "}} has no setting"));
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
            t = Ample.Core.Abstractions.StrictJson.Parse(json ?? string.Empty) as JsonObject;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }

        if (Problems(t).Count > 0) return null;
        List<TemplateSetting> settings = [.. (t!["settings"] as JsonArray ?? []).OfType<JsonObject>().Select(s =>
            new TemplateSetting(
                Str(s, "name"),
                Str(s, "label") is { Length: > 0 } l ? l : Str(s, "name"),
                Text(s["default"]),
                TemplateEdits.Off(Str(s, "kind"), s["off"] is JsonValue ? Str(s, "off") : null)))];
        List<string> tags = [.. (t!["tags"] as JsonArray ?? []).OfType<JsonValue>().Select(v => v.TryGetValue(out string? s) ? s.Trim() : string.Empty).Where(s => s.Length > 0)];
        return new ProjectTemplate(Str(t, "id"), Str(t, "name").Trim(), Str(t, "say"), Str(t, "source"), settings, path, tags);
    }

    private static JsonObject Written(TemplateSetting s)
    {
        JsonObject made = new() { ["name"] = s.Name, ["label"] = s.Label };
        if (s.IsSwitch)
        {
            made["kind"] = "switch";
            made["off"] = s.Off;
        }

        made["default"] = s.Default;
        return made;
    }

    // a file that was written by hand may give a number as the default
    private static string Text(JsonNode? value) => value is not JsonValue v ? string.Empty : v.TryGetValue(out string? s) ? s : v.ToJsonString();

    private static string Str(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue(out string? s) ? s : string.Empty;
}
