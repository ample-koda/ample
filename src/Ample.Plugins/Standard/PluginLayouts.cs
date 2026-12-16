using System.Text.Json;

namespace Ample.Plugins.Standard;

/// <summary>
/// The layout of the editor window of a plugin of another maker: a JSON file per plugin id with the same <c>editor.pages</c> as a manifest of the Standard.
/// It is data only (titles and parameter ids), so a project may carry one: <c>plugin-layouts/&lt;id&gt;.json</c> in the project wins over the user's file in
/// the folder next to the scan folders list.
/// </summary>
public static class PluginLayouts
{
    private const long MaxBytes = 128 * 1024;

    /// <summary>Gets the folder of the layouts of this user.</summary>
    public static string UserFolder => Path.Combine(Path.GetDirectoryName(ForeignPlugins.FoldersFile)!, "plugin-layouts");

    /// <summary>The pages of the user's file for a plugin, or none.</summary>
    /// <param name="id">The plugin id.</param>
    /// <param name="parameters">The parameters of the plugin (a page may only name those).</param>
    /// <returns>The pages.</returns>
    public static IReadOnlyList<PluginPage> User(string id, IReadOnlyList<PluginParam> parameters) => Read(Path.Combine(UserFolder, id + ".json"), id, parameters);

    /// <summary>The pages of a project for a plugin: the project's file, else what the plugin has.</summary>
    /// <param name="plugin">The plugin.</param>
    /// <param name="projectRoot">The project folder.</param>
    /// <returns>The pages.</returns>
    public static IReadOnlyList<PluginPage> Pages(InstalledPlugin plugin, string projectRoot)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        if (plugin.BuiltIn || projectRoot.Length == 0 || !StandardPlugins.IsId(plugin.Id)) return plugin.Pages;
        List<PluginPage> project = Read(Path.Combine(projectRoot, "plugin-layouts", plugin.Id + ".json"), plugin.Id, plugin.Params);
        return project.Count > 0 ? project : plugin.Pages;
    }

    private static List<PluginPage> Read(string file, string id, IReadOnlyList<PluginParam> parameters)
    {
        try
        {
            if (!StandardPlugins.IsId(id) || !File.Exists(file) || new FileInfo(file).Length > MaxBytes) return [];
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(file));
            return StandardPlugins.Pages(doc.RootElement, parameters);
        }
        catch (Exception ex) when (ex is IOException or JsonException or KeyNotFoundException or InvalidOperationException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
