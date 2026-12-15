using System.IO;
using Ample.Language;
using Ample.Plugins.Standard;

namespace Ample.Serendipity.Plugins;

/// <summary>
/// The built-in cat (the <c>miauw</c> block) described like a plugin, so it has the editor window, the controls in the properties and the avatar the cat had as the
/// example plugin: the same parameters, presets, pages and picture (Plugins/Miauw/*.json, embedded). The engine renders it; nothing here runs a program.
/// </summary>
internal static class MiauwPlugin
{
    /// <summary>The block type.</summary>
    public const string BlockType = "miauw";

    private static readonly Lazy<InstalledPlugin> Built = new(() => StandardPlugins.BuiltIn(BlockType, Text("miauw.json"), null));
    private static readonly Lazy<PluginAvatar> Picture = new(() => PluginAvatar.Parse(Text("avatar.json")));

    /// <summary>Gets the description: parameters, presets and the pages of its editor.</summary>
    public static InstalledPlugin Description => Built.Value;

    /// <summary>Gets the avatar.</summary>
    public static PluginAvatar Avatar => Picture.Value;

    /// <summary>The lines a preset writes: its values, every other line of the cat taken away; "(none)" (or an unknown name) takes them all away.</summary>
    /// <param name="node">The block.</param>
    /// <param name="chosen">The preset.</param>
    /// <returns>The changes, as one change of the song.</returns>
    public static IReadOnlyList<(string Name, string Value)> PresetChanges(BlockNode node, string chosen)
    {
        ArgumentNullException.ThrowIfNull(node);
        InstalledPlugin cat = Description;
        IReadOnlyDictionary<string, double> values = cat.Presets.TryGetValue(chosen, out IReadOnlyDictionary<string, double>? found) ? found : new Dictionary<string, double>();
        List<(string, string)> changes = [];
        foreach (PluginParam p in cat.Params)
        {
            string line = cat.LineOf(p.Id);
            string value = values.TryGetValue(p.Id, out double v) ? PluginSchema.Text(p.ToSchema(), Math.Clamp(v, p.Min, p.Max)) : string.Empty;
            if (value.Length > 0 || node.Parameters.Any(x => x.Name == line)) changes.Add((line, value));
        }

        return changes;
    }

    /// <summary>The preset whose values are exactly the cat's lines of the block (nothing else of the cat written), or "(none)".</summary>
    /// <param name="node">The block.</param>
    /// <returns>The name.</returns>
    public static string PresetOf(BlockNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        InstalledPlugin cat = Description;
        Dictionary<string, string> written = cat.Params.Select(p => (p, node.Parameters.LastOrDefault(x => x.Name == cat.LineOf(p.Id))?.Value))
            .Where(x => x.Value is not null).ToDictionary(x => x.p.Id, x => x.Value!.Trim().Trim('"'), StringComparer.Ordinal);
        foreach ((string name, IReadOnlyDictionary<string, double> values) in cat.Presets)
        {
            if (values.Count != written.Count) continue;
            bool same = values.All(v => written.TryGetValue(v.Key, out string? said) && cat.Params.First(p => p.Id == v.Key) is { } p
                && p.TryRead(said, out double read) && Math.Abs(read - Math.Clamp(v.Value, p.Min, p.Max)) < 1e-9);
            if (same) return name;
        }

        return "(none)";
    }

    private static string Text(string name)
    {
        using Stream stream = typeof(MiauwPlugin).Assembly.GetManifestResourceStream("Ample.Serendipity.Miauw." + name)
            ?? throw new InvalidDataException("The Studio is missing its cat file " + name + ".");
        using StreamReader reader = new(stream);
        return reader.ReadToEnd();
    }
}
