namespace Ample.Serendipity;

/// <summary>The instrument plugins installed on this computer are known to the checks of the session.</summary>
public sealed partial class StudioSession
{
    partial void ExtendModules(Ample.Engine.Modules.ModuleService modules)
    {
        modules.HostedPlugins = InstalledIds();   // read again each time, because a scan can end after the session started
        modules.PluginSchema = PluginCatalog.Schema;
    }

    // the plugins of the plugin folder and the foreign ones found in the scan folders
    private static string[] InstalledIds() => [.. PluginCatalog.Plugins.Select(p => p.Id).Distinct()];
}
