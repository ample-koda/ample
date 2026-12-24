namespace Ample.Audio.Engine;

// This file is in the IO folder on purpose: it writes a file of the project, and only the infrastructure folders do that (BlackBoxTests).
/// <summary>The store of <see cref="StoredToolprint"/>: <c>.ample/plugin-toolprints/&lt;id&gt;.json</c>, written when a plugin block was rendered for real.</summary>
public static class PluginToolprints
{
    private static string FileOf(string projectRoot, string plugin) => Path.Combine(projectRoot, ".ample", "plugin-toolprints", plugin + ".json");

    private static bool Fits(string projectRoot, string plugin) =>
        projectRoot.Length > 0 && plugin.Length is > 0 and <= 84 && plugin.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '.' or '-');

    /// <summary>Reads what is stored for a plugin.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="plugin">The plugin id (for a VST3 plugin <see cref="Ample.Language.Vst3Host.PrintName"/>).</param>
    /// <returns>The stored toolprint, or null.</returns>
    public static StoredToolprint? Read(string projectRoot, string plugin)
    {
        try
        {
            if (!Fits(projectRoot, plugin) || !File.Exists(FileOf(projectRoot, plugin)) || new FileInfo(FileOf(projectRoot, plugin)).Length > 64 * 1024) return null;
            return System.Text.Json.JsonSerializer.Deserialize<StoredToolprint>(File.ReadAllText(FileOf(projectRoot, plugin)));
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Stores what a plugin block was rendered with.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="plugin">The plugin id.</param>
    /// <param name="stored">What to keep.</param>
    public static void Write(string projectRoot, string plugin, StoredToolprint stored)
    {
        if (!Fits(projectRoot, plugin)) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FileOf(projectRoot, plugin))!);
            // atomic: a crash or a full disk leaves the old toolprint or the new one, never half of it (the black-box rule)
            Ample.Audio.IO.AtomicFile.ReplaceText(FileOf(projectRoot, plugin), System.Text.Json.JsonSerializer.Serialize(stored));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // a project that cannot be written keeps no stand-in: the block then needs the plugin
        }
    }

    /// <summary>Lets the plugin render again with the binary that is installed now: the stored toolprint is forgotten.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="plugin">The plugin id.</param>
    public static void Accept(string projectRoot, string plugin)
    {
        if (Fits(projectRoot, plugin) && File.Exists(FileOf(projectRoot, plugin))) File.Delete(FileOf(projectRoot, plugin));
    }
}
