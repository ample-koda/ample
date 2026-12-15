using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Engine.Modules;

/// <summary>The instrument plugins (the Standard) this program can run, known to the checks.</summary>
public sealed partial class ModuleService
{
    /// <summary>Gets or sets the instrument plugins this program can run (the native Studio); the checks warn about any other.</summary>
    public IReadOnlyCollection<string> HostedPlugins { get; set; } = [];

    /// <summary>Gets or sets what an installed plugin accepts (the native Studio): its parameters are then checked as lines of the block.</summary>
    public Func<string, string, PluginSchema?>? PluginSchema { get; set; }

    partial void ExtendOptions(ParseOptions options)
    {
        // the plugin host of this program (the Studio, or a server or command line started with plugins on): its plugins are known to the checks
        IPluginInstrumentHost? host = PluginInstrumentRenderer.Host;
        options.PluginSchema = PluginSchema ?? (host is null ? null : host.Schema);
        if (host is not null && HostedPlugins.Count == 0) HostedPlugins = host.Installed;
        if (HostedPlugins.Count > 0) options.InstalledPlugins = new HashSet<string>(options.InstalledPlugins.Concat(HostedPlugins), StringComparer.Ordinal);
    }
}
