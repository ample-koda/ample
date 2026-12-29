using System.Text.Json;
using System.Text.Json.Serialization;
using Ample.Audio.Engine;

namespace Ample.Plugins.Standard;

/// <summary>One parameter a known plugin needs for a take that is the same every build.</summary>
/// <param name="Name">The name in the plugin's own list.</param>
/// <param name="Value">The normalized value, 0 to 1.</param>
public sealed record PluginRuleSetting(string Name, double Value);

/// <summary>
/// One line of a rule list (the built-in list or the project list). Every field but <see cref="Match"/> is optional: what is missing is decided by the next list, then by the defaults.
/// </summary>
public sealed record PluginRuleEntry
{
    /// <summary>Gets the display name, for the lists.</summary>
    public string? Name { get; init; }

    /// <summary>Gets the plugin id patterns (<c>format.vendor.name</c>, with <c>*</c> for any text), for example <c>*.surge-synth-team.surge-xt</c>.</summary>
    public IReadOnlyList<string> Match { get; init; } = [];

    /// <summary>Gets <c>auto</c> (test when the identity of the block changes) or <c>off</c> (never test), or null.</summary>
    public string? Check { get; init; }

    /// <summary>Gets <c>show</c> or <c>hide</c> (no warning for this plugin; the result still goes into the Build Log), or null.</summary>
    public string? Notice { get; init; }

    /// <summary>Gets the notice text of the plugin, or null.</summary>
    public string? Text { get; init; }

    /// <summary>Gets the settings that make the plugin reproducible, or null.</summary>
    public IReadOnlyList<PluginRuleSetting>? Settings { get; init; }
}

/// <summary>What AMPLE does for one plugin, after the project list, the built-in list and the defaults.</summary>
/// <param name="Check">auto or off.</param>
/// <param name="Notice">show or hide.</param>
/// <param name="Text">The notice text from a list, or empty.</param>
/// <param name="Settings">The settings that make it reproducible, or empty.</param>
public sealed record PluginRule(string Check, string Notice, string Text, IReadOnlyList<PluginRuleSetting> Settings)
{
    /// <summary>Gets the rule of a plugin that is in no list.</summary>
    public static PluginRule Default { get; } = new("auto", "show", string.Empty, []);
}

/// <summary>The rule lists: one built-in (ships with AMPLE, <c>known-plugins.json</c>) and one per project (<c>.ample/plugin-rules.json</c>); the one function that decides.</summary>
public static class PluginRules
{
    /// <summary>The text of a block whose two renders differ.</summary>
    public const string NotReproducible = "Not reproducible: two renders differ. The kept take plays.";

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    private static readonly Lazy<IReadOnlyList<PluginRuleEntry>> Shipped = new(LoadShipped);

    /// <summary>Gets the built-in list.</summary>
    public static IReadOnlyList<PluginRuleEntry> BuiltIn => Shipped.Value;

    /// <summary>Whether a pattern fits a plugin id (letter case does not count; <c>*</c> is any text).</summary>
    /// <param name="pattern">The pattern.</param>
    /// <param name="id">The plugin id.</param>
    /// <returns>True when it fits.</returns>
    public static bool Matches(string pattern, string id)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(id);
        string[] parts = pattern.Split('*');
        int at = 0;
        for (int i = 0; i < parts.Length; i++)
        {
            string part = parts[i];
            if (i == 0)
            {
                if (!id.StartsWith(part, StringComparison.OrdinalIgnoreCase)) return false;
                at = part.Length;
                continue;
            }

            if (i == parts.Length - 1) return id.Length - part.Length >= at && id.EndsWith(part, StringComparison.OrdinalIgnoreCase);
            int found = id.IndexOf(part, at, StringComparison.OrdinalIgnoreCase);
            if (found < 0) return false;
            at = found + part.Length;
        }

