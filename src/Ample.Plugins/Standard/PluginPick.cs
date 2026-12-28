using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Plugins.Standard;

/// <summary>
/// Which of the installed versions of a plugin a block gets, one rule for the build, live play, the window and the properties: the file its <c>hash</c> line pins, else the
/// one that made the takes of the project, else the newest that the <c>version</c> line allows.
/// </summary>
internal static class PluginPick
{
    /// <summary>Picks.</summary>
    /// <param name="plugins">The installed plugins.</param>
    /// <param name="block">The block.</param>
    /// <param name="projectRoot">The project, or empty.</param>
    /// <param name="legacy">Whether the block gets the old host of a VST3 plugin.</param>
    /// <returns>The plugin; what its stored take was made with; and a newer version that is here too, or null.</returns>
    public static (InstalledPlugin? Plugin, StoredToolprint? Stored, InstalledPlugin? Newer) For(IEnumerable<InstalledPlugin> plugins, BlockNode block, string projectRoot, bool legacy)
    {
        string id = StandardHost.Value(block, "plugin"), wanted = StandardHost.Value(block, "version");
        InstalledPlugin[] fits =
        [
            .. plugins.Where(p => p.Id == id && StandardPlugins.Satisfies(p.Version, wanted))
                .OrderByDescending(p => Version.Parse(p.Version)).Select(p => p.With(legacy)).OfType<InstalledPlugin>(),
        ];
        StoredToolprint? stored = PluginToolprints.ReadFor(projectRoot, Vst3Host.PrintName(id, legacy), wanted, fits.Length > 0)
            ?? (fits.Length > 0 && PluginApprovals.Current.Allows(fits[0]) ? null : PluginSounds.Print(projectRoot, Vst3Host.PrintName(id, legacy)));   // the sound that came with a package
        if (fits.Length < 2) return (fits.FirstOrDefault(), stored, null);   // one version: no file is read to choose
        InstalledPlugin newest = fits.FirstOrDefault(p => StandardHost.PinMismatch(block, p) is null) ?? fits[0];
        if (StandardHost.Value(block, "hash").Length > 0 || stored is null) return (newest, stored, null);
        InstalledPlugin picked = fits.FirstOrDefault(p => PluginRender.Toolprint(p) == stored.Toolprint) ?? newest;
        return (picked, stored, picked == newest || picked.Version == newest.Version ? null : newest);
    }
}
