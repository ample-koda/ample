using System.IO;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Plugins;

namespace Ample.Serendipity;

/// <summary>
/// The renderers of the AI plugins (ace-music, ai-voice, ...) for the builds of the Studio, made the way the server and the command line make them. The plugins
/// come from this machine's folders, and what a project names for them counts only after the person approved it (finding 81).
/// </summary>
public sealed partial class StudioSession
{
    private readonly SemaphoreSlim pluginGate = new(1, 1);
    private PluginHost? pluginHost;
    private IReadOnlyList<IBlockRenderer>? pluginRenderers;
    private DateTime pluginStamp;

    /// <summary>The options of a build, with the plugin renderers when the song has a block that needs one.</summary>
    internal async Task<BuildOptions> WithPluginsAsync(AmpleDocument doc, BuildOptions options, CancellationToken cancellationToken)
    {
        options = options.Claims is null ? options with { Claims = planClaims } : options;   // every build of the session renders a plan once at a time
        if (options.ExtraRenderers is not null) return options;
        IReadOnlyList<DiscoveredPlugin> plugins = [.. InstalledPlugins().Plugins.Where(p => p.Manifest.Id is not ("flaky" or "echo" or "analysis-fake"))];
        if (!doc.Blocks.Any(b => plugins.Any(p => p.Manifest.Blocks.Contains(b.Type)))) return options;

        await pluginGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            string settings = Path.Combine(ProjectRoot, ".ample", "plugin-settings.json");
            DateTime stamp = File.Exists(settings) ? File.GetLastWriteTimeUtc(settings) : DateTime.MinValue;
            if (pluginRenderers is null || stamp != pluginStamp)
            {
                pluginHost ??= new PluginHost(VaultSecretProvider.FromEnvironment(Ample.Storage.Library.Library.DefaultHome()));
                pluginRenderers = await PluginRenderer.CreateAsync(
                    pluginHost, plugins, Path.Combine(ProjectRoot, ".ample", "tmp", "jobs"),
                    settingsFor: id => MachineSettings.ProjectSettings(ProjectRoot, id), projectRoot: ProjectRoot,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
                pluginStamp = stamp;
            }

            return options with { ExtraRenderers = pluginRenderers };
        }
        catch (AmpleException)
        {
            return options;   // a plugin that cannot start: the build says there is no renderer for its blocks
        }
        finally
        {
            pluginGate.Release();
        }
    }

    // when the session closes, the plugin processes end with it
    private void DisposePlugins() => pluginHost?.Dispose();
}