        return at == id.Length;
    }

    /// <summary>
    /// The one function that decides what AMPLE does for a plugin. Order per field: the first matching entry of the project list that sets it, then the first
    /// matching entry of the built-in list, then the default. A value that is not a known word counts as not set.
    /// </summary>
    /// <param name="id">The plugin id.</param>
    /// <param name="project">The project list.</param>
    /// <param name="builtIn">The built-in list.</param>
    /// <returns>The rule.</returns>
    public static PluginRule Effective(string id, IReadOnlyList<PluginRuleEntry> project, IReadOnlyList<PluginRuleEntry> builtIn)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(builtIn);
        PluginRuleEntry[] lists = [.. project.Concat(builtIn).Where(e => e.Match.Any(m => Matches(m, id)))];
        string check = lists.Select(e => e.Check).FirstOrDefault(v => v is "auto" or "off") ?? PluginRule.Default.Check;
        string notice = lists.Select(e => e.Notice).FirstOrDefault(v => v is "show" or "hide") ?? PluginRule.Default.Notice;
        string text = lists.Select(e => e.Text).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? string.Empty;
        IReadOnlyList<PluginRuleSetting> settings = lists.Select(e => e.Settings).FirstOrDefault(v => v is { Count: > 0 }) ?? [];
        return new PluginRule(check, notice, text, settings);
    }

    /// <summary>The rule of a plugin in a project.</summary>
    /// <param name="id">The plugin id.</param>
    /// <param name="projectRoot">The project folder.</param>
    /// <returns>The rule.</returns>
    public static PluginRule For(string id, string projectRoot) => Effective(id, ReadProject(projectRoot), BuiltIn);

    /// <summary>Reads the project list.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <returns>The entries; none when the file is not there or not readable.</returns>
    public static IReadOnlyList<PluginRuleEntry> ReadProject(string projectRoot) => Parse(PluginRuleFiles.ReadList(projectRoot));

    /// <summary>Parses the text of a list.</summary>
    /// <param name="text">The JSON, or null.</param>
    /// <returns>The entries; none for text that is not a list.</returns>
    public static IReadOnlyList<PluginRuleEntry> Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        try
        {
            ListFile? file = JsonSerializer.Deserialize<ListFile>(text, Options);
            return [.. (file?.Plugins ?? []).Where(e => e is { Match.Count: > 0 })];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>Writes what a person chose for one plugin into the project list; a value left null keeps what the entry has.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="id">The plugin id (the entry matches this id only).</param>
    /// <param name="check">auto or off, or null.</param>
    /// <param name="notice">show or hide, or null.</param>
    /// <param name="name">The name for the list.</param>
    /// <returns>False when the project cannot be written or a value is not a known word.</returns>
    public static bool SetProject(string projectRoot, string id, string? check, string? notice, string? name = null)
    {
        if (id.Length == 0 || id.Contains('*') || (check is not null and not ("auto" or "off")) || (notice is not null and not ("show" or "hide"))) return false;
        List<PluginRuleEntry> list = [.. ReadProject(projectRoot)];
        int at = list.FindIndex(e => e.Match.Count == 1 && string.Equals(e.Match[0], id, StringComparison.OrdinalIgnoreCase));
        PluginRuleEntry was = at >= 0 ? list[at] : new PluginRuleEntry { Match = [id], Name = name };
        PluginRuleEntry now = was with { Check = check ?? was.Check, Notice = notice ?? was.Notice };
        if (at >= 0) list[at] = now;
        else list.Add(now);
        return PluginRuleFiles.WriteList(projectRoot, JsonSerializer.Serialize(new ListFile { Plugins = list }, Options));
    }

    /// <summary>Removes the entries of the project list that match exactly this pattern.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="pattern">The pattern of the entry.</param>
    /// <returns>False when nothing was removed or the project cannot be written.</returns>
    public static bool RemoveProject(string projectRoot, string pattern)
    {
        List<PluginRuleEntry> list = [.. ReadProject(projectRoot)];
        int removed = list.RemoveAll(e => e.Match.Any(m => string.Equals(m, pattern, StringComparison.OrdinalIgnoreCase)));
        return removed > 0 && PluginRuleFiles.WriteList(projectRoot, JsonSerializer.Serialize(new ListFile { Plugins = list }, Options));
    }

    /// <summary>The notice of a block: what the check found, or without a result the text of the list.</summary>
    /// <param name="rule">The rule of the plugin.</param>
    /// <param name="check">The stored check result of the block, or null when it was not checked.</param>
    /// <returns>The notice, or null for none.</returns>
    public static string? Notice(PluginRule rule, ReproResult? check)
    {
        ArgumentNullException.ThrowIfNull(rule);
        if (rule.Notice == "hide" || check is { Equal: true }) return null;
        if (check is { Failed: 0 }) return NotReproducible;   // a second render that failed says nothing about the plugin
        return rule.Text.Length == 0 ? null : rule.Text;
    }

    private static IReadOnlyList<PluginRuleEntry> LoadShipped()
    {
        using Stream? stream = typeof(PluginRules).Assembly.GetManifestResourceStream("known-plugins.json");
        if (stream is null) return [];
        using StreamReader reader = new(stream);
        return Parse(reader.ReadToEnd());
    }

    private sealed class ListFile
    {
        public List<PluginRuleEntry> Plugins { get; init; } = [];
    }
}
