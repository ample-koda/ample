using Ample.Language;

namespace Ample.Plugins.Standard;

/// <summary>The installed plugins as the Studio asks for them while it checks and draws: read again at most every two seconds.</summary>
public static class PluginCatalog
{
    private static readonly object Gate = new();
    private static IReadOnlyList<InstalledPlugin> plugins = [];
    private static IReadOnlyList<string> problems = [];
    private static string read = string.Empty;
    private static long at;
    private static long foreignAt = -100000;
    private static string foreignRoot = string.Empty;
    private static IReadOnlyList<InstalledPlugin> foreignPlugins = [];
    private static IReadOnlyList<string> foreignProblems = [];
    private static string scannedFor = string.Empty;

    /// <summary>Raised on a thread of the pool when a scan ended and the catalogue was read again.</summary>
    public static event Action? Scanned;

    /// <summary>
    /// The scan that a person asks for: every plugin file is read again, also one that looks the same (another build with the same size and time), the ones that have no record
    /// yet are scanned (can take seconds: call it off the UI thread) and the catalogue is read again.
    /// </summary>
    /// <returns>The plugins and the problems of the scan.</returns>
    public static (IReadOnlyList<InstalledPlugin> Plugins, IReadOnlyList<string> Problems) Scan()
    {
        StandardPlugins.ForgetHashes();
        ForeignPlugins.ForgetHashes();
        return ScanNew();
    }

    private static (IReadOnlyList<InstalledPlugin> Plugins, IReadOnlyList<string> Problems) ScanNew()
    {
        (IReadOnlyList<InstalledPlugin> found, IReadOnlyList<string> trouble) = ForeignPlugins.Discover(scan: true);
        lock (Gate)
        {
            foreignPlugins = found;
            foreignProblems = trouble;
            foreignAt = Environment.TickCount64;
            foreignRoot = ForeignPlugins.FoldersFile;
            at = 0;
        }

        Scanned?.Invoke();
        return (found, trouble);
    }

    /// <summary>Gets the installed plugins.</summary>
    public static IReadOnlyList<InstalledPlugin> Plugins
    {
        get
        {
            Refresh();
            return plugins;
        }
    }

    /// <summary>Gets why folders in the plugin folder cannot be used.</summary>
    public static IReadOnlyList<string> Problems
    {
        get
        {
            Refresh();
            return problems;
        }
    }

    /// <summary>The plugin a song asks for, or null.</summary>
    /// <param name="id">The plugin.</param>
    /// <param name="requirement">The version asked for.</param>
    /// <returns>The newest installed version that fits.</returns>
    public static InstalledPlugin? Find(string id, string requirement) => StandardPlugins.Pick(Plugins, id, requirement);

    /// <summary>The plugin of a block, with the host the block gets (a VST3 plugin in an older song keeps the old one), or null.</summary>
    /// <param name="block">The block.</param>
    /// <param name="songVersion">The version of the song.</param>
    /// <param name="projectRoot">The project: with two versions of the plugin here, the one that made its takes.</param>
    /// <returns>The plugin.</returns>
    public static InstalledPlugin? Find(BlockNode block, int songVersion, string? projectRoot = null) =>
        PluginPick.For(Plugins, block, projectRoot ?? string.Empty, Vst3Host.IsLegacy(block, songVersion)).Plugin;

    /// <summary>What the block of a plugin accepts, for the checks of the language.</summary>
    /// <param name="id">The plugin.</param>
    /// <param name="requirement">The version asked for.</param>
    /// <returns>The schema, or null when the plugin is not installed.</returns>
    public static PluginSchema? Schema(string id, string requirement) => Find(id, requirement) is { } plugin ? SchemaOf(plugin) : null;

    /// <summary>The schema of an installed plugin.</summary>
    /// <param name="plugin">The plugin.</param>
    /// <returns>The schema.</returns>
    public static PluginSchema SchemaOf(InstalledPlugin plugin)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        return new PluginSchema(plugin.Id, plugin.Version, [.. plugin.Params.Select(p => p.ToSchema())], [.. plugin.Presets.Keys])
        {
            Old = plugin.OldHost ? new PluginSchema(plugin.Id, plugin.Version, [.. plugin.Params.Select(p => p.ToSchema())], [.. plugin.Presets.Keys])
                : plugin.Old is { } old ? SchemaOf(old) : null,
            OnlyOld = plugin.OldHost,
        };
    }

    /// <summary>The spec as a block of this document reads it: a plugin instrument gets the lines of its plugin.</summary>
    /// <param name="spec">The spec.</param>
    /// <param name="block">The block, or null.</param>
    /// <param name="songVersion">The version of the song.</param>
    /// <returns>The spec, changed only for a known plugin instrument.</returns>
    public static SpecData For(SpecData spec, BlockNode? block, int songVersion)
    {
        ArgumentNullException.ThrowIfNull(spec);
        if (block is null || !PluginSchema.IsPluginBlock(block.Type) || !spec.Templates.TryGetValue(block.Type, out TemplateSpec? basis)) return spec;
        return Find(block, songVersion) is { } plugin ? spec.WithReplaced(SchemaOf(plugin).Extend(basis)) : spec;
    }

    private static void Refresh()
    {
        lock (Gate)
        {
            string root = StandardPlugins.Root;
            if (root == read && Environment.TickCount64 - at < 2000) return;
            (IReadOnlyList<InstalledPlugin> own, IReadOnlyList<string> ownProblems) = StandardPlugins.Discover(root);
            if (Environment.TickCount64 - foreignAt > 30000 || foreignRoot != ForeignPlugins.FoldersFile)
            {
                (foreignPlugins, foreignProblems) = ForeignPlugins.Discover();
                foreignAt = Environment.TickCount64;
                foreignRoot = ForeignPlugins.FoldersFile;
            }

            // a file with no record is scanned once per set of folders, off the thread that asks (the Scan button does it on request too)
            if (foreignProblems.Any(p => p.EndsWith(": not scanned yet.", StringComparison.Ordinal)) && scannedFor != ForeignPlugins.FoldersFile)
            {
                scannedFor = ForeignPlugins.FoldersFile;
                PluginAside.Start(() => Task.Run(() => ScanNew()), "scan of the plugins");
            }

            IReadOnlyList<InstalledPlugin> foreign = foreignPlugins;
            plugins = [.. own, .. foreign.Where(f => !own.Any(o => o.Id == f.Id && o.Version == f.Version))];
            problems = [.. ownProblems, .. foreignProblems];
            read = root;
            at = Environment.TickCount64;
        }
    }
}
