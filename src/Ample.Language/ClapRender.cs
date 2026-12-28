namespace Ample.Language;

/// <summary>
/// Whether a build tells a CLAP plugin that it renders (<c>clap.render</c>). Up to ample 3 it told nothing, so the plugin worked as if it played live. From ample 4 on a build says
/// offline (<c>clap-render offline</c>, the default), and a plugin may then take the time for a better sound; <c>clap-render ample-legacy-v0.3.2</c> keeps a block as it was.
/// Live play says nothing of a build. A VST3 plugin has always been told (<see cref="Vst3Host"/>).
/// </summary>
public static class ClapRender
{
    /// <summary>The parameter.</summary>
    public const string Parameter = "clap-render";

    /// <summary>The word for a build that says so (the default from ample 4 on).</summary>
    public const string Offline = "offline";

    /// <summary>The word that keeps the build of ample 3, which told the plugin nothing.</summary>
    public const string Legacy = "ample-legacy-v0.3.2";

    /// <summary>The version from which a block that says nothing has its plugin told.</summary>
    public const int OfflineFrom = 4;

    // ForeignPlugins makes the id of a CLAP plugin as clap.<vendor>.<name>
    private const string IdStart = "clap.";

    /// <summary>The rule. Whether a plugin sounds different depends on the plugin, so every block with a CLAP plugin counts.</summary>
    public static readonly SoundWord Word = new(
        Parameter, Offline, Legacy, OfflineFrom, new HashSet<string>(StringComparer.Ordinal) { PluginSchema.BlockType, PluginSchema.EffectType }, IsClap);

    /// <summary>Whether a build tells the plugin of this block that it renders.</summary>
    /// <param name="block">The block as the build reads it (through the steps).</param>
    /// <returns>True for a CLAP plugin whose block does not keep the older build.</returns>
    public static bool Tells(BlockNode block) => IsClap(block) && !Word.IsLegacy(block);

    private static bool IsClap(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        string id = Comments.WithoutTrailing(block.Parameters.LastOrDefault(p => p.Name == "plugin")?.Value ?? string.Empty).Trim().Trim('"').Trim();
        return id.StartsWith(IdStart, StringComparison.Ordinal);
    }
}
