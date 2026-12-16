using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Plugins.Standard;

/// <summary>One running plugin spoken to with the frames of the Standard: u32 length, u8 kind (1 JSON, 2 audio), payload.</summary>
public sealed class StandardSession(Stream toPlugin, Stream fromPlugin, TimeSpan patience)
{
    private const int MaxJson = 1 << 20;

    // a state answer carries the state (up to PluginState.MaxBytes) as base64 inside JSON; no other JSON frame may be bigger than MaxJson
    private const int MaxStateJson = (((PluginState.MaxBytes + 2) / 3) * 4) + 4096;

    /// <summary>Sends a message.</summary>
    public async Task SendAsync(JsonObject message, CancellationToken cancellationToken)
    {
        byte[] payload = Encoding.UTF8.GetBytes(message.ToJsonString());
        byte[] frame = new byte[5 + payload.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(frame, (uint)payload.Length);
        frame[4] = 1;
        payload.CopyTo(frame, 5);
        await Patient(async token =>
        {
            await toPlugin.WriteAsync(frame, token).ConfigureAwait(false);
            await toPlugin.FlushAsync(token).ConfigureAwait(false);
            return 0;
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Sends interleaved stereo audio (frame kind 2) to the plugin: the input of an effect, or its key.</summary>
    public async Task SendAudioAsync(float[] samples, int frames, CancellationToken cancellationToken)
    {
        byte[] frame = new byte[5 + (frames * 8)];
        BinaryPrimitives.WriteUInt32LittleEndian(frame, (uint)(frames * 8));
        frame[4] = 2;
        for (int i = 0; i < frames * 2; i++) BinaryPrimitives.WriteSingleLittleEndian(frame.AsSpan(5 + (i * 4)), samples[i]);
        await Patient(async token =>
        {
            await toPlugin.WriteAsync(frame, token).ConfigureAwait(false);
            await toPlugin.FlushAsync(token).ConfigureAwait(false);
            return 0;
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads the next frame whatever it is, for a plugin that speaks without being asked (its window). Null at the end of the pipe.</summary>
    public async Task<(byte Kind, JsonObject? Message)?> ReadAnyAsync(CancellationToken cancellationToken)
    {
        byte[] head = new byte[5];
        if (await fromPlugin.ReadAtLeastAsync(head, 5, false, cancellationToken).ConfigureAwait(false) < 5) return null;
        uint length = BinaryPrimitives.ReadUInt32LittleEndian(head);
        if (length > MaxStateJson) throw Broken("it sent a frame that is too big");
        byte[] payload = new byte[length];
        if (await fromPlugin.ReadAtLeastAsync(payload, (int)length, false, cancellationToken).ConfigureAwait(false) < length) return null;
        return (head[4], head[4] == 1 ? Parse(payload) : null);
    }

    /// <summary>Reads a JSON answer of a type.</summary>
    public async Task<JsonObject> ExpectAsync(string type, CancellationToken cancellationToken)
    {
        (byte kind, byte[] payload) = await ReadAsync(type == "state" ? MaxStateJson : MaxJson, cancellationToken).ConfigureAwait(false);
        JsonObject answer = kind == 1 ? Parse(payload) : throw Broken("it sent audio where an answer was expected");
        string? got = answer["type"] is JsonValue v && v.TryGetValue(out string? s) ? s : null;
        if (got == "error") throw Broken("it says: " + Said(answer));
        return got == type ? answer : throw Broken($"it sent '{got}' where '{type}' was expected");
    }

    /// <summary>Reads an audio answer of exactly the given frames.</summary>
    public async Task<float[]> AudioAsync(int frames, CancellationToken cancellationToken)
    {
        (byte kind, byte[] payload) = await ReadAsync(Math.Max(MaxJson, frames * 8), cancellationToken).ConfigureAwait(false);
        // a notice the plugin sends without being asked (a plugin can flag its state as changed at any time) is not an answer: skip it
        while (kind == 1 && Parse(payload) is { } notice && Text(notice) == "stateDirty")
        {
            (kind, payload) = await ReadAsync(Math.Max(MaxJson, frames * 8), cancellationToken).ConfigureAwait(false);
        }

        if (kind == 1) throw Broken("it says: " + Said(Parse(payload)));
        if (kind != 2 || payload.Length != frames * 8) throw Broken("it sent audio of the wrong size");
        float[] audio = new float[frames * 2];
        for (int i = 0; i < audio.Length; i++)
        {
            float x = BinaryPrimitives.ReadSingleLittleEndian(payload.AsSpan(i * 4));
            audio[i] = float.IsFinite(x) ? x : 0;
        }

        return audio;
    }

    private static string Text(JsonObject message) => message["type"] is JsonValue v && v.TryGetValue(out string? s) ? s ?? string.Empty : string.Empty;

    private static string Said(JsonObject answer)
    {
        string text = answer["message"] is JsonValue v && v.TryGetValue(out string? s) ? s ?? string.Empty : "an error";
        return new string([.. text.Take(300).Select(c => char.IsControl(c) ? ' ' : c)]);
    }

    private static JsonObject Parse(byte[] payload)
    {
        try
        {
            return JsonNode.Parse(payload) as JsonObject ?? throw Broken("it sent a message that is not an object");
        }
        catch (JsonException)
        {
            throw Broken("it sent a message that cannot be read");
        }
    }

    private static AmpleException Broken(string what) => new("AMP5270", "The plugin failed: " + what + ".");

    private Task<(byte Kind, byte[] Payload)> ReadAsync(int max, CancellationToken cancellationToken) => Patient(async token =>
    {
        byte[] head = new byte[5];
        if (await fromPlugin.ReadAtLeastAsync(head, 5, false, token).ConfigureAwait(false) < 5) throw Broken("it stopped");
        uint length = BinaryPrimitives.ReadUInt32LittleEndian(head);
        if (length > max) throw Broken("it sent a frame that is too big");
        byte[] payload = new byte[length];
        if (await fromPlugin.ReadAtLeastAsync(payload, (int)length, false, token).ConfigureAwait(false) < length) throw Broken("it stopped");
        return (head[4], payload);
    }, cancellationToken);

    private async Task<T> Patient<T>(Func<CancellationToken, Task<T>> act, CancellationToken cancellationToken)
    {
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(patience);
        try
        {
            // a pipe read may not watch the token: WaitAsync does
            return await act(limit.Token).WaitAsync(limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw Broken("it did not answer in time");
        }
        catch (IOException)
        {
            throw Broken("it stopped");
        }
    }
}

/// <summary>The host of this program: finds the installed plugin of a block and renders with it.</summary>
public sealed class StandardHost(Func<string>? root = null) : IPluginInstrumentHost
{
    private readonly Func<string> root = root ?? (() => StandardPlugins.Root);
    private readonly bool customRoot = root is not null;

    /// <inheritdoc/>
    public IReadOnlyCollection<string> Installed => [.. StandardPlugins.Discover(root()).Plugins.Select(p => p.Id).Distinct()];

    /// <inheritdoc/>
    public PluginSchema? Schema(string id, string requirement) =>
        StandardPlugins.Pick(StandardPlugins.Discover(root()).Plugins, id, requirement) is { } plugin ? PluginCatalog.SchemaOf(plugin) : null;

    /// <summary>
    /// Switches plugins on for a program that is not the Studio, only when the person asked for it (the variable AMPLE_PLUGINS=1): a plugin is a program that
    /// runs with the rights of this one, so a server never does it by itself.
    /// </summary>
    /// <param name="arguments">The command line: never for a public (lite or remix) server.</param>
    public static void InstallWhenAsked(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        bool publicServer = arguments.Any(a => a.Contains("lite", StringComparison.OrdinalIgnoreCase) || a.Contains("remix", StringComparison.OrdinalIgnoreCase));
        if (!publicServer && Environment.GetEnvironmentVariable("AMPLE_PLUGINS") == "1") Install();
    }

    /// <summary>Makes this program able to render plugin blocks.</summary>
    public static void Install()
    {
        PluginInstrumentRenderer.Host ??= new StandardHost();
        PluginLiveInstrument.Install();
    }

    /// <inheritdoc/>
    public IBlockRenderer RendererFor(BlockNode block) => RendererFor(block, string.Empty);

    /// <inheritdoc/>
    public IBlockRenderer RendererFor(BlockNode block, string projectRoot)
    {
        ArgumentNullException.ThrowIfNull(block);
        string id = Value(block, "plugin"), wanted = Value(block, "version");
        IReadOnlyList<InstalledPlugin> plugins = Installable();
        InstalledPlugin? plugin = StandardPlugins.Pick(plugins, id, wanted);
        StoredToolprint? stored = PluginToolprints.Read(projectRoot, id);
        if (plugin is null)
        {
            string why = StandardPlugins.Missing(plugins, id, wanted);
            return stored is null ? throw new AmpleException("AMP5001", why) : new StoredTakeRenderer(block.Type, stored, "AMP5001: MISSING. " + why);
        }

        if (plugin.Kind != (block.Type == PluginSchema.EffectType ? "effect" : "instrument"))
        {
            throw new AmpleException("AMP5351", $"{plugin.Name} is {(plugin.Kind == "effect" ? "an effect" : "an instrument")}, so it is not a {block.Type} block.");
        }

        if (!PluginApprovals.Current.Allows(plugin))
        {
            string waiting = PluginApprovals.Current.Why(plugin);
            return stored is null ? throw new AmpleException("AMP5006", $"{plugin.Name}: {waiting}") : new StoredTakeRenderer(block.Type, stored, "AMP5006: UNAPPROVED. " + waiting);
        }

        if (PinMismatch(block, plugin) is { } pinned)
        {
            return stored is null ? throw new AmpleException("AMP5008", $"{plugin.Name}: {pinned}") : new StoredTakeRenderer(block.Type, stored, "AMP5008: OUTDATED. " + pinned);
        }

        IBlockRenderer current = block.Type == PluginSchema.EffectType ? new StandardEffectRenderer(plugin) : new StandardRenderer(plugin);
        // the binary is not the one the stored take was made with: the take is kept (OUTDATED) until the person asks for a render with the new one
        return stored is not null && stored.Toolprint != current.ToolprintJson
            ? new StoredTakeRenderer(block.Type, stored, "AMP5001: OUTDATED. " + Outdated(stored, plugin))
            : current;
    }

    /// <inheritdoc/>
    public PluginStatusInfo Status(BlockNode block, string projectRoot)
    {
        ArgumentNullException.ThrowIfNull(block);
        string id = Value(block, "plugin"), wanted = Value(block, "version");
        IReadOnlyList<InstalledPlugin> plugins = Installable();
        InstalledPlugin? plugin = StandardPlugins.Pick(plugins, id, wanted);
        StoredToolprint? stored = PluginToolprints.Read(projectRoot, id);
        if (plugin is null)
        {
            bool known = plugins.Any(p => p.Id == id);
            return new PluginStatusInfo(known ? "version" : "missing", StandardPlugins.Missing(plugins, id, wanted) + (stored is null ? " No take is stored." : " The stored take plays."));
        }

        if (!PluginApprovals.Current.Allows(plugin))
        {
            return new PluginStatusInfo("unapproved", PluginApprovals.Current.Why(plugin) + (stored is null ? " No take is stored." : " The stored take plays."));
        }

        if (PinMismatch(block, plugin) is { } pin)
        {
            return new PluginStatusInfo("outdated", pin + (stored is null ? " No take is stored." : " The stored take is kept."));
        }

        if (stored is not null && stored.Toolprint != (block.Type == PluginSchema.EffectType ? new StandardEffectRenderer(plugin).ToolprintJson : new StandardRenderer(plugin).ToolprintJson))
        {
            return new PluginStatusInfo("outdated", Outdated(stored, plugin));
        }

        return new PluginStatusInfo("ok", string.Empty);
    }

    /// <summary>Says why the plugin file is not the one the block pins with its hash line, or null when there is no pin or it fits.</summary>
    /// <param name="block">The block.</param>
    /// <param name="plugin">The installed plugin.</param>
    /// <returns>A sentence, or null.</returns>
    public static string? PinMismatch(BlockNode block, InstalledPlugin plugin)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(plugin);
        string pinned = Value(block, "hash");
        if (pinned.Length == 0 || plugin.BuiltIn) return null;
        string have = PluginApprovals.HashOf(plugin);
        return string.Equals(pinned, "sha256:" + have, StringComparison.OrdinalIgnoreCase)
            ? null
            : $"The block pins {pinned}, the installed {plugin.Name} {plugin.Version} is sha256:{have}. It is not run; use the pinned file or change the hash line.";
    }

    private static string Outdated(StoredToolprint stored, InstalledPlugin plugin) =>
        $"Made with {stored.Name} {stored.VersionText}, here {plugin.Name} {plugin.Version}. The stored take is kept; render again with this version to change it.";

    // the plugins of the Standard in the folder of this host, and the foreign ones found in the scan folders (only for the default folder)
    private IReadOnlyList<InstalledPlugin> Installable() =>
        [.. StandardPlugins.Discover(root()).Plugins, .. (customRoot ? [] : PluginCatalog.Plugins.Where(p => p.Foreign is not null))];

    /// <summary>What a line of a block says, without quotes ("" when it is not written).</summary>
    public static string Value(BlockNode block, string name) =>
        (block.Parameters.LastOrDefault(p => p.Name == name) ?? FromSettings(block, name))?.Value.Trim().Trim('"') ?? string.Empty;

    // the settings { } section holds the parameters of the plugin; the lines of the block itself (plugin, version, preset ...) are never read from it
    private static Parameter? FromSettings(BlockNode block, string name) =>
        name is "plugin" or "version" or "hash" or "preset" or "settings" or "state" or "tail" or "gain" or "voice"
            ? null
            : block.Sections.FirstOrDefault(s => s.Kind == "settings")?.Parameters.LastOrDefault(p => p.Name == name || "param-" + p.Name == name);
}
