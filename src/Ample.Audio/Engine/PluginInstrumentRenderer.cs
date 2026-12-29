using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>What a program that can run plugins gives the engine. Only the native Studio sets one; a server and the command line have none.</summary>
public interface IPluginInstrumentHost
{
    /// <summary>Gets the ids of the installed plugins.</summary>
    IReadOnlyCollection<string> Installed { get; }

    /// <summary>What a block of a plugin accepts, or null when it is not installed.</summary>
    /// <param name="id">The plugin.</param>
    /// <param name="requirement">The version asked for.</param>
    /// <returns>The schema.</returns>
    PluginSchema? Schema(string id, string requirement);

    /// <summary>The renderer for a block: the installed plugin that fits its <c>plugin</c> and <c>version</c>.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The renderer; its toolprint names the plugin, its version and its files.</returns>
    /// <exception cref="AmpleException">AMP5001: the plugin or a fitting version is not installed.</exception>
    IBlockRenderer RendererFor(BlockNode block);

    /// <summary>The renderer for a block of a project: like <see cref="RendererFor(BlockNode)"/>, but a plugin that is missing or changed since the block's take was made gives
    /// a renderer that stands in for that take (its toolprint is the stored one), so the take is kept.</summary>
    /// <param name="block">The block.</param>
    /// <param name="projectRoot">The project folder ("" when there is none).</param>
    /// <returns>The renderer.</returns>
    IBlockRenderer RendererFor(BlockNode block, string projectRoot) => RendererFor(block);

    /// <summary>What state the plugin of a block is in for its stored take.</summary>
    /// <param name="block">The block.</param>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="songVersion">The version of the song the block is in.</param>
    /// <returns>The state: ok, outdated, missing or version, with a sentence.</returns>
    PluginStatusInfo Status(BlockNode block, string projectRoot, int songVersion) => new("ok", string.Empty);
}

/// <summary>The state of a plugin block against its stored take: ok, outdated (another binary than the take was made with), missing, or version (not as asked).</summary>
/// <param name="State">The word.</param>
/// <param name="Text">A sentence for the block, empty when ok.</param>
public sealed record PluginStatusInfo(string State, string Text);

/// <summary>What was stored of the instrument a take of a plugin block was made with, per plugin, in the private folder of the project.</summary>
/// <param name="Plugin">The plugin id.</param>
/// <param name="RendererId">The renderer id of the plan.</param>
/// <param name="Version">The renderer version.</param>
/// <param name="Determinism">The determinism class.</param>
/// <param name="Toolprint">The toolprint of the plan, as it was.</param>
/// <param name="Name">The plugin's name for sentences.</param>
/// <param name="VersionText">The plugin version for sentences.</param>
public sealed record StoredToolprint(string Plugin, string RendererId, string Version, string Determinism, string Toolprint, string Name, string VersionText);

/// <summary>
/// Stands in for a plugin that cannot render here: it has the toolprint of the stored take, so a take that is current is found and played,
/// and a block whose notes or lines changed fails with the reason.
/// </summary>
public sealed class StoredTakeRenderer(string blockType, StoredToolprint stored, string why) : IBlockRenderer
{
    /// <inheritdoc/>
    public string BlockType => blockType;

    /// <inheritdoc/>
    public string Id => stored.RendererId;

    /// <inheritdoc/>
    public string Version => stored.Version;

    /// <inheritdoc/>
    public string Determinism => stored.Determinism;

    /// <inheritdoc/>
    public string ToolprintJson => stored.Toolprint;

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest request, CancellationToken cancellationToken) =>
        request is not null && PluginSounds.Find(request) is { } carried
            ? ValueTask.FromResult(carried)
            : throw new AmpleException("AMP5001", why + " The stored take is kept, but this block changed since it was made, so it needs the plugin to be rendered again.");
}

/// <summary>
/// The renderer of <c>plugin-instrument</c> blocks: it routes every block to the host of the program, and says so plainly where there is none.
/// </summary>
public sealed class PluginInstrumentRenderer : IBlockRenderer, IBlockRouter
{
    /// <summary>Gets or sets the plugin host of this program (one per program: what is installed on the machine does not differ per project).</summary>
    public static IPluginInstrumentHost? Host { get; set; }

    /// <inheritdoc/>
    public string BlockType => "plugin-instrument";

    /// <inheritdoc/>
    public string Id => "builtin.plugin-instrument";

    /// <inheritdoc/>
    public string Version => "1";

    /// <inheritdoc/>
    public RoutedRenderer RendererFor(BlockNode block, IReadOnlyDictionary<string, string> songSettings)
    {
        string root = RouterContext.ProjectRoot.Value ?? string.Empty;
        if (Host is not null) return new(Host.RendererFor(block, root), new Dictionary<string, string>(StringComparer.Ordinal));
        // no host here (web, server, command line, Android): a take that was made on a computer with the plugin is played, with the block's own plugin named
        string id = block.Parameters.LastOrDefault(p => p.Name == "plugin")?.Value.Trim().Trim('"') ?? string.Empty;
        // a built block is carried to the current version: an older song says the old host of a VST3 plugin in the line
        StoredToolprint? stored = PluginToolprints.ReadAny(
            root, Vst3Host.PrintName(id, Vst3Host.IsLegacy(block, AmpleVersions.Current)),
            block.Parameters.LastOrDefault(p => p.Name == "version")?.Value.Trim().Trim('"') ?? string.Empty);
        IBlockRenderer chosen = stored is null
            ? this
            : new StoredTakeRenderer(block.Type, stored, $"AMP5001: the plugin '{id}' is not available here (plugins run in the native AMPLE Studio).");
        return new(chosen, new Dictionary<string, string>(StringComparer.Ordinal));
    }


    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest request, CancellationToken cancellationToken)
    {
        string plugin = request?.Block.Parameters.FirstOrDefault(p => p.Name == "plugin")?.Value.Trim().Trim('"') ?? string.Empty;
        throw new AmpleException("AMP5001", $"This block needs the plugin '{plugin}'. It is not available here: plugins run in the native "
            + $"AMPLE Studio, and on a server or command line that was started with them switched on.");
    }
}

/// <summary>The renderer of <c>plugin-effect</c> blocks: the same routing as the instrument, for the effects of a plugin.</summary>
public sealed class PluginEffectRenderer : IBlockRenderer, IBlockRouter
{
    private readonly PluginInstrumentRenderer inner = new();

    /// <inheritdoc/>
    public string BlockType => "plugin-effect";

    /// <inheritdoc/>
    public string Id => "builtin.plugin-effect";

    /// <inheritdoc/>
    public string Version => "1";

    /// <inheritdoc/>
    public RoutedRenderer RendererFor(BlockNode block, IReadOnlyDictionary<string, string> songSettings) => inner.RendererFor(block, songSettings);

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest request, CancellationToken cancellationToken) => inner.RenderAsync(request, cancellationToken);
}

/// <summary>The renderer of <c>plugin-instrument</c> is one of the built-in renderers.</summary>
public static partial class BuiltInRenderers
{
    static partial void AddExtended(List<IBlockRenderer> list)
    {
        list.Add(new PluginInstrumentRenderer());
        list.Add(new PluginEffectRenderer());
    }
}
