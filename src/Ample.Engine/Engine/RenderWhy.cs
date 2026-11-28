using System.Text.Json;
using Ample.Storage.Takes;

namespace Ample.Engine.Engine;

/// <summary>
/// Why a block renders again (BL5 c): what differs between the plan of its latest earlier take and the plan of now (the cache key). A short sentence for the build log,
/// so "why is it slow" has an answer: the text of the block, one of its inputs, a seed, the renderer, a setting, the intent.
/// </summary>
public static class RenderWhy
{
    /// <summary>Says what changed.</summary>
    /// <param name="current">The plan of this build.</param>
    /// <param name="previous">The plan of the latest earlier take of the block, or null when it has none.</param>
    /// <returns>One sentence (without a final full stop).</returns>
    public static string Explain(PlanRecord current, PlanRecord? previous)
    {
        ArgumentNullException.ThrowIfNull(current);
        if (previous is null) return "first render of this block";
        List<string> changes = [];
        if (current.SourceHash != previous.SourceHash) changes.Add("its text changed");

        Dictionary<string, PlanInput> before = Labelled(previous.Inputs), now = Labelled(current.Inputs);
        foreach ((string label, PlanInput input) in now)
        {
            if (!before.TryGetValue(label, out PlanInput? old)) changes.Add($"new input {Short(label)}");
            else if (old.Id != input.Id) changes.Add(input.Kind == "take" ? $"input {Short(label)} was rendered again" : $"{Short(label)} changed");
        }

        foreach (string label in before.Keys.Where(l => !now.ContainsKey(l))) changes.Add($"input {Short(label)} is gone");
        if (!previous.Seeds.OrderBy(s => s.Name, StringComparer.Ordinal).SequenceEqual(current.Seeds.OrderBy(s => s.Name, StringComparer.Ordinal))) changes.Add("a seed changed");
        if (current.PluginId != previous.PluginId || current.PluginVersion != previous.PluginVersion)
        {
            changes.Add($"the renderer changed ({previous.PluginId} {previous.PluginVersion} to {current.PluginId} {current.PluginVersion})");
        }

        if (current.ToolprintJson != previous.ToolprintJson) changes.Add("the renderer's toolprint changed");
        if (current.SettingsJson != previous.SettingsJson) changes.Add(SettingsChange(previous.SettingsJson, current.SettingsJson));
        if (current.Intent != previous.Intent) changes.Add($"the intent is {current.Intent} (it was {previous.Intent})");
        if (current.RngVersion != previous.RngVersion) changes.Add("the random version changed");
        return changes.Count == 0 ? "its earlier take is gone or was not complete" : string.Join("; ", changes.Take(4)) + (changes.Count > 4 ? $"; and {changes.Count - 4} more" : string.Empty);
    }

    // inputs by what they are called: a take by its source and role (Toolprint), a pinned file by its kind and path; two inputs with one name are
    // told apart by their order (the second one is name#2), so each is compared with the input in the same place of the earlier plan
    private static Dictionary<string, PlanInput> Labelled(IReadOnlyList<PlanInput> inputs)
    {
        Dictionary<string, PlanInput> map = new(StringComparer.Ordinal);
        Dictionary<string, int> seen = new(StringComparer.Ordinal);
        foreach (PlanInput input in inputs)
        {
            string label = input.Kind + ":" + (input.Toolprint ?? input.Id);
            int n = seen[label] = seen.GetValueOrDefault(label) + 1;
            map[n == 1 ? label : label + "#" + n.ToString(System.Globalization.CultureInfo.InvariantCulture)] = input;
        }

        return map;
    }

    private static string Short(string label)
    {
        string name = label[(label.IndexOf(':', StringComparison.Ordinal) + 1)..];
        int hash = name.LastIndexOf('#');
        return hash > 0 && int.TryParse(name[(hash + 1)..], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out _) ? name[..hash] : name;
    }

    private static string SettingsChange(string previous, string current)
    {
        try
        {
            using JsonDocument a = JsonDocument.Parse(previous), b = JsonDocument.Parse(current);
            if (a.RootElement.ValueKind != JsonValueKind.Object || b.RootElement.ValueKind != JsonValueKind.Object) return "its settings changed";
            Dictionary<string, string> was = Members(a.RootElement), is_ = Members(b.RootElement);
            string[] keys = [.. was.Keys.Union(is_.Keys).Where(k => was.GetValueOrDefault(k) != is_.GetValueOrDefault(k)).OrderBy(k => k, StringComparer.Ordinal).Take(3)];
            return keys.Length == 0 ? "its settings changed" : "settings changed: " + string.Join(", ", keys);
        }
        catch (JsonException)
        {
            return "its settings changed";
        }
    }

    // the members of an object as a JSON reader takes them: a name written twice has the value written last (no exception)
    private static Dictionary<string, string> Members(JsonElement element)
    {
        Dictionary<string, string> members = new(StringComparer.Ordinal);
        foreach (JsonProperty p in element.EnumerateObject()) members[p.Name] = p.Value.GetRawText();
        return members;
    }
}
