using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Audio.IO;
using Ample.Language;
using Ample.Storage.Package;
using Ample.Storage.Projects;

namespace Ample.Plugins.Package;

/// <summary>
/// What of a project's plugin settings goes into a package that is shared (security finding 174): only the plugins the packaged song uses, and never a setting that
/// belongs to this machine (<see cref="MachineSettings.Names"/>: programs, model folders, a server). Those hold a user name and folders, and nobody else can use them.
/// </summary>
internal static class TxPluginSettings
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    /// <summary>Adds the settings of the plugins that the packaged blocks use, and tells the person what stayed behind.</summary>
    /// <param name="s">The project.</param>
    /// <param name="p">The package that is being prepared.</param>
    /// <param name="blocks">The blocks of the package.</param>
    public static void Add(ITxProject s, TxPrepared p, IEnumerable<BlockNode> blocks)
    {
        string file = Path.Combine(s.Root, ProjectLayout.AmpleFolder, "plugin-settings.json");
        if (!File.Exists(file)) return;
        HashSet<string> used = new(StringComparer.Ordinal);
        foreach (BlockNode b in blocks)
        {
            if (s.Spec.Templates.TryGetValue(b.Type, out TemplateSpec? template) && template.Plugin is { } plugin) used.Add(plugin);
        }

        (IReadOnlyList<DiscoveredPlugin> installed, _) =
            PluginHost.Discover(Analysis.AudioTranscriptionJob.InstalledPluginFolders(s.AmpleRoot));
        List<string> left = [];
        string? text = Shareable(File.ReadAllText(file), used, [.. installed.Select(x => x.Manifest)], left);
        if (left.Count > 0)
        {
            p.Warnings.Add("Plugin settings that belong to this computer or to plugins this song does not use are not in the package: " + string.Join(", ", left) + ".");
        }

        if (text is null) return;
        Directory.CreateDirectory(p.TempFolder);
        string shared = Path.Combine(p.TempFolder, "plugin-settings.json");
        AtomicFile.ReplaceText(shared, text);
        p.Assets.Add(new TxAsset
        {
            EntryPath = "settings/plugin-settings.json",
            FullPath = shared,
            OriginalPath = ".ample/plugin-settings.json",
            Role = AmpleTx.Roles.Settings,
            Kind = "settings",
        });
    }

    /// <summary>Makes the text of the settings file for a package.</summary>
    /// <param name="json">The text of <c>.ample/plugin-settings.json</c>.</param>
    /// <param name="used">The ids of the plugins the packaged song uses.</param>
    /// <param name="installed">The plugins that are installed: only their manifest says which settings belong to the machine.</param>
    /// <param name="left">Gets the names of what was left out although it had a value (names only, never the value).</param>
    /// <returns>The text, or null when nothing is left to share.</returns>
    public static string? Shareable(string json, IReadOnlySet<string> used, IReadOnlyList<PluginManifest> installed, ICollection<string> left)
    {
        JsonObject all;
        try
        {
            if (Ample.Core.Abstractions.StrictJson.Parse(json) is not JsonObject parsed) throw new JsonException("not an object");
            all = parsed;
        }
        catch (JsonException)
        {
            left.Add("plugin-settings.json (it cannot be read)");
            return null;
        }

        JsonObject shared = [];
        foreach ((string id, JsonNode? value) in all)
        {
            if (value is not JsonObject own || own.Count == 0) continue;
            // a plugin that is not installed here cannot say which of its settings belong to the machine: nothing of it goes along
            if (!used.Contains(id) || installed.FirstOrDefault(p => p.Id == id) is not { } manifest)
            {
                left.Add(id);
                continue;
            }

            IReadOnlyList<string> machine = MachineSettings.Names(manifest);
            JsonObject kept = [];
            foreach ((string name, JsonNode? setting) in own)
            {
                if (!machine.Contains(name)) kept[name] = setting?.DeepClone();
                else if (HasValue(setting)) left.Add(id + "." + name);
            }

            if (kept.Count > 0) shared[id] = kept;
        }

        return shared.Count == 0 ? null : shared.ToJsonString(Indented) + "\n";
    }

    private static bool HasValue(JsonNode? setting) => setting?.GetValueKind() switch
    {
        null or JsonValueKind.Null or JsonValueKind.False => false,
        JsonValueKind.String => setting.GetValue<string>().Length > 0,
        _ => true,
    };
}
