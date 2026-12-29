namespace Ample.Audio.Engine;

// This file is in the IO folder on purpose: it writes a file of the project, and only the infrastructure folders do that (BlackBoxTests).
/// <summary>The store of <see cref="StoredToolprint"/>: <c>.ample/plugin-toolprints/&lt;id&gt;.json</c>, written when a plugin block was rendered for real.</summary>
public static class PluginToolprints
{
    private static string FileOf(string projectRoot, string plugin) => Path.Combine(projectRoot, ".ample", "plugin-toolprints", plugin + ".json");

    /// <summary>Whether a text is a name something of a plugin can be stored under: small letters, digits, dots and dashes.</summary>
    /// <param name="plugin">The text.</param>
    /// <returns>True when it is.</returns>
    public static bool IsName(string? plugin) =>
        plugin is not null && plugin.Length is > 0 and <= 84 && plugin.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '.' or '-');

    private static bool Fits(string projectRoot, string plugin) => projectRoot.Length > 0 && IsName(plugin);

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

    /// <summary>
    /// Reads what is stored for the version a block asks for. The takes of a project have one toolprint per plugin; a block that asks for another version than that one has its own.
    /// </summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="plugin">The name as <see cref="Ample.Language.Vst3Host.PrintName"/> gives it.</param>
    /// <param name="requirement">The version line of the block.</param>
    /// <param name="here">Whether a plugin of that version is installed: else the take of another version is better than none.</param>
    /// <returns>The stored toolprint, or null.</returns>
    public static StoredToolprint? ReadFor(string projectRoot, string plugin, string requirement, bool here)
    {
        StoredToolprint? shared = Read(projectRoot, plugin);
        if (shared is null || Serves(shared, requirement)) return shared;
        return Read(projectRoot, OwnName(plugin, requirement)) ?? (here ? null : shared);
    }

    /// <summary>What a take of a plugin that cannot run here was made with: in this project, or on the computer that made the package it came from.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="plugin">The name as <see cref="Ample.Language.Vst3Host.PrintName"/> gives it.</param>
    /// <param name="requirement">The version line of the block.</param>
    /// <returns>The stored toolprint, or null.</returns>
    public static StoredToolprint? ReadAny(string projectRoot, string plugin, string requirement) =>
        ReadFor(projectRoot, plugin, requirement, here: false) ?? PluginSounds.Print(projectRoot, plugin);

    /// <summary>The name a take of a block is stored under.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="plugin">The name of the plugin.</param>
    /// <param name="requirement">The version line of the block.</param>
    /// <returns>The name of the plugin, or one of its own when the takes of the project are of a version the block does not ask for.</returns>
    public static string NameFor(string projectRoot, string plugin, string requirement) =>
        Read(projectRoot, plugin) is { } shared && !Serves(shared, requirement) ? OwnName(plugin, requirement) : plugin;

    private static bool Serves(StoredToolprint stored, string requirement) =>
        !Ample.Language.PluginVersions.IsVersion(stored.Version) || Ample.Language.PluginVersions.Satisfies(stored.Version, requirement);

    private static string OwnName(string plugin, string requirement) =>
        plugin + ".for-" + requirement.Replace(">=", "from-", StringComparison.Ordinal).Replace(" ", string.Empty, StringComparison.Ordinal);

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
